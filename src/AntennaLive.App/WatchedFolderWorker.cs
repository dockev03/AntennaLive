using AntennaLive.Library;
using Microsoft.Extensions.Hosting;

namespace AntennaLive.App;

internal sealed class WatchedFolderWorker(WatchedFolderService folders) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => folders.RunAsync(stoppingToken);
}
