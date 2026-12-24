using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum PortalStatus { NotPaired, Connecting, Connected, Offline, Revoked, InvalidPlan, InvalidSettings }

/// <summary>Écart d'horloge : avertissement dès 30 s, alerte forte dès 5 min, en avance comme en retard.</summary>
internal enum ClockDrift { None, Warning, Alert }

internal enum PortalPairOutcome { Paired, InvalidInput, Refused, WrongKind, TooManyAttempts, Unreachable }

internal sealed record PortalSnapshot(PortalStatus Status = PortalStatus.NotPaired, DateTimeOffset? LastSync = null,
    string StationName = "", int Sounds = 0, int Missing = 0, int Rejected = 0, TimeSpan? ClockOffset = null)
{
    /// <summary>File des passages réels (POR-05).</summary>
    public PortalPlayCounts Plays { get; init; }
    /// <summary>Un passage a été refusé depuis le démarrage.</summary>
    public bool PlayRefused { get; init; }

    public static readonly TimeSpan ClockWarning = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan ClockAlert = TimeSpan.FromMinutes(5);

    public ClockDrift Drift => ClockOffset?.Duration() switch
    {
        { } gap when gap >= ClockAlert => ClockDrift.Alert,
        { } gap when gap >= ClockWarning => ClockDrift.Warning,
        _ => ClockDrift.None
    };
}

