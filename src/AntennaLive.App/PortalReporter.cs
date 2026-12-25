using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>Ce que l'interface sait du studio : direct, micro et titre en cours (POR-06).</summary>
internal sealed record PortalStudio(bool Live = false, bool MicOpen = false, PortalNowPlaying? NowPlaying = null);

/// <summary>
/// Envoie au portail les passages réels, les marqueurs puis l'état du studio (POR-05, POR-06, POR-15, ADR-86, ADR-90).
/// Une seule boucle garde l'ordre demandé par le contrat. Portail injoignable : la file attend en base, l'antenne n'en sait rien.
/// </summary>
internal sealed class PortalReporter(PortalPlayRepository plays, AsRunService journal, PortalService portal,
    PortalPreferences preferences, PortalClient client, TimeProvider time, ILogger<PortalReporter> logger,
    PortalNoticeRepository? notices = null) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    /// <summary>Renvoi de l'état inchangé : le contrat demande 15 s au plus, délai réseau compris.</summary>
    internal static readonly TimeSpan StateRefresh = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan StateRetry = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan RetryLimit = TimeSpan.FromMinutes(5);
    /// <summary>Attente de la fin d'un son d'écran avant d'annoncer l'antenne rendue : la validité du dernier état.</summary>
    internal static readonly TimeSpan ReleaseLimit = TimeSpan.FromSeconds(45);
    private const int FailuresPerPass = 3;
    private static readonly Guid Everything = Guid.Empty;

    private readonly Dictionary<Guid, (int Failures, DateTimeOffset NextTry)> retries = [];
    private PortalStudio latest = new();
    private PortalSettings? lastSettings;
    private PortalState? delivered;
    private DateTimeOffset nextState;
    private DateTimeOffset? releasedAt;
    private bool recovered;
    private bool stateRefused;
    /// <summary>Antenne prise depuis le dernier « rendue » accusé par le portail, même s'il n'a jamais reçu la prise.</summary>
    private volatile bool wasLive;
    /// <summary>Relevé du journal à partir duquel tout ce qui est parti avant le rendu d'antenne est connu.</summary>
    private long releaseDrain;

    /// <summary>Appelé par l'interface, sans attente.</summary>
    public void Publish(PortalStudio studio)
    {
        if (studio.Live)
            wasLive = true;
        if (Volatile.Read(ref latest).Live && !studio.Live)
            Interlocked.Exchange(ref releaseDrain, journal.Drains + 2);
        Volatile.Write(ref latest, studio);
    }

    /// <summary>
    /// Fermeture (POR-18) : l'audio et le journal sont arrêtés, l'antenne est rendue. Les passages partent, puis l'état ; ce
    /// qui n'a pas pu partir repartira au prochain démarrage.
    /// </summary>
    internal async Task FinishAsync(CancellationToken token)
    {
        portal.Air.Set(false);
        if (!wasLive)
            return; // Rien à rendre : ne pas retarder la fermeture.
        Publish(new());
        retries.Clear();
        nextState = default;
        stateRefused = false;
        await SynchronizeAsync(token).ConfigureAwait(false);
    }

    /// <summary>L'utilisateur confirme l'envoi au portail actuel des passages gardés pour une autre adresse.</summary>
    public async Task RedirectAsync(CancellationToken token)
    {
        if (preferences.Current is { IsPaired: true, Address: { } address })
        {
            await plays.RedirectAsync(address.AbsoluteUri, token).ConfigureAwait(false);
            if (notices is not null)
                await notices.RedirectMarkersAsync(address.AbsoluteUri, token).ConfigureAwait(false);
        }
    }

    internal async Task SynchronizeAsync(CancellationToken token)
    {
        portal.Air.Seen();
        // Avant tout envoi : le premier état doit déjà compter les passages coupés par un arrêt brutal.
        if (!recovered)
        {
            await plays.RecoverAsync(journal.Session, token).ConfigureAwait(false);
            if (notices is not null)
                await notices.RecoverMarkersAsync(journal.Session, token).ConfigureAwait(false);
            recovered = true;
        }
        var settings = preferences.Current;
        if (settings.Address is not { } address)
            return;
        if (!ReferenceEquals(settings, lastSettings))
        {
            lastSettings = settings;
            retries.Clear();
            delivered = null;
            nextState = default;
            releasedAt = null;
            stateRefused = false;
        }

        // Lus avant les envois : un son d'écran qui finit pendant ce tour sera envoyé au suivant, puis seulement l'état.
        // La prise d'abord : son numéro ne doit jamais être plus récent que l'état annoncé.
        int take = portal.Air.Take;
        var studio = Volatile.Read(ref latest);
        int openSounds = journal.OpenPlanSounds;
        bool journalReady = studio.Live || journal.IsComplete || journal.Drains >= Interlocked.Read(ref releaseDrain);
        if (settings.IsPaired && !portal.IsRevoked)
        {
            await SendPlaysAsync(settings, address, token).ConfigureAwait(false);
            await SendMarkersAsync(settings, address, token).ConfigureAwait(false);
        }

        int unsaved = journal.UnsavedPortalPlays;
        var counts = await plays.CountAsync(address.AbsoluteUri, token).ConfigureAwait(false);
        if (!ReferenceEquals(settings, preferences.Current))
            return;
        portal.ReportPlays(counts);
        if (notices is not null)
            portal.ReportMarkers(await notices.CountMarkersAsync(address.AbsoluteUri, token).ConfigureAwait(false));
        // Antenne reprise après un arrêt brutal : l'interface ne l'a pas encore annoncée, ne surtout pas la dire rendue.
        if (!studio.Live && (portal.Air.IsTaken || !journalReady))
            return;
        if (!settings.IsPaired || portal.IsRevoked || AwaitsAdBreak(studio, openSounds > 0))
            return;
        // Sur disque d'abord : après cet état, le H24 reprend ses écrans, un redémarrage ne doit plus les croire au studio.
        if (!studio.Live && !await portal.Air.FlushAsync(token).ConfigureAwait(false))
            return;
        // Un son encore ouvert n'est pas « terminé », mais l'antenne ne se rend pas file vide sans son passage.
        int pending = counts.Pending + unsaved + (studio.Live ? 0 : openSounds);
        await SendStateAsync(settings, address, studio, pending, take, token).ConfigureAwait(false);
    }

    /// <summary>Élément d'une file : envoi, retrait ou mise à l'écart, et signalement d'un refus.</summary>
    private sealed record Outgoing(Guid Id, Func<Uri, string, Task<PortalCall>> Send, Func<int?, Task> Complete, Action Refused);

    private async Task SendPlaysAsync(PortalSettings settings, Uri address, CancellationToken token)
    {
        if (IsDelayed(Everything))
            return;
        var queue = (await plays.ListPendingAsync(address.AbsoluteUri, token).ConfigureAwait(false)).Select(play =>
        {
            var id = Guid.Parse(play.EventId);
            var started = DateTimeOffset.FromUnixTimeMilliseconds(play.StartedUtcMs);
            var body = new PortalPlay(id, started, started.AddMilliseconds(play.HeardMs), play.PlanItemId, play.MediaId,
                play.MediaPosition, play.Title, play.Artist, play.Isrc, play.Source);
            return new Outgoing(id, (target, secret) => client.SendPlayAsync(target, secret, body, token),
                rejection => plays.CompleteAsync(play.EventId, address.AbsoluteUri, rejection, token), portal.ReportRefusedPlay);
        });
        await SendAsync(settings, address, "passage", queue).ConfigureAwait(false);
    }

    private async Task SendMarkersAsync(PortalSettings settings, Uri address, CancellationToken token)
    {
        if (notices is null || IsDelayed(Everything))
            return;
        var queue = (await notices.ListPendingMarkersAsync(address.AbsoluteUri, token).ConfigureAwait(false)).Select(marker =>
        {
            var id = Guid.Parse(marker.EventId);
            var body = new PortalMarker(id, DateTimeOffset.FromUnixTimeMilliseconds(marker.AtUtcMs), marker.Label);
            return new Outgoing(id, (target, secret) => client.SendMarkerAsync(target, secret, body, token),
                rejection => notices.CompleteMarkerAsync(marker.EventId, rejection, token), portal.ReportRefusedMarker);
        });
        await SendAsync(settings, address, "marqueur", queue).ConfigureAwait(false);
    }

    private async Task SendAsync(PortalSettings settings, Uri address, string kind, IEnumerable<Outgoing> queue)
    {
        string secret = preferences.ReadToken(settings);
        int failures = 0;
        foreach (var item in queue)
        {
            var id = item.Id;
            if (IsDelayed(id))
                continue;
            if (!ReferenceEquals(settings, preferences.Current))
                return;
            var result = await item.Send(address, secret).ConfigureAwait(false);
            if (result is not (PortalCall.Unreachable or PortalCall.TooManyAttempts))
                retries.Remove(Everything);
            switch (result)
            {
                case PortalCall.Ok:
                    await CompleteAsync(null).ConfigureAwait(false);
                    break;
                case PortalCall.Invalid:
                    await RefuseAsync(400).ConfigureAwait(false);
                    break;
                case PortalCall.Conflict:
                    await RefuseAsync(409).ConfigureAwait(false);
                    break;
                case PortalCall.Unauthorized:
                    portal.ReportUnauthorized(settings);
                    return;
                case PortalCall.Unreachable or PortalCall.TooManyAttempts:
                    Delay(Everything);
                    return;
                case PortalCall.ClockSkew:
                    portal.CheckClock();
                    Delay(id);
                    break;
                default:
                    // Un envoi qui échoue seul ne bloque pas les autres ; plusieurs de suite, le portail est en panne.
                    Delay(id);
                    if (++failures == FailuresPerPass)
                        return;
                    break;
            }

            Task CompleteAsync(int? rejection)
            {
                retries.Remove(id);
                return item.Complete(rejection);
            }

            async Task RefuseAsync(int code)
            {
                await CompleteAsync(code).ConfigureAwait(false);
                logger.LogWarning("Portail : {Kind} {EventId} refusé ({Code})", kind, id, code);
                item.Refused();
            }
        }
    }

    /// <summary>
    /// Antenne rendue pendant un son d'écran : annoncer aussitôt la fin du direct, file vide, ferait déclarer cet écran
    /// manqué. L'état attend la fin du son, sans mentir : le précédent expire de lui-même au bout de 45 s.
    /// </summary>
    private bool AwaitsAdBreak(PortalStudio studio, bool adBreakOpen)
    {
        if (studio.Live || !wasLive)
        {
            releasedAt = null;
            return false;
        }
        releasedAt ??= time.GetUtcNow();
        return adBreakOpen && time.GetUtcNow() - releasedAt < ReleaseLimit;
    }

    private async Task SendStateAsync(PortalSettings settings, Uri address, PortalStudio studio, int pending,
        int take, CancellationToken token)
    {
        // Révision et sons manquants d'un même plan appliqué (POR-14) ; 0 tant qu'aucun ne l'est.
        var (revision, missing, kept) = portal.Applied ?? (0, portal.Snapshot.Missing, []);
        var state = new PortalState(studio.Live, studio.MicOpen, revision, missing, pending, studio.NowPlaying, kept);
        var now = time.GetUtcNow();
        if (now < nextState && (stateRefused || delivered is null || state == delivered))
            return;
        var result = await client.SendStateAsync(address, preferences.ReadToken(settings), state, token).ConfigureAwait(false);
        if (!ReferenceEquals(settings, preferences.Current))
            return;
        if (result == PortalCall.Unauthorized)
        {
            portal.ReportUnauthorized(settings);
            return;
        }
        bool ok = result == PortalCall.Ok;
        if (!ok && !stateRefused)
            logger.LogWarning("Portail : état du studio non transmis ({Result})", result);
        stateRefused = !ok;
        // Un échec garde « direct » en mémoire : la fin du direct attend toujours le son d'écran en cours.
        if (ok)
            delivered = state;
        // Reprise entre-temps : seul un état encore actuel solde le direct.
        if (ok && !studio.Live && !Volatile.Read(ref latest).Live)
            wasLive = false;
        if (ok && studio.Live && portal.Air.Acknowledge(take))
            portal.RequestPlan();
        nextState = time.GetUtcNow() + (ok ? StateRefresh : StateRetry);
    }

    private bool IsDelayed(Guid id) => retries.TryGetValue(id, out var retry) && time.GetUtcNow() < retry.NextTry;

    private void Delay(Guid id)
    {
        int failures = retries.GetValueOrDefault(id).Failures + 1;
        var wait = StateRetry * Math.Pow(2, Math.Min(failures - 1, 10));
        retries[id] = (failures, time.GetUtcNow() + (wait < RetryLimit ? wait : RetryLimit));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        bool failing = false;
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
                failing = false;
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                // File illisible : aucun état ne part, il annoncerait un journal complet à tort.
                if (!failing)
                    logger.LogWarning("Portail : envoi des passages en attente ({ErrorType})", error.GetType().Name);
                failing = true;
            }
        }
    }
}
