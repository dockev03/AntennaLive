using System.Globalization;
using System.IO;
using AntennaLive.Core;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace AntennaLive.App;

internal sealed class StudioBackupSchedule(string directory, StudioBackup backup, IClock clock, TimeProvider time)
    : BackgroundService
{
    private const int RetainedArchives = 7;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), time);
        do
        {
            try { await RunDueAsync(stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                Log.Warning("Échec de la sauvegarde automatique : {ErrorType}", ex.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    internal async Task RunDueAsync(CancellationToken token)
    {
        var folder = Directory.CreateDirectory(Path.Combine(directory, "backups"));
        var today = clock.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var destination = Path.Combine(folder.FullName, $"studio-{today}.zip");
        if (!File.Exists(destination))
            await backup.SaveAsync(destination, token).ConfigureAwait(false);

        foreach (var expired in folder.GetFiles("studio-????-??-??.zip")
                     .Where(file => DateOnly.TryParseExact(file.Name[7..^4], "yyyy-MM-dd",
                         CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                     .OrderByDescending(file => file.Name, StringComparer.Ordinal).Skip(RetainedArchives))
            expired.Delete();
    }
}
