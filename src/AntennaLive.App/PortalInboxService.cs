using System.IO;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// Changements de dernière minute du portail (POR-13, ADR-89) : lus toutes les 5 s antenne prise, 30 s sinon, avec « Vu »
/// renvoyé jusqu'à l'accusé. Un message n'agit jamais sur le conducteur, il fait seulement relire le plan plus tôt.
/// </summary>
internal sealed class PortalInboxService(PortalPreferences preferences, PortalClient client, PortalService portal,
    PortalNoticeRepository notices, PortalInboxStore store, TimeProvider time, ILogger<PortalInboxService> logger)
    : BackgroundService
{
    internal static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan SeenRetry = TimeSpan.FromSeconds(5);

    private readonly object gate = new();
    /// <summary>« Vu » demandés par l'animateur : vrai une fois l'accusé reçu (ou le message inconnu du portail).</summary>
    private readonly Dictionary<Guid, bool> seen = [];
    private PortalAlert[] messages = [];
    private PortalAlert[] alerts = [];
    private Uri? address;
    private string? etag;
    private DateTimeOffset? lastRead;
    private DateTimeOffset seenRetryAt;
    private long requestedRevision;
    private bool unreadable;
    private volatile bool live;

    /// <summary>Messages à montrer : non vus, fenêtre non finie.</summary>
    public IReadOnlyList<PortalAlert> Alerts => Volatile.Read(ref alerts);

    public event Action? Changed;

    /// <summary>Appelé par l'interface : antenne prise, hors répétition.</summary>
    public void SetLive(bool value) => live = value;

    /// <summary>Sur action de l'animateur seulement. L'alerte disparaît aussitôt, l'envoi attend le réseau.</summary>
    public async Task MarkSeenAsync(Guid message, CancellationToken token)
    {
        PortalAlert? alert;
        string? target;
        lock (gate)
        {
            alert = Array.Find(messages, known => known.Id == message);
            target = address?.AbsoluteUri;
            if (alert is null || target is null || !seen.TryAdd(message, false))
                return;
            seenRetryAt = default;
        }
        Publish();
        await notices.AddSeenAsync(message, target, alert.WindowEnd, token).ConfigureAwait(false);
    }

    internal async Task SynchronizeAsync(CancellationToken token)
    {
        var settings = preferences.Current;
        if (!settings.IsPaired)
        {
            Forget();
            return;
        }
        if (settings.Address != address)
            await LoadAsync(settings.Address!, token).ConfigureAwait(false);
        if (!portal.IsRevoked)
        {
            await SendSeenAsync(settings, token).ConfigureAwait(false);
            var interval = live ? LiveInterval : IdleInterval;
            if (lastRead is null || time.GetUtcNow() - lastRead >= interval)
                await ReadAsync(settings, token).ConfigureAwait(false);
        }
        Publish(); // Une fenêtre finie retire l'alerte, même hors ligne.
    }

    /// <summary>Redémarrage ou nouvelle adresse : la dernière liste gardée et les « Vu » reviennent avant tout réseau.</summary>
    private async Task LoadAsync(Uri target, CancellationToken token)
    {
        var known = await notices.ListSeenAsync(target.AbsoluteUri, token).ConfigureAwait(false);
        StoredPortalInbox? stored = null;
        PortalAlert[] kept = [];
        try
        {
            stored = await store.LoadAsync(token).ConfigureAwait(false);
            if (stored?.Address == target)
                kept = PortalInbox.Parse(stored.Body);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : messages gardés illisibles ({ErrorType})", error.GetType().Name);
        }
        lock (gate)
        {
            address = target;
            messages = kept;
            etag = stored?.Address == target ? stored.ETag : null;
            lastRead = null;
            requestedRevision = 0;
            seen.Clear();
            foreach (var row in known)
                seen[Guid.Parse(row.MessageId)] = row.Sent;
        }
    }

    private void Forget()
    {
        lock (gate)
        {
            address = null;
            messages = [];
            etag = null;
            seen.Clear();
        }
        Publish();
    }

    private async Task SendSeenAsync(PortalSettings settings, CancellationToken token)
    {
        Guid[] unsent;
        lock (gate)
        {
            if (time.GetUtcNow() < seenRetryAt)
                return;
            unsent = [.. seen.Where(entry => !entry.Value).Select(entry => entry.Key)];
        }
        if (unsent.Length == 0)
            return;
        string secret = preferences.ReadToken(settings);
        foreach (var message in unsent)
        {
            var result = await client.MarkSeenAsync(settings.Address!, secret, message, token).ConfigureAwait(false);
            if (!ReferenceEquals(settings, preferences.Current))
                return;
            if (result == PortalCall.Unauthorized)
            {
                portal.ReportUnauthorized(settings);
                return;
            }
            // 404 : le message n'existe plus au portail, ne pas insister.
            if (result is not (PortalCall.Ok or PortalCall.NotFound))
            {
                lock (gate)
                    seenRetryAt = time.GetUtcNow() + SeenRetry;
                return;
            }
            lock (gate)
                seen[message] = true;
            await notices.CompleteSeenAsync(message, token).ConfigureAwait(false);
        }
    }

    private async Task ReadAsync(PortalSettings settings, CancellationToken token)
    {
        lastRead = time.GetUtcNow();
        var result = await client.InboxAsync(settings.Address!, preferences.ReadToken(settings), etag, token)
            .ConfigureAwait(false);
        if (!ReferenceEquals(settings, preferences.Current))
            return;
        if (result.Status == PortalCall.Unauthorized)
        {
            portal.ReportUnauthorized(settings);
            return;
        }
        if (result is { Status: PortalCall.Ok, Body: { } body })
        {
            PortalAlert[] received;
            try
            {
                received = PortalInbox.Parse(body);
            }
            catch (JsonException)
            {
                if (!unreadable)
                    logger.LogWarning("Portail : messages illisibles");
                unreadable = true;
                return;
            }
            unreadable = false;
            lock (gate)
            {
                messages = received;
                etag = result.ETag;
            }
            try
            {
                await store.SaveAsync(new(settings.Address!, result.ETag, body), token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Portail : messages non enregistrés ({ErrorType})", error.GetType().Name);
            }
        }
        // Le plan porte le changement : le relire tout de suite s'il est plus ancien, une fois par révision.
        long latest = messages.Length == 0 ? 0 : messages.Max(message => message.Revision);
        if (latest > (portal.Plan?.Revision ?? 0) && latest > requestedRevision)
        {
            requestedRevision = latest;
            portal.RequestPlan();
        }
        await notices.PurgeSeenAsync(time.GetUtcNow(), token).ConfigureAwait(false);
    }

    private void Publish()
    {
        lock (gate)
        {
            var now = time.GetUtcNow();
            PortalAlert[] next = [.. messages
                .Where(message => message.SeenAt is null && message.WindowEnd > now && !seen.ContainsKey(message.Id))
                .OrderBy(message => message.DueAt)];
            if (next.SequenceEqual(alerts))
                return;
            Volatile.Write(ref alerts, next);
        }
        Changed?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        bool failing = false;
        using var timer = new PeriodicTimer(Tick, time);
        do
        {
            try
            {
                await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
                failing = false;
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                if (!failing)
                    logger.LogWarning("Portail : messages ({ErrorType})", error.GetType().Name);
                failing = true;
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
