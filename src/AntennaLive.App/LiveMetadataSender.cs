using AntennaLive.Integrations.AzuraCast;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>État de l'envoi du titre du direct, pour le badge MÉTADONNÉES du bandeau.</summary>
internal enum LiveMetadataStatus
{
    /// <summary>Envoi désactivé, AzuraCast désactivé ou antenne non prise : rien à montrer.</summary>
    Off,
    /// <summary>Antenne prise, aucun titre envoyé pour l'instant.</summary>
    Waiting,
    Sent,
    /// <summary>AzuraCast ou Icecast n'a pas répondu, ou a répondu par une erreur.</summary>
    Failed,
    /// <summary>Clé API ou identifiants Icecast refusés (401, 403).</summary>
    Refused,
    /// <summary>Mode choisi sans adresse, clé ou mot de passe.</summary>
    NotConfigured,
    /// <summary>Envoi accepté par l'API, mais le Now Playing d'AzuraCast ne reprend pas le titre (AZC-08).</summary>
    NotTakenUp
}

/// <summary>
/// Envoi du titre en cours pendant le direct (AZC-04, ADR-38), par l'API AzuraCast ou par Icecast selon le réglage.
/// <list type="bullet">
/// <item>Seulement entre la prise et le rendu d'antenne ; après le rendu, rien n'est envoyé.</item>
/// <item>Seulement au changement de titre : un titre déjà tenté n'est pas renvoyé, sauf après une nouvelle prise
/// d'antenne ou un changement de réglage.</item>
/// <item>Un seul nouvel essai, <see cref="RetryDelay"/> après un échec (ni un refus d'accès, ni un réglage absent), si le
/// titre joue encore.</item>
/// <item>Par l'API AzuraCast, la reprise du titre est contrôlée dans le Now Playing (AZC-08, ADR-77) : c'est elle qui
/// alimente l'historique d'AzuraCast. Au moins <see cref="ConfirmationReads"/> lectures et <see cref="ConfirmationDelay"/>
/// sans le titre donnent <see cref="LiveMetadataStatus.NotTakenUp"/> ; aucune lecture, aucune alerte.</item>
/// <item>Une seule requête à la fois, seul le dernier titre compte ; délai de <see cref="Timeout"/>.</item>
/// </list>
/// <see cref="Publish"/> est appelé depuis l'interface sans attente ; l'envoi tourne sur un autre thread, jamais sur le
/// moteur audio. Une panne n'a d'effet que sur le badge. Ni la clé, ni le mot de passe, ni le titre ne sont journalisés.
/// </summary>
internal sealed class LiveMetadataSender(IntegrationPreferences preferences, AzuraCastMonitor monitor, TimeProvider time,
    ILogger<LiveMetadataSender> logger, IAzuraCastClient azuraCast, IIcecastMetadataClient icecast) : BackgroundService
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan ConfirmationDelay = TimeSpan.FromSeconds(30);
    internal const int ConfirmationReads = 2;

    private readonly SemaphoreSlim signal = new(0, 1);
    private LiveMetadata? pending;
    private LiveMetadata? attempted;
    private IntegrationSettings? attemptedWith;
    private int status;
    private DateTimeOffset? retryAt;
    // Envoi accepté dont la reprise reste à voir dans le Now Playing : null dès que le titre y est.
    private DateTimeOffset? sentAt;
    private DateTimeOffset? lastRead;
    private int reads;

    public LiveMetadataStatus Status => (LiveMetadataStatus)Volatile.Read(ref status);
    public event Action? Changed;

    /// <summary>Titre en cours du conducteur ou des lecteurs A/B ; null si rien ne joue (le dernier titre envoyé reste).</summary>
    public void Publish(LiveMetadata? current)
    {
        Volatile.Write(ref pending, current is { IsEmpty: false } ? current : null);
        Signal();
    }

    private void Signal()
    {
        try
        {
            if (signal.CurrentCount == 0)
                signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Un réveil est déjà en attente : il lira le dernier titre.
        }
        catch (ObjectDisposedException)
        {
            // Arrêt de l'application.
        }
    }

    // Appelé par la boucle (un seul envoi à la fois) et directement par les tests déterministes.
    internal async Task SendPendingAsync(CancellationToken cancellationToken)
    {
        var settings = preferences.Current;
        var azura = settings.AzuraCastOrDefault;
        if (!settings.AzuraCastEnabled || azura.Metadata == LiveMetadataMode.None || !monitor.Snapshot.LiveExpected)
        {
            attempted = null;
            attemptedWith = null;
            retryAt = sentAt = null;
            Set(LiveMetadataStatus.Off);
            return;
        }
        if (Volatile.Read(ref pending) is not { } track)
        {
            if (attempted is null)
                Set(LiveMetadataStatus.Waiting);
            return;
        }
        bool retry = false;
        if (track == attempted && ReferenceEquals(settings, attemptedWith))
        {
            if (retryAt is not { } due || time.GetUtcNow() < due)
            {
                Confirm(track);
                return;
            }
            retry = true;
        }
        attempted = track;
        attemptedWith = settings;
        retryAt = sentAt = null;

        var result = await SendAsync(settings, track, cancellationToken).ConfigureAwait(false);
        var next = result switch
        {
            null => LiveMetadataStatus.NotConfigured,
            AzuraCastFetchStatus.Ok => LiveMetadataStatus.Sent,
            AzuraCastFetchStatus.Unauthorized => LiveMetadataStatus.Refused,
            _ => LiveMetadataStatus.Failed
        };
        if (next is not LiveMetadataStatus.Sent && next != Status)
            logger.LogWarning("Métadonnées du direct ({Mode}) : {Status}", azura.Metadata, result?.ToString() ?? "non configuré");
        if (next == LiveMetadataStatus.Failed && !retry)
            retryAt = time.GetUtcNow() + RetryDelay;
        if (next == LiveMetadataStatus.Sent && azura.Metadata == LiveMetadataMode.AzuraCast)
        {
            sentAt = time.GetUtcNow();
            lastRead = null;
            reads = 0;
        }
        Set(next);
    }

    // Compte les lectures du Now Playing reçues après l'envoi, jusqu'à y voir le titre.
    private void Confirm(LiveMetadata track)
    {
        var snapshot = monitor.Snapshot;
        if (sentAt is not { } sent || snapshot.Status != AzuraCastStatus.Online || snapshot.Received is not { } received ||
            received <= sent || snapshot.NowPlaying is not { } playing)
            return;
        if (Matches(playing.Current, track))
        {
            sentAt = null;
            Set(LiveMetadataStatus.Sent);
            return;
        }
        if (received != lastRead)
        {
            lastRead = received;
            reads++;
        }
        if (reads < ConfirmationReads || received - sent < ConfirmationDelay || Status == LiveMetadataStatus.NotTakenUp)
            return;
        logger.LogWarning("Métadonnées du direct : titre non repris par AzuraCast");
        Set(LiveMetadataStatus.NotTakenUp);
    }

    private static bool Matches(AzuraCastSong? song, LiveMetadata track) =>
        song is not null && string.Equals(song.Title.Trim(), track.Title, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(song.Artist.Trim(), track.Artist, StringComparison.OrdinalIgnoreCase);

    // Null : le mode choisi n'a pas ses réglages.
    private async Task<AzuraCastFetchStatus?> SendAsync(IntegrationSettings settings, LiveMetadata track,
        CancellationToken cancellationToken)
    {
        var azura = settings.AzuraCastOrDefault;
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            if (azura.Metadata == LiveMetadataMode.AzuraCast)
            {
                if (!azura.IsConfigured || preferences.ReadAzuraCastKey(azura) is not { } key)
                    return null;
                return await azuraCast.UpdateMetadataAsync(azura.Endpoint!, azura.Station, key, track, attempt.Token)
                    .ConfigureAwait(false);
            }
            var access = azura.IcecastOrDefault;
            if (!access.IsConfigured || preferences.ReadIcecastPassword(access) is not { } password)
                return null;
            return await icecast.UpdateAsync(access.Endpoint!, access.Mount, access.User, password, track, attempt.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return AzuraCastFetchStatus.Unreachable;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Métadonnées du direct : {ErrorType}", error.GetType().Name);
            return AzuraCastFetchStatus.Unreachable;
        }
    }

    private void Set(LiveMetadataStatus value)
    {
        if (Interlocked.Exchange(ref status, (int)value) != (int)value)
            Changed?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Prise ou rendu d'antenne, et changement de réglage : relire l'état sans attendre un nouveau titre.
        monitor.Changed += Signal;
        preferences.Changed += Signal;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Un nouvel essai en attente réveille la boucle chaque seconde ; sinon seuls les signaux comptent.
                var wait = retryAt is null ? System.Threading.Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(1);
                await signal.WaitAsync(wait, stoppingToken).ConfigureAwait(false);
                await SendPendingAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        finally
        {
            monitor.Changed -= Signal;
            preferences.Changed -= Signal;
        }
    }

    public override void Dispose()
    {
        signal.Dispose();
        base.Dispose();
    }
}