/// <summary>
/// Liaison AzuraPortail : plan toutes les 15 s, copie des sons à part pour qu'un gros fichier ne retarde pas le plan.
/// Rien ici ne touche l'audio : portail injoignable = voyant et dernier plan gardé (ADR-84).
/// </summary>
internal sealed class PortalService(PortalPreferences preferences, PortalClient client, PortalPlanStore store,
    PortalMediaCache media, TimeProvider time, ILogger<PortalService> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan HelloInterval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan RetryLimit = TimeSpan.FromMinutes(10);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim planChanged = new(0, 1);
    private readonly object publication = new();
    private readonly Dictionary<Guid, (int Failures, DateTimeOffset NextTry)> retries = [];
    private readonly HashSet<Guid> rejected = [];
    private readonly ConcurrentDictionary<Guid, MediaLoudness> loudness = [];
    private PortalSnapshot snapshot = new();
    private StoredPortalPlan? stored;
    private DateTimeOffset nextHello;
    private volatile bool revoked;
    private volatile bool clockRequested;
    private int generation;

    public PortalSnapshot Snapshot
    {
        get { lock (publication) return snapshot; }
    }

    /// <summary>Plan appliqué : le dernier reçu, même hors ligne. Nul tant qu'aucun n'a été reçu.</summary>
    public PortalPlan? Plan => Volatile.Read(ref stored)?.Plan;

    /// <summary>Copie contrôlée d'un son du plan, nulle si elle n'est pas encore jouable.</summary>
    public string? PlayablePath(PortalMedia sound) => media.PlayablePath(sound);

    /// <summary>Volume mesuré sur la copie, vide tant qu'il ne l'est pas : le son passe alors sans gain.</summary>
    public MediaLoudness Loudness(Guid sound) => loudness.GetValueOrDefault(sound);

    /// <summary>Protège des copies de la purge jusqu'à la libération.</summary>
    public IDisposable Pin(IEnumerable<Guid> sounds) => media.Pin(sounds);

    public event Action? Changed;

    /// <summary>Redemande l'heure du portail au prochain tour (après un refus d'horloge).</summary>
    public void CheckClock() => clockRequested = true;

    /// <summary>Jeton refusé : plus aucun appel avant une nouvelle association.</summary>
    internal bool IsRevoked => revoked;

    /// <summary>401 reçu par un autre envoi ; sans effet si l'association a changé entre-temps.</summary>
    internal void ReportUnauthorized(PortalSettings used)
    {
        if (ReferenceEquals(used, preferences.Current))
            Revoke();
    }

    internal void ReportPlays(PortalPlayCounts counts) => Publish(s => s with { Plays = counts });

    internal void ReportRefusedPlay() => Publish(s => s with { PlayRefused = true });

    internal async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var loaded = await store.LoadAsync(token).ConfigureAwait(false);
            if (loaded is not null && loaded.Address == preferences.Current.Address)
                Volatile.Write(ref stored, loaded);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : plan gardé illisible ({ErrorType})", error.GetType().Name);
        }
        var status = preferences.LoadFailed ? PortalStatus.InvalidSettings
            : preferences.Current.IsPaired ? PortalStatus.Connecting : PortalStatus.NotPaired;
        Publish(s => s with { Status = status, LastSync = stored?.ReceivedAt });
        CountSounds();
    }

    public async Task<PortalPairOutcome> PairAsync(string addressText, string code, CancellationToken token)
    {
        code = code.Trim();
        if (PortalAddress.Parse(addressText) is not { } address || code.Length is 0 or > 32)
            return PortalPairOutcome.InvalidInput;
        var version = typeof(PortalService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? "";
        var result = await client.PairAsync(address, code, version, token).ConfigureAwait(false);
        if (result is not { Status: PortalCall.Ok, Pairing: { } pairing })
        {
            return result.Status switch
            {
                PortalCall.PairingInvalid => PortalPairOutcome.Refused,
                PortalCall.TooManyAttempts => PortalPairOutcome.TooManyAttempts,
                _ => PortalPairOutcome.Unreachable
            };
        }
        if (pairing.Kind != Integrations.Portal.PortalPairing.AntennaLiveKind)
            return PortalPairOutcome.WrongKind;

        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await preferences.SaveAsync(address, pairing.Token, pairing.Name, token).ConfigureAwait(false);
            generation++;
            revoked = false;
            nextHello = default;
            // Une autre adresse : le plan gardé vient peut-être d'une autre station.
            if (stored is { } previous && previous.Address != address)
                DropPlan();
            Publish(s => s with { Status = PortalStatus.Connecting, StationName = "", ClockOffset = null });
        }
        finally { gate.Release(); }
        logger.LogInformation("Portail : appareil associé");
        return PortalPairOutcome.Paired;
    }

    /// <summary>Le jeton et le plan sont oubliés. Les copies restent jusqu'à la purge d'un prochain plan.</summary>
    public async Task DissociateAsync(CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await preferences.ForgetAsync(token).ConfigureAwait(false);
            generation++;
            revoked = false;
            DropPlan();
            Publish(_ => new PortalSnapshot());
        }
        finally { gate.Release(); }
        CountSounds();
        logger.LogInformation("Portail : appareil dissocié");
    }

    internal async Task SynchronizePlanAsync(CancellationToken token)
    {
        var settings = preferences.Current;
        if (!settings.IsPaired || revoked)
            return;
        int started = generation;
        var address = settings.Address!;
        string secret = preferences.ReadToken(settings);

        if (clockRequested || time.GetUtcNow() >= nextHello)
        {
            var hello = await client.HelloAsync(address, secret, token).ConfigureAwait(false);
            if (started != generation)
                return;
            if (hello is { Status: PortalCall.Ok, Hello: { } answer })
            {
                nextHello = time.GetUtcNow() + HelloInterval;
                clockRequested = false;
                var before = Snapshot.Drift;
                Publish(s => s with { StationName = answer.StationName, ClockOffset = hello.ClockOffset });
                if (Snapshot.Drift != ClockDrift.None && Snapshot.Drift != before)
                    logger.LogWarning("Portail : horloge du PC décalée de {Seconds} s", (long)-hello.ClockOffset.TotalSeconds);
            }
        }

        var current = stored;
        var result = await client.PlanAsync(address, secret, current?.ETag, token).ConfigureAwait(false);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (started != generation)
                return;
            switch (result.Status)
            {
                case PortalCall.Ok when result.Body is { } body:
                    StoredPortalPlan next;
                    try
                    {
                        next = new(address, result.ETag, time.GetUtcNow(), body, PortalPlan.Parse(body));
                    }
                    catch (JsonException)
                    {
                        Report(PortalStatus.InvalidPlan);
                        return;
                    }
                    Volatile.Write(ref stored, next);
                    Publish(s => s with { Status = PortalStatus.Connected, LastSync = next.ReceivedAt });
                    CountSounds();
                    Signal();
                    try
                    {
                        await store.SaveAsync(next, token).ConfigureAwait(false);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        logger.LogWarning("Portail : plan non enregistré ({ErrorType})", error.GetType().Name);
                    }
                    break;
                case PortalCall.NotModified:
                    Publish(s => s with { Status = PortalStatus.Connected, LastSync = time.GetUtcNow() });
                    break;
                case PortalCall.Unauthorized:
                    Revoke();
                    break;
                default:
                    Report(PortalStatus.Offline);
                    break;
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// Contrôle les copies présentes, télécharge les manquantes, puis purge. Fonctionne sans réseau et sans association
    /// pour les sons déjà copiés.
    /// </summary>
    internal async Task SynchronizeMediaAsync(CancellationToken token)
    {
        if (Volatile.Read(ref stored) is not { } plan)
            return;
        foreach (var sound in plan.Plan.DistinctMedia)
        {
            if (!ReferenceEquals(plan, Volatile.Read(ref stored)))
                return; // Nouveau plan : il sera repris aussitôt.
            try
            {
                if (await media.VerifyAsync(sound, token).ConfigureAwait(false))
                {
                    Succeeded(sound.Id);
                    continue;
                }
                var settings = preferences.Current;
                if (!settings.IsPaired || revoked || settings.Address != plan.Address ||
                    retries.TryGetValue(sound.Id, out var retry) && time.GetUtcNow() < retry.NextTry)
                    continue;
                int started = generation;
                var copy = await media.CopyAsync(client, settings.Address!, preferences.ReadToken(settings), sound, token)
                    .ConfigureAwait(false);
                switch (copy)
                {
                    case PortalCopy.Ready:
                        Succeeded(sound.Id);
                        break;
                    case PortalCopy.Unauthorized:
                        if (started == generation)
                            Revoke();
                        break;
                    case PortalCopy.BadHash:
                        bool first;
                        lock (rejected)
                            first = rejected.Add(sound.Id);
                        if (first)
                            logger.LogWarning("Portail : son {MediaId} refusé, empreinte différente", sound.Id);
                        Delay(sound.Id);
                        break;
                    default:
                        Delay(sound.Id);
                        break;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Portail : copie impossible ({ErrorType})", error.GetType().Name);
                Delay(sound.Id);
            }
            CountSounds();
        }
        if (ReferenceEquals(plan, Volatile.Read(ref stored)))
            media.Purge(plan.Plan.DistinctMedia.Select(m => m.Id).ToHashSet());
        CountSounds();
        await MeasureAsync(plan, token).ConfigureAwait(false);
    }

    /// <summary>
    /// Mesure le volume des copies contrôlées (POR-04), après les téléchargements : un spot n'attend jamais sa mesure. Les
    /// silences de bord et le tempo trouvés par l'analyse ne servent pas, un son du plan passe en entier.
    /// </summary>
    private async Task MeasureAsync(StoredPortalPlan plan, CancellationToken token)
    {
        var sounds = plan.Plan.DistinctMedia.ToArray();
        foreach (var gone in loudness.Keys.Except(sounds.Select(sound => sound.Id)).ToArray())
            loudness.TryRemove(gone, out _);
        foreach (var sound in sounds)
        {
            if (!ReferenceEquals(plan, Volatile.Read(ref stored)))
                return; // Les copies du nouveau plan d'abord.
            if (loudness.ContainsKey(sound.Id) || media.PlayablePath(sound) is not { } path)
                continue;
            try
            {
                var analysis = await AudioAnalyzer.AnalyzeAsync(path, token).ConfigureAwait(false);
                loudness[sound.Id] = new(analysis.LoudnessLufs, analysis.PeakDbfs);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                loudness[sound.Id] = default;
                logger.LogWarning("Portail : volume du son {MediaId} non mesuré ({ErrorType})", sound.Id, error.GetType().Name);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await LoadAsync(stoppingToken).ConfigureAwait(false);
        await Task.WhenAll(Task.Run(PlanLoopAsync, stoppingToken), Task.Run(MediaLoopAsync, stoppingToken)).ConfigureAwait(false);

        async Task PlanLoopAsync()
        {
            using var timer = new PeriodicTimer(Interval, time);
            do
            {
                await GuardAsync(SynchronizePlanAsync).ConfigureAwait(false);
            } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }

        async Task MediaLoopAsync()
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await GuardAsync(SynchronizeMediaAsync).ConfigureAwait(false);
                await planChanged.WaitAsync(Interval, stoppingToken).ConfigureAwait(false);
            }
        }

        // Une panne inattendue ne doit ni arrêter la liaison ni remonter jusqu'à l'application.
        async Task GuardAsync(Func<CancellationToken, Task> step)
        {
            try
            {
                await step(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Portail : {ErrorType}", error.GetType().Name);
                Report(PortalStatus.Offline);
            }
        }
    }

    public override void Dispose()
    {
        gate.Dispose();
        planChanged.Dispose();
        base.Dispose();
    }

    private void DropPlan()
    {
        Volatile.Write(ref stored, null);
        try { store.Delete(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : plan gardé non supprimé ({ErrorType})", error.GetType().Name);
        }
        Publish(s => s with { LastSync = null });
    }

    private void Revoke()
    {
        revoked = true;
        Report(PortalStatus.Revoked);
    }

    private void Report(PortalStatus status)
    {
        if (Snapshot.Status == status)
            return;
        if (status != PortalStatus.Connected)
            logger.LogWarning("Portail : {Status}", status);
        Publish(s => s with { Status = status });
    }

    private void Succeeded(Guid id)
    {
        retries.Remove(id);
        lock (rejected)
            rejected.Remove(id);
    }

    private void Delay(Guid id)
    {
        int failures = retries.GetValueOrDefault(id).Failures + 1;
        var wait = Interval * Math.Pow(2, Math.Min(failures - 1, 10));
        retries[id] = (failures, time.GetUtcNow() + (wait < RetryLimit ? wait : RetryLimit));
    }

    private void Signal()
    {
        try { planChanged.Release(); }
        catch (SemaphoreFullException) { /* Déjà signalé. */ }
    }

    private void CountSounds()
    {
        var sounds = Volatile.Read(ref stored)?.Plan.DistinctMedia.ToArray() ?? [];
        int missing = sounds.Count(sound => media.PlayablePath(sound) is null);
        int refused;
        lock (rejected)
            refused = sounds.Count(sound => rejected.Contains(sound.Id));
        Publish(s => s with { Sounds = sounds.Length, Missing = missing, Rejected = refused });
    }

    private void Publish(Func<PortalSnapshot, PortalSnapshot> change)
    {
        lock (publication)
        {
            var next = change(snapshot);
            if (next == snapshot)
                return;
            snapshot = next;
        }
        Changed?.Invoke();
    }
}
