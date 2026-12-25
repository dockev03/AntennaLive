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
    /// <summary>File des marqueurs (POR-15).</summary>
    public PortalMarkerCounts Markers { get; init; }
    public bool MarkerRefused { get; init; }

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
    PortalMediaCache media, TimeProvider time, ILogger<PortalService> logger, PortalLibraryRepository? library = null,
    StudioPlayers? players = null, PortalRundownStore? rundownStore = null) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);
    /// <summary>Dans la minute qui suit l'accusé de la prise d'antenne (POR-16).</summary>
    internal static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan HelloInterval = TimeSpan.FromHours(1);
    internal static readonly TimeSpan RetryLimit = TimeSpan.FromMinutes(10);
    internal static readonly TimeSpan RundownInterval = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim planChanged = new(0, 1);
    private readonly SemaphoreSlim planRequested = new(0, 1);
    private readonly object publication = new();
    private readonly Dictionary<Guid, (int Failures, DateTimeOffset NextTry)> retries = [];
    private readonly HashSet<Guid> rejected = [];
    private readonly ConcurrentDictionary<Guid, MediaLoudness> loudness = [];
    private readonly ConcurrentDictionary<DateOnly, StoredPortalRundowns> days = [];
    private readonly HashSet<long> unmeasurable = [];
    private readonly ConcurrentDictionary<Guid, bool> unreadable = [];
    private StoredPortalPlan? saved;
    private volatile bool planDropped;
    private PortalSnapshot snapshot = new();
    private (PortalPlan Plan, int Missing)? inLibrary;
    private (PortalPlan Plan, int Missing, IReadOnlyList<Guid> Kept)? inRundown;
    private (long Revision, int Missing, IReadOnlyList<Guid> Kept)? applied;
    private readonly Dictionary<Guid, PortalScreenVersion> screens = [];
    private Task screensSaved = Task.CompletedTask;
    private StoredPortalPlan? stored;
    private DateTimeOffset nextHello;
    private volatile bool revoked;
    private volatile bool clockRequested;
    private int generation;

    /// <summary>Prise d'antenne et droit de lancer les écrans (POR-16).</summary>
    public PortalAir Air { get; } = new(store, time, logger);

    /// <summary>Délai avant la prochaine lecture du plan.</summary>
    internal TimeSpan PlanInterval => Air.IsWatching ? WatchInterval : Interval;

    /// <summary>Faux si l'analyse n'a pas su lire cette copie, pourtant conforme : l'écran entier ne part pas (POR-17).</summary>
    public bool IsReadable(Guid sound) => !unreadable.ContainsKey(sound);

    public PortalSnapshot Snapshot
    {
        get { lock (publication) return snapshot; }
    }

    /// <summary>Plan appliqué : le dernier reçu, même hors ligne. Nul tant qu'aucun n'a été reçu.</summary>
    public PortalPlan? Plan => Volatile.Read(ref stored)?.Plan;

    /// <summary>
    /// Dernière révision réellement en place au conducteur et en médiathèque, avec ses sons sans copie valide (POR-14).
    /// Nulle tant qu'aucun plan n'a été appliqué : un plan seulement lu n'est pas annoncé.
    /// </summary>
    public (long Revision, int Missing, IReadOnlyList<Guid> Kept)? Applied
    {
        get { lock (publication) return applied; }
    }

    /// <summary>
    /// Le conducteur suit <paramref name="plan"/>, avec <paramref name="missing"/> sons sans copie jouable. Parmi les écrans
    /// <paramref name="started"/>, ceux que le plan change ou retire gardent leur ancienne version (<c>keptItems</c>).
    /// </summary>
    internal void RundownApplied(PortalPlan plan, int missing, IEnumerable<Guid>? started = null)
    {
        var received = Volatile.Read(ref stored)?.ReceivedAt ?? time.GetUtcNow();
        lock (publication)
        {
            var kept = (started ?? []).Where(id => screens.TryGetValue(id, out var version) &&
                (plan.Items.FirstOrDefault(item => item.Id == id) is { } item
                    ? PortalScreenVersion.Of(item) != version : version.WindowEnd > received));
            // Pour un même plan, la liste ne perd rien ; l'instance ne change qu'avec son contenu (état renvoyé au changement).
            var previous = inRundown is { } last && ReferenceEquals(last.Plan, plan) ? last.Kept : applied?.Kept ?? [];
            Guid[] next = [.. (inRundown is { } same && ReferenceEquals(same.Plan, plan) ? kept.Union(same.Kept) : kept).Order()];
            inRundown = (plan, missing, next.SequenceEqual(previous) ? previous : next);
            Promote();
        }
    }

    /// <summary>Le conducteur porte désormais cette version de l'écran, qui n'a pas commencé.</summary>
    internal void ScreenPlaced(PortalPlanItem item)
    {
        var version = PortalScreenVersion.Of(item);
        lock (publication)
        {
            if (screens.TryGetValue(item.Id, out var known) && known == version)
                return;
            screens[item.Id] = version;
            var old = time.GetUtcNow().AddDays(-2);
            foreach (var id in screens.Where(screen => screen.Value.WindowEnd < old).Select(screen => screen.Key).ToList())
                screens.Remove(id);
            screensSaved = SaveScreensAsync(screensSaved, new(screens));
        }
    }

    internal Task ScreensSaved
    {
        get { lock (publication) return screensSaved; }
    }

    /// <summary>Écritures à la suite, hors du fil appelant.</summary>
    private async Task SaveScreensAsync(Task previous, Dictionary<Guid, PortalScreenVersion> versions)
    {
        await previous.ConfigureAwait(false);
        try
        {
            await Task.Run(() => store.SaveScreensAsync(versions, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : versions des écrans non gardées ({ErrorType})", error.GetType().Name);
        }
    }

    private void LibraryApplied(PortalPlan plan, int missing)
    {
        lock (publication)
        {
            inLibrary = (plan, missing);
            Promote();
        }
    }

    private void Promote()
    {
        if (inLibrary is { } library && inRundown is { } rundown && ReferenceEquals(library.Plan, rundown.Plan))
            applied = (library.Plan.Revision, Math.Max(library.Missing, rundown.Missing), rundown.Kept);
    }

    /// <summary>Relit le plan sans attendre le prochain tour (message d'une révision plus haute, POR-13).</summary>
    public void RequestPlan() => Release(planRequested);

    internal bool IsPlanRequested => planRequested.CurrentCount > 0;

    /// <summary>Copie contrôlée d'un son du plan, nulle si elle n'est pas encore jouable.</summary>
    public string? PlayablePath(PortalMedia sound) => media.PlayablePath(sound);

    /// <summary>Volume mesuré sur la copie, vide tant qu'il ne l'est pas : le son passe alors sans gain.</summary>
    public MediaLoudness Loudness(Guid sound) => loudness.GetValueOrDefault(sound);

    /// <summary>Protège des copies de la purge jusqu'à la libération.</summary>
    public IDisposable Pin(IEnumerable<Guid> sounds) => media.Pin(sounds);

    public event Action? Changed;

    /// <summary>Entrées de médiathèque des chroniques et sons libres modifiées (POR-08).</summary>
    public event Action<IReadOnlyList<long>>? LibraryChanged;

    /// <summary>Conducteurs d'hier et d'aujourd'hui, même hors ligne (POR-10).</summary>
    public IReadOnlyList<PortalRundownDay> Rundowns => [.. days.Values.Select(day => day.Day).OrderBy(day => day.Date)];

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).DateTime);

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

    internal void ReportMarkers(PortalMarkerCounts counts) => Publish(s => s with { Markers = counts });

    internal void ReportRefusedMarker() => Publish(s => s with { MarkerRefused = true });

    private async Task LoadScreensAsync(CancellationToken token)
    {
        try
        {
            var versions = await store.LoadScreensAsync(token).ConfigureAwait(false);
            lock (publication)
            {
                foreach (var (id, version) in versions)
                    screens.TryAdd(id, version);
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : versions des écrans illisibles ({ErrorType})", error.GetType().Name);
        }
    }

    internal async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var loaded = await store.LoadAsync(token).ConfigureAwait(false);
            if (loaded is not null && loaded.Address == preferences.Current.Address)
            {
                await LoadScreensAsync(token).ConfigureAwait(false);
                Volatile.Write(ref stored, loaded);
                saved = loaded;
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : plan gardé illisible ({ErrorType})", error.GetType().Name);
        }
        foreach (var date in new[] { Today.AddDays(-1), Today })
        {
            try
            {
                if (rundownStore is not null && await rundownStore.LoadAsync(date, token).ConfigureAwait(false) is { } day &&
                    day.Address == preferences.Current.Address)
                    days[date] = day;
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Portail : conducteurs gardés illisibles ({ErrorType})", error.GetType().Name);
            }
        }
        var status = preferences.LoadFailed ? PortalStatus.InvalidSettings
            : preferences.Current.IsPaired ? PortalStatus.Connecting : PortalStatus.NotPaired;
        Publish(s => s with { Status = status, LastSync = stored?.ReceivedAt });
        CountSounds();
        // Avant tout départ : un son périmé ou retiré ne doit pas redevenir lançable au redémarrage.
        await PublishGatesAsync(token).ConfigureAwait(false);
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
        var take = Air.PlanRequested(); // Avant la demande : un plan demandé avant l'accusé ne confirme rien.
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
                    await SavePlanAsync(next, token).ConfigureAwait(false);
                    Air.PlanReceived(take);
                    break;
                case PortalCall.NotModified:
                    if (current is not null)
                        await SavePlanAsync(current, token).ConfigureAwait(false);
                    Air.PlanReceived(take); // Inchangé, donc confirmé.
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

    private async Task SavePlanAsync(StoredPortalPlan plan, CancellationToken token)
    {
        if (ReferenceEquals(saved, plan))
            return;
        try
        {
            await store.SaveAsync(plan, token).ConfigureAwait(false);
            saved = plan;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : plan non enregistré ({ErrorType})", error.GetType().Name);
        }
    }

    internal async Task SynchronizeRundownsAsync(CancellationToken token)
    {
        var settings = preferences.Current;
        if (!settings.IsPaired || revoked)
            return;
        int started = generation;
        var address = settings.Address!;
        string secret = preferences.ReadToken(settings);
        var today = Today;
        foreach (var date in new[] { today.AddDays(-1), today })
        {
            days.TryGetValue(date, out var current);
            var result = await client.RundownsAsync(address, secret, date, current?.ETag, token).ConfigureAwait(false);
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (started != generation)
                    return;
                if (result.Status == PortalCall.Unauthorized)
                {
                    Revoke();
                    return;
                }
                if (result is not { Status: PortalCall.Ok, Body: { } body })
                    continue; // Inchangé ou injoignable : le dernier reçu sert encore.
                StoredPortalRundowns next;
                try
                {
                    next = new(address, result.ETag, body, PortalRundownDay.Parse(body));
                }
                catch (JsonException)
                {
                    logger.LogWarning("Portail : conducteurs illisibles");
                    continue;
                }
                if (next.Day.Date != date)
                    continue;
                days[date] = next;
                Signal();
                Changed?.Invoke();
                if (rundownStore is null)
                    continue;
                try
                {
                    await rundownStore.SaveAsync(next, token).ConfigureAwait(false);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning("Portail : conducteurs non enregistrés ({ErrorType})", error.GetType().Name);
                }
            }
            finally { gate.Release(); }
        }
        foreach (var old in days.Keys.Where(date => date < today.AddDays(-1)).ToArray())
            days.TryRemove(old, out _);
        try { rundownStore?.Keep(today.AddDays(-1), today); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : anciens conducteurs non supprimés ({ErrorType})", error.GetType().Name);
        }
    }

    /// <summary>Sons à copier : ceux du plan, puis les sons libres des conducteurs gardés.</summary>
    private PortalMedia[] WantedSounds() =>
        [.. (Volatile.Read(ref stored)?.Plan.DistinctMedia ?? [])
            .Concat(days.Values.SelectMany(day => day.Day.Sounds)).DistinctBy(sound => sound.Id)];

    private HashSet<long> BusyMedia()
    {
        var busy = new HashSet<long>();
        if (players is null)
            return busy;
        foreach (var id in Enum.GetValues<PlayerId>())
        {
            var snapshot = players[id].Snapshot;
            if (snapshot.State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused &&
                snapshot.Display?.MediaId is { } playing)
                busy.Add(playing);
        }
        return busy;
    }

    private async Task PublishGatesAsync(CancellationToken token)
    {
        if (library is not null && players is not null)
            players.SetPortalSounds(await library.ListGatesAsync(token).ConfigureAwait(false));
    }

    /// <summary>
    /// Met la médiathèque au niveau du dernier plan et des conducteurs gardés (POR-08). Un portail injoignable ne change
    /// rien ; un plan gardé illisible non plus.
    /// </summary>
    internal async Task SynchronizeLibraryAsync(CancellationToken token)
    {
        var plan = Volatile.Read(ref stored)?.Plan;
        // Compté avant d'écrire la médiathèque : une copie arrivée entre-temps n'y est pas encore.
        int missing = plan?.DistinctMedia.Count(sound => media.PlayablePath(sound) is null) ?? 0;
        if (library is null)
        {
            if (plan is not null)
                LibraryApplied(plan, missing);
            return;
        }
        if (plan is not null)
            planDropped = false;
        else if (!planDropped && (preferences.LoadFailed || preferences.Current.IsPaired))
            return;
        var entries = new List<PortalLibraryEntry>();
        foreach (var item in plan?.Items.Where(item => !item.IsAdBreak) ?? [])
        {
            foreach (var sound in item.Media)
            {
                entries.Add(new(new(item.Id, sound.Id, sound.Position, item.Kind, item.Label, item.Intro, item.DueAt,
                    item.WindowEnd, sound.ExpiresAt, true, item.Mode == PortalMode.Strict), sound.Title, sound.Artist, sound.Duration,
                    media.PlayablePath(sound) ?? ""));
            }
        }
        foreach (var sound in days.Values.SelectMany(day => day.Day.Sounds).DistinctBy(sound => sound.Id))
        {
            entries.Add(new(new(null, sound.Id, 0, PortalSound.Free, sound.Title, null, null, null, sound.ExpiresAt, true),
                sound.Title, null, sound.Duration, media.PlayablePath(sound) ?? ""));
        }
        var (changed, deferred) = await library.ApplyAsync(entries, BusyMedia(), time.GetUtcNow(), token).ConfigureAwait(false);
        if (changed.Count > 0)
        {
            await PublishGatesAsync(token).ConfigureAwait(false);
            LibraryChanged?.Invoke(changed);
        }
        if (plan is not null && !deferred)
            LibraryApplied(plan, missing);
    }

    private async Task MeasureLibraryAsync(CancellationToken token)
    {
        if (library is null)
            return;
        var measured = new List<long>();
        foreach (var (id, path) in await library.ListUnmeasuredAsync(token).ConfigureAwait(false))
        {
            if (unmeasurable.Contains(id) || !File.Exists(path))
                continue;
            try
            {
                var analysis = await AudioAnalyzer.AnalyzeAsync(path, token).ConfigureAwait(false);
                if (analysis.LoudnessLufs is null)
                    unmeasurable.Add(id);
                await library.SaveLoudnessAsync(id, new(analysis.LoudnessLufs, analysis.PeakDbfs), token).ConfigureAwait(false);
                measured.Add(id);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                unmeasurable.Add(id);
                logger.LogWarning("Portail : volume du média {MediaId} non mesuré ({ErrorType})", id, error.GetType().Name);
            }
        }
        if (measured.Count > 0)
            LibraryChanged?.Invoke(measured);
    }

    /// <summary>
    /// Contrôle les copies présentes, télécharge les manquantes, puis purge. Fonctionne sans réseau et sans association
    /// pour les sons déjà copiés.
    /// </summary>
    internal async Task SynchronizeMediaAsync(CancellationToken token)
    {
        var plan = Volatile.Read(ref stored);
        // La médiathèque d'abord : une chronique retirée se grise sans attendre les téléchargements.
        await SynchronizeLibraryAsync(token).ConfigureAwait(false);
        var wanted = WantedSounds();
        foreach (var sound in wanted)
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
                if (!settings.IsPaired || revoked || (plan is not null && settings.Address != plan.Address) ||
                    retries.TryGetValue(sound.Id, out var retry) && time.GetUtcNow() < retry.NextTry)
                    continue;
                int started = generation;
                var copy = await media.CopyAsync(client, settings.Address!, preferences.ReadToken(settings), sound, token)
                    .ConfigureAwait(false);
                switch (copy)
                {
                    case PortalCopy.Ready:
                        Succeeded(sound.Id);
                        await SynchronizeLibraryAsync(token).ConfigureAwait(false);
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
        await SynchronizeLibraryAsync(token).ConfigureAwait(false);
        if (plan is not null && ReferenceEquals(plan, Volatile.Read(ref stored)))
        {
            var keep = WantedSounds().Select(sound => sound.Id).ToHashSet();
            if (library is not null)
                keep.UnionWith(await library.ListUsedSoundsAsync(BusyMedia(), token).ConfigureAwait(false));
            media.Purge(keep);
        }
        CountSounds();
        if (plan is not null)
            await MeasureAsync(plan, token).ConfigureAwait(false);
        await MeasureLibraryAsync(token).ConfigureAwait(false);
    }

    /// <summary>
    /// Mesure le volume des copies contrôlées (POR-04), après les téléchargements : un spot n'attend jamais sa mesure. Les
    /// silences de bord et le tempo trouvés par l'analyse ne servent pas, un son du plan passe en entier.
    /// </summary>
    private async Task MeasureAsync(StoredPortalPlan plan, CancellationToken token)
    {
        // Les chroniques sont mesurées à part, leur volume va en médiathèque.
        var sounds = plan.Plan.Items.Where(item => item.IsAdBreak).SelectMany(item => item.Media).DistinctBy(s => s.Id).ToArray();
        foreach (var gone in loudness.Keys.Except(sounds.Select(sound => sound.Id)).ToArray())
        {
            loudness.TryRemove(gone, out _);
            unreadable.TryRemove(gone, out _);
        }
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
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Portail : son {MediaId} pas encore analysé ({ErrorType})", sound.Id, error.GetType().Name);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                loudness[sound.Id] = default;
                unreadable[sound.Id] = true;
                logger.LogWarning("Portail : volume du son {MediaId} non mesuré ({ErrorType})", sound.Id, error.GetType().Name);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await LoadAsync(stoppingToken).ConfigureAwait(false);
        await Task.WhenAll(Task.Run(PlanLoopAsync, stoppingToken), Task.Run(MediaLoopAsync, stoppingToken),
            Task.Run(RundownLoopAsync, stoppingToken)).ConfigureAwait(false);

        async Task PlanLoopAsync()
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await GuardAsync(SynchronizePlanAsync).ConfigureAwait(false);
                await planRequested.WaitAsync(PlanInterval, stoppingToken).ConfigureAwait(false);
            }
        }

        async Task RundownLoopAsync()
        {
            using var timer = new PeriodicTimer(RundownInterval, time);
            do
            {
                await GuardAsync(SynchronizeRundownsAsync).ConfigureAwait(false);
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
        planRequested.Dispose();
        base.Dispose();
    }

    private void DropPlan()
    {
        planDropped = true; // Autre station ou dissociation : ses chroniques ne valent plus.
        Volatile.Write(ref stored, null);
        saved = null;
        Air.Forget();
        lock (publication)
        {
            inLibrary = null;
            inRundown = null;
            applied = null;
            screens.Clear();
        }
        try { store.Delete(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : plan gardé non supprimé ({ErrorType})", error.GetType().Name);
        }
        days.Clear();
        try { rundownStore?.Keep(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : conducteurs gardés non supprimés ({ErrorType})", error.GetType().Name);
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

    private void Signal() => Release(planChanged);

    private static void Release(SemaphoreSlim signal)
    {
        try { signal.Release(); }
        catch (SemaphoreFullException) { /* Déjà signalé. */ }
    }

    private void CountSounds()
    {
        var sounds = Volatile.Read(ref stored)?.Plan.DistinctMedia.ToArray() ?? [];
        int missing = sounds.Count(sound => media.PlayablePath(sound) is null);
        int refused;
        lock (rejected)
            refused = WantedSounds().Count(sound => rejected.Contains(sound.Id)); // Sons libres compris : signalés.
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
