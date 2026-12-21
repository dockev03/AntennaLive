using AntennaLive.Integrations.AzuraCast;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum AzuraCastStatus { Disabled, NotConfigured, InvalidSettings, Connecting, Online, Degraded, Unauthorized, StationNotFound }

/// <summary>
/// Photo de l'intégration pour l'affichage : dernier Now Playing connu, son heure, l'état du direct (prise d'antenne :
/// <see cref="LiveExpected"/>) et l'heure de reprise du H24 tirée de la grille, grisée si la grille ne répond plus.
/// </summary>
internal sealed record AzuraCastSnapshot(AzuraCastStatus Status, AzuraCastNowPlaying? NowPlaying, DateTimeOffset? Received,
    LiveCheck Live, bool LiveExpected, DateTimeOffset? ResumeAt = null, bool ResumeStale = false,
    IReadOnlyList<AzuraCastScheduleEntry>? Schedule = null, DateTimeOffset? ScheduleReceived = null,
    bool ScheduleStale = false, DateTimeOffset? ScheduleMinute = null)
{
    public static readonly AzuraCastSnapshot Off = new(AzuraCastStatus.Disabled, null, null, LiveCheck.None, false);
}

/// <summary>
/// Lecture périodique du Now Playing AzuraCast (AZC-02) et contrôle de prise d'antenne (AZC-06), ADR-37 ; lecture de la
/// grille pour l'heure de reprise du H24 (AZC-05), ADR-38. Tourne hors de l'interface et du moteur audio : une panne ou une
/// lenteur n'a d'effet que sur le voyant et l'affichage. Le service se réveille chaque seconde pour que l'alerte du direct
/// tombe à l'heure ; l'interrogation suit l'intervalle réglé, doublé après chaque échec jusqu'à 60 s. Un 401 ou un 404
/// ralentit l'interrogation à 60 s sans attendre la tolérance. La grille est lue toutes les <see cref="ScheduleInterval"/> ;
/// sa panne ne change pas le voyant, elle grise seulement l'heure de reprise.
/// </summary>
internal sealed class AzuraCastMonitor(IntegrationPreferences preferences, TimeProvider time,
    ILogger<AzuraCastMonitor> logger, IAzuraCastClient client) : BackgroundService
{
    internal static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan ScheduleInterval = TimeSpan.FromSeconds(60);

    private readonly Lock gate = new();
    private readonly LiveWatch live = new();
    private IntegrationSettings? configuration;
    private DateTimeOffset nextPoll;
    private DateTimeOffset nextSchedule;
    private DateTimeOffset healthySince;
    private int failures;
    private IReadOnlyList<AzuraCastScheduleEntry>? schedule;
    private bool scheduleFresh;
    private bool scheduleFailed;
    private DateTimeOffset? scheduleReceived;
    private AzuraCastSnapshot snapshot = AzuraCastSnapshot.Off;

    public AzuraCastSnapshot Snapshot => Volatile.Read(ref snapshot);
    public event Action? Changed;

    /// <summary>
    /// Prise d'antenne (vrai) ou rendu (faux) par l'opérateur (AZC-05) : arme ou désarme le contrôle de prise d'antenne.
    /// Appelé depuis l'interface, sans attente.
    /// </summary>
    public void SetLiveExpected(bool expected)
    {
        lock (gate)
        {
            live.SetExpected(expected, time.GetUtcNow());
            Publish(Snapshot.Status, Snapshot.NowPlaying, Snapshot.Received);
        }
    }

    // Appelé par la boucle et directement par les tests déterministes.
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        var settings = preferences.Current;
        var now = time.GetUtcNow();
        bool pollNowPlaying, pollSchedule;
        lock (gate)
        {
            if (!ReferenceEquals(configuration, settings))
            {
                configuration = settings;
                nextPoll = now;
                nextSchedule = now;
                healthySince = now;
                failures = 0;
                schedule = null;
                scheduleReceived = null;
                scheduleFresh = scheduleFailed = false;
                live.Observe(null, now);
                Publish(AzuraCastStatus.Connecting, null, null);
            }
            var idle = preferences.LoadFailed ? AzuraCastStatus.InvalidSettings
                : !settings.AzuraCastEnabled ? AzuraCastStatus.Disabled
                : !settings.AzuraCastOrDefault.IsConfigured ? AzuraCastStatus.NotConfigured
                : (AzuraCastStatus?)null;
            if (idle is { } status)
            {
                Publish(status, null, null);
                return;
            }
            pollNowPlaying = now >= nextPoll;
            pollSchedule = now >= nextSchedule;
            if (!pollNowPlaying && !pollSchedule)
            {
                Publish(Snapshot.Status, Snapshot.NowPlaying, Snapshot.Received);
                return;
            }
        }

        var azura = settings.AzuraCastOrDefault;
        if (pollNowPlaying)
        {
            var result = await AttemptAsync(token => client.GetNowPlayingAsync(azura.Endpoint!, azura.Station,
                preferences.ReadAzuraCastKey(azura), token), new AzuraCastFetch(AzuraCastFetchStatus.Unreachable),
                cancellationToken).ConfigureAwait(false);
            now = time.GetUtcNow();
            lock (gate)
            {
                if (!ReferenceEquals(settings, preferences.Current))
                    return;
                Apply(result, azura, now);
            }
        }
        if (pollSchedule)
        {
            var result = await AttemptAsync(token => client.GetScheduleAsync(azura.Endpoint!, azura.Station,
                preferences.ReadAzuraCastKey(azura), token), new AzuraCastSchedule(AzuraCastFetchStatus.Unreachable),
                cancellationToken).ConfigureAwait(false);
            now = time.GetUtcNow();
            lock (gate)
            {
                if (!ReferenceEquals(settings, preferences.Current))
                    return;
                ApplySchedule(result, now);
            }
        }
    }

    // Délai de 5 s par requête ; une panne inattendue devient « injoignable », seul l'arrêt du service remonte.
    private async Task<T> AttemptAsync<T>(Func<CancellationToken, Task<T>> request, T unreachable,
        CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            return await request(attempt.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return unreachable;
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("AzuraCast : {ErrorType}", error.GetType().Name);
            return unreachable;
        }
    }

    private void ApplySchedule(AzuraCastSchedule result, DateTimeOffset now)
    {
        nextSchedule = now + ScheduleInterval;
        if (result is { Status: AzuraCastFetchStatus.Ok, Entries: { } entries })
        {
            schedule = entries;
            scheduleReceived = now;
            scheduleFresh = true;
            scheduleFailed = false;
        }
        else
        {
            if (scheduleFresh || schedule is null)
                logger.LogInformation("AzuraCast : grille indisponible ({Status})", result.Status);
            scheduleFresh = false;
            scheduleFailed = true;
        }
        Publish(Snapshot.Status, Snapshot.NowPlaying, Snapshot.Received);
    }

    private void Apply(AzuraCastFetch result, AzuraCastSettings azura, DateTimeOffset now)
    {
        var interval = TimeSpan.FromSeconds(azura.PollSeconds);
        var previous = Snapshot;
        if (result is { Status: AzuraCastFetchStatus.Ok, NowPlaying: { } nowPlaying })
        {
            failures = 0;
            healthySince = now;
            nextPoll = now + interval;
            live.Observe(nowPlaying.IsLive, now);
            Publish(AzuraCastStatus.Online, nowPlaying, now);
            return;
        }

        live.Observe(null, now);
        if (result.Status is AzuraCastFetchStatus.Unauthorized or AzuraCastFetchStatus.NotFound)
        {
            failures++;
            nextPoll = now + MaxBackoff;
            var refused = result.Status == AzuraCastFetchStatus.Unauthorized
                ? AzuraCastStatus.Unauthorized : AzuraCastStatus.StationNotFound;
            if (previous.Status != refused)
                logger.LogWarning("AzuraCast : {Status}", result.Status);
            Publish(refused, previous.NowPlaying, previous.Received);
            return;
        }

        failures++;
        var backoff = interval * Math.Pow(2, Math.Min(failures, 3));
        nextPoll = now + (backoff < MaxBackoff ? backoff : MaxBackoff);
        bool degraded = failures >= azura.DegradedFailures || now - healthySince >= TimeSpan.FromSeconds(azura.DegradedSeconds);
        var status = degraded ? AzuraCastStatus.Degraded
            : previous.Status == AzuraCastStatus.Online ? AzuraCastStatus.Online : AzuraCastStatus.Connecting;
        if (degraded && previous.Status != AzuraCastStatus.Degraded)
            logger.LogWarning("AzuraCast : mode dégradé ({Status})", result.Status);
        Publish(status, previous.NowPlaying, previous.Received);
    }

    private void Publish(AzuraCastStatus status, AzuraCastNowPlaying? nowPlaying, DateTimeOffset? received)
    {
        var now = time.GetUtcNow();
        var grace = TimeSpan.FromSeconds(preferences.Current.AzuraCastOrDefault.LiveAlertSeconds);
        bool active = status is not (AzuraCastStatus.Disabled or AzuraCastStatus.NotConfigured or AzuraCastStatus.InvalidSettings);
        var check = active ? live.Evaluate(now, grace) : LiveCheck.None;
        var resume = active ? H24Resume.Find(schedule, now) : null;
        var updated = new AzuraCastSnapshot(status, nowPlaying, received, check, live.Expected, resume,
            resume is not null && !scheduleFresh, active ? schedule : null, active ? scheduleReceived : null,
            active && scheduleFailed,
            // La minute en cours, tant qu'une grille est en mémoire : l'affichage avance même quand rien d'autre ne change.
            active && schedule is not null ? new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMinute, now.Offset) : null);
        if (Interlocked.Exchange(ref snapshot, updated) != updated)
            Changed?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await TickAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
        }
    }
}
