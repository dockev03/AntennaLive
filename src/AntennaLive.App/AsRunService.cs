using AntennaLive.Audio;
using AntennaLive.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

public sealed class AsRunService(StudioPlayers players, AsRunRepository repository, ILogger<AsRunService> logger)
    : BackgroundService
{
    private readonly List<AsRunEntry> pending = new(128);
    private int failed;

    public bool HasWriteError => Volatile.Read(ref failed) != 0;
    public long Dropped => players.Starts.Dropped;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            await DrainAsync(stoppingToken).ConfigureAwait(false);
    }

    // The host stops audio before stopping this service, so there is no producer during the final drain.
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await DrainAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task DrainAsync(CancellationToken token)
    {
        do
        {
            while (pending.Count < 128 && players.Starts.TryRead(out var start))
            {
                if (start.Rehearsal)
                    continue; // Répétition (CON-26) : rien n'entre dans le journal de diffusion.
                var display = start.Display;
                pending.Add(new(Guid.NewGuid().ToString("D"), start.At.UtcTicks,
                    display.IsBackup ? "Backup" : start.Player.ToString(), display.MediaId, start.RundownId,
                    display.RundownItemId?.ToString("D"), display.Title, display.Artist)
                {
                    OnAirDesk = start.RundownId is not null ? display.OnAirDesk : null
                });
            }

            if (pending.Count == 0)
                return;

            try
            {
                await repository.AppendAsync(pending, token).ConfigureAwait(false);
                pending.Clear();
                Volatile.Write(ref failed, 0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (Interlocked.Exchange(ref failed, 1) == 0)
                    logger.LogWarning("Écriture du journal de diffusion en attente : {ErrorType}", ex.GetType().Name);
                return;
            }
        } while (!token.IsCancellationRequested);
    }
}
