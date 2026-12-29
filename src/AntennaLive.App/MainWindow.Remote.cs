using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Remote;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Télécommande web (ANI-10, ADR-76) : publie l'instantané lu par les tablettes et exécute leurs appuis sur ce thread. Sans
/// serveur à l'écoute, rien ne tourne ici.
/// </summary>
public partial class MainWindow
{
    private const int RemoteUpcoming = 15;
    private RemoteControlService? remote;
    private RemoteStudioBridge? remoteBridge;
    private RemotePreferences? remotePreferences;
    private RemoteAccess? remoteAccess;
    private RemoteCartWall? remoteWall;
    private RemoteWindow? remoteWindow;
    private bool refreshingRemotePages;
    private long? remotePagesReadAt;

    internal void InitializeRemote(RemoteControlService service, RemoteStudioBridge bridge, RemotePreferences preferences,
        RemoteAccess access)
    {
        remote = service;
        remoteBridge = bridge;
        remotePreferences = preferences;
        remoteAccess = access;
        settingsWindow.RemoteButton.IsEnabled = true;
        var remoteTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        remoteTimer.Tick += (_, _) => PublishRemote();
        service.StatusChanged += QueueStatus;
        bridge.Attach((action, token) => Dispatcher.InvokeAsync(action, DispatcherPriority.Normal, token).Task.Unwrap(),
            ExecuteRemoteAsync);
        Closed += (_, _) =>
        {
            remoteTimer.Stop();
            service.StatusChanged -= QueueStatus;
            bridge.Detach();
        };
        ShowStatus();

        void QueueStatus() => Dispatcher.InvokeAsync(ShowStatus);
        void ShowStatus()
        {
            bannerModel.SetRemote(service.Status);
            remoteTimer.IsEnabled = service.Status == RemoteStatus.Listening;
        }
    }

    private void PublishRemote()
    {
        try
        {
            _ = RefreshRemotePagesAsync();
            remoteBridge?.Publish(BuildRemoteSnapshot());
        }
        catch (Exception error)
        {
            Log.Warning("Télécommande : état non publié, {ErrorType}", error.GetType().Name);
        }
    }

    private async Task RefreshRemotePagesAsync()
    {
        if (refreshingRemotePages || remoteAccess is null ||
            remotePagesReadAt is { } last && time.GetElapsedTime(last) < RemoteControlService.ReloadDelay)
            return;
        refreshingRemotePages = true;
        try
        {
            if (remoteWall is null)
            {
                var wall = EnsureCartWall();
                await wall.LoadFadeAsync(lifetime.Token);
                remoteWall = new RemoteCartWall(cartWallPages, players, wall, () => cartWallModel);
            }
            await remoteWall.RefreshAsync([.. remoteAccess.Devices.Select(d => d.PageId).Distinct()], lifetime.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Warning("Télécommande : pages non relues, {ErrorType}", error.GetType().Name);
        }
        finally
        {
            remotePagesReadAt = time.GetTimestamp();
            refreshingRemotePages = false;
        }
    }

    private Task<RemoteResult> ExecuteRemoteAsync(RemoteCommand command, CancellationToken token)
    {
        if (panic.Phase != PanicPhase.Idle)
            return Task.FromResult(RemoteResult.Panic);
        return remoteWall is { } wall ? wall.ExecuteAsync(command, token) : Task.FromResult(RemoteResult.Refused);
    }

    internal RemoteSnapshot BuildRemoteSnapshot()
    {
        RemoteTrack? current = null;
        if (output.Mode != OutputMode.Offline && rundownSource is { } source && rundownNext > 0)
        {
            var snapshot = SnapshotFor(source);
            if (snapshot.State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused)
            {
                var row = rundownRows[rundownNext - 1];
                double speed = snapshot.Speed > 0 ? snapshot.Speed : 1;
                var left = (row.Duration - snapshot.Position) / speed;
                current = Track(row) with
                {
                    RemainingMs = Math.Max(0, (long)left.TotalMilliseconds),
                    Paused = snapshot.State == PlayerState.Paused
                };
            }
        }
        // Les notes et commentaires de préparation ne sortent pas du studio.
        var upcoming = rundownRows.Skip(rundownNext)
            .Where(row => row.Kind is not (RundownItemKind.Note or RundownItemKind.Comment))
            .Take(RemoteUpcoming)
            .Select(row => new RemoteRow(row.Badge, row.Display.Title, row.Display.Artist, row.DurationText, row.Estimate));
        return new RemoteSnapshot(bannerModel.Station.Name,
            rundownClock.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            bannerModel.AzuraCastPanel.LiveExpected,
            micOnAir.State switch { MicState.Open => true, MicState.Closed => false, _ => null }, rehearsing,
            current, ForecastNext().Row is { IsTrack: true } next ? Track(next) : null, [.. upcoming],
            remoteWall?.Snapshot() ?? RemoteSnapshot.Empty.Pages);

        static RemoteTrack Track(RundownRow row) =>
            new(row.Display.Title, row.Display.Artist, (long)row.Duration.TotalMilliseconds);
    }

    private void RemoteClick(object sender, RoutedEventArgs e)
    {
        if (remoteWindow is not null)
        {
            remoteWindow.Activate();
            return;
        }
        if (remote is null || remotePreferences is null || remoteAccess is null)
            return;
        remoteWindow = new RemoteWindow(remote, remotePreferences, remoteAccess, cartWallPages) { Owner = this };
        remoteWindow.Closed += (_, _) => remoteWindow = null;
        remoteWindow.Show();
    }
}
