using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum OnAirDeskRegieStatus { Disabled, Connecting, Connected, Offline, Unsupported }

/// <summary>Ce que la colonne régie affiche. <c>Message</c> est nul dès que son temps d'affichage est écoulé.</summary>
internal sealed record RegieSnapshot(OnAirDeskRegieStatus Status, OnAirDeskRegieMessage? Message, bool SeenAllowed,
    bool SeenPending, IReadOnlyList<OnAirDeskLiner> Liners)
{
    public static readonly RegieSnapshot Empty = new(OnAirDeskRegieStatus.Disabled, null, false, false, []);
}

/// <summary>
/// Lecture de la régie OnAir-Desk et envoi des accusés « Vu » (OAD-12, OAD-13, ADR-80). Hors du rendu audio : une panne
/// ne change que le voyant de la colonne régie, et le dernier message reste affiché jusqu'à son heure.
/// </summary>
internal sealed class OnAirDeskRegieSync(IntegrationPreferences preferences, TimeProvider time,
    ILogger<OnAirDeskRegieSync> logger, IOnAirDeskRegieTransport transport) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>Serveur trop ancien : nouvel essai espacé, au cas où il serait mis à jour.</summary>
    internal static readonly TimeSpan UnsupportedRetry = TimeSpan.FromMinutes(1);

    private sealed record Received(OnAirDeskRegieStatus Status, OnAirDeskRegie? Regie, long At);

    private readonly SemaphoreSlim wake = new(0, 1);
    private Received latest = new(OnAirDeskRegieStatus.Disabled, null, 0);
    private IntegrationSettings? lastConfiguration;
    private string? pendingSeen;

    public RegieSnapshot Current
    {
        get
        {
            var received = Volatile.Read(ref latest);
            if (received.Regie is not { } regie)
                return RegieSnapshot.Empty with { Status = received.Status };
            var message = regie.Message is { } shown &&
                time.GetElapsedTime(received.At) < TimeSpan.FromMilliseconds(shown.RemainingMs) ? shown : null;
            bool pending = message is not null && Volatile.Read(ref pendingSeen) == message.Id;
            return new(received.Status, message, regie.SeenAllowed, pending, regie.Liners);
        }
    }

    /// <summary>Clic sur « Vu » : envoyé sans attendre le prochain cycle, réessayé tant que le message reste affiché.</summary>
    public void Acknowledge()
    {
        if (Current is not { SeenAllowed: true, Message: { Seen: false } message })
            return;
        Volatile.Write(ref pendingSeen, message.Id);
        try
        {
            wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Un réveil est déjà en attente.
        }
    }

    internal async Task SynchronizeAsync(CancellationToken cancellationToken)
    {
        var settings = preferences.Current;
        if (!ReferenceEquals(lastConfiguration, settings))
        {
            lastConfiguration = settings;
            Forget(OnAirDeskRegieStatus.Connecting);
        }
        if (preferences.LoadFailed || !settings.OnAirDeskEnabled)
        {
            Forget(OnAirDeskRegieStatus.Disabled);
            return;
        }
        var previous = Volatile.Read(ref latest);
        if (previous.Status == OnAirDeskRegieStatus.Unsupported && time.GetElapsedTime(previous.At) < UnsupportedRetry)
            return;

        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            var credential = preferences.ReadToken(settings);
            if (Volatile.Read(ref pendingSeen) is { } id)
            {
                var result = await transport.MarkSeenAsync(settings.Endpoint!, credential, id, attempt.Token).ConfigureAwait(false);
                if (result != OnAirDeskSeenResult.Retry)
                    Interlocked.CompareExchange(ref pendingSeen, null, id);
            }
            long asked = time.GetTimestamp();
            var regie = await transport.ReadRegieAsync(settings.Endpoint!, credential, attempt.Token).ConfigureAwait(false);
            if (!ReferenceEquals(settings, preferences.Current))
                return;
            Volatile.Write(ref latest, new(regie is null ? OnAirDeskRegieStatus.Unsupported : OnAirDeskRegieStatus.Connected,
                regie, asked));
            // Message remplacé ou effacé : l'accusé en attente n'a plus d'objet.
            if (Volatile.Read(ref pendingSeen) is { } waiting && regie?.Message?.Id != waiting)
                Interlocked.CompareExchange(ref pendingSeen, null, waiting);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            if (!ReferenceEquals(settings, preferences.Current))
                return;
            var kept = Volatile.Read(ref latest);
            if (kept.Status != OnAirDeskRegieStatus.Offline)
                logger.LogWarning("Régie OnAir-Desk : {ErrorType}", error.GetType().Name);
            Volatile.Write(ref latest, kept with { Status = OnAirDeskRegieStatus.Offline });
        }
    }

    private void Forget(OnAirDeskRegieStatus status)
    {
        Volatile.Write(ref pendingSeen, null);
        Volatile.Write(ref latest, new(status, null, 0));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
            await wake.WaitAsync(Interval, stoppingToken).ConfigureAwait(false);
        }
    }

    public override void Dispose()
    {
        wake.Dispose();
        base.Dispose();
    }
}
