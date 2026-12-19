using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal sealed class OnAirDeskPlaySync(AsRunRepository journal, IntegrationPreferences preferences,
    IOnAirDeskRundownTransport transport, TimeProvider time, ILogger<OnAirDeskPlaySync> logger) : BackgroundService
{
    private int retrying;
    private int rejected;
    private string? lastOrigin;
    public bool HasRejection => Volatile.Read(ref rejected) != 0;
    public bool IsRetrying => Volatile.Read(ref retrying) != 0;
    public event Action? StatusChanged;

    internal async Task SynchronizeAsync(CancellationToken token)
    {
        var settings = preferences.Current;
        if (!settings.OnAirDeskEnabled || settings.Endpoint is not { } endpoint)
            return;

        try
        {
            string origin = endpoint.GetLeftPart(UriPartial.Authority);
            if (lastOrigin != origin)
            {
                lastOrigin = origin;
                bool changed = Interlocked.Exchange(ref retrying, 0) != 0;
                changed |= Interlocked.Exchange(ref rejected, 0) != 0;
                if (changed)
                    StatusChanged?.Invoke();
            }
            var pending = await journal.NextOnAirDeskPlayAsync(origin, token).ConfigureAwait(false);
            if (pending is null || !ReferenceEquals(settings, preferences.Current))
                return;

            var play = new OnAirDeskPlay(Guid.Parse(pending.EventId), pending.RundownId, pending.ItemId,
                new DateTimeOffset(pending.StartedUtcTicks, TimeSpan.Zero));
            using var timeout = new CancellationTokenSource(OnAirDeskSync.Timeout, time);
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
            var result = await transport.SendPlayAsync(endpoint, preferences.ReadToken(settings), play,
                attempt.Token).ConfigureAwait(false);
            if (result == OnAirDeskPlayResult.Retry)
            {
                ReportRetry(nameof(OnAirDeskPlayResult.Retry));
                return;
            }

            bool accepted = result == OnAirDeskPlayResult.Accepted;
            await journal.CompleteOnAirDeskPlayAsync(pending.EventId, accepted ? null : (int)result, token).ConfigureAwait(false);
            bool updated = Interlocked.Exchange(ref retrying, 0) != 0;
            if (!accepted)
            {
                logger.LogWarning("OnAir-Desk : passage refusé ({Result})", result);
                updated |= Interlocked.Exchange(ref rejected, 1) == 0;
            }
            if (updated)
                StatusChanged?.Invoke();
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            ReportRetry(error.GetType().Name);
        }
    }

    private void ReportRetry(string reason)
    {
        if (Interlocked.Exchange(ref retrying, 1) == 0)
        {
            logger.LogWarning("OnAir-Desk : passage en attente ({Reason})", reason);
            StatusChanged?.Invoke();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // A separate loop keeps rundown events independent of state and mic updates.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3), time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
    }
}
