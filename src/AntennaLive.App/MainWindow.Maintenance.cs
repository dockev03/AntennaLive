using AntennaLive.Core;
using System.Windows;
using AntennaLive.Supervisor;
using Microsoft.Win32;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private StudioBackup? studioBackup;

    internal void InitializeMaintenance(StudioBackup backup)
    {
        studioBackup = backup;
        BackupControls.IsEnabled = true;
        try
        {
            StartWithWindows.IsChecked = StudioStartup.IsEnabled();
            StartWithWindows.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ShowMaintenanceFailure("StartupFailed", ex);
        }
    }

    private void StartWithWindowsClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
        {
            StartWithWindows.IsChecked = !StartWithWindows.IsChecked;
            return;
        }
        bool enabled = StartWithWindows.IsChecked == true;
        try
        {
            StudioStartup.SetEnabled(enabled);
            MaintenanceStatus.Text = "";
        }
        catch (Exception ex)
        {
            StartWithWindows.IsChecked = !enabled;
            ShowMaintenanceFailure("StartupFailed", ex);
        }
    }

    private async void BackUpClick(object sender, RoutedEventArgs e)
    {
        if (studioBackup is not { } backup)
            return;
        var dialog = new SaveFileDialog
        {
            Filter = MaintenanceText.Get("ZipFilter"),
            DefaultExt = ".zip",
            FileName = "AntennaLive.zip"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        BackupControls.IsEnabled = false;
        MaintenanceStatus.Text = MaintenanceText.Get("BackupBusy");
        try
        {
            await backup.SaveAsync(dialog.FileName, lifetime.Token);
            MaintenanceStatus.Text = MaintenanceText.Get("BackupDone");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowMaintenanceFailure("BackupFailed", ex); }
        finally { BackupControls.IsEnabled = true; }
    }

    private bool CanRestore() => studioAir?.IsOnAir != true && micOnAir.State != MicState.Open && panic.Phase == PanicPhase.Idle;

    private async void RestoreClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (studioBackup is not { } backup)
            return;
        if (!CanRestore())
        {
            MaintenanceStatus.Text = MaintenanceText.Get("RestoreBlocked");
            return;
        }

        var dialog = new OpenFileDialog { Filter = MaintenanceText.Get("ZipFilter") };
        if (dialog.ShowDialog(this) != true)
            return;

        BackupControls.IsEnabled = false;
        MaintenanceStatus.Text = MaintenanceText.Get("RestoreBusy");
        var token = lifetime.Token;
        string? staged = null;
        try
        {
            staged = await backup.PrepareRestoreAsync(dialog.FileName, token);
            token.ThrowIfCancellationRequested();
            MaintenanceStatus.Text = "";
            if (MessageBox.Show(this, MaintenanceText.Get("RestoreConfirm"), Strings.Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            if (!CanRestore())
            {
                MaintenanceStatus.Text = MaintenanceText.Get("RestoreBlocked");
                return;
            }

            backup.ScheduleRestore(staged);
            staged = null;
            if (layout is not null)
                layout.ShuttingDown = true;
            Application.Current.Shutdown(StudioProcessContract.Restart);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowMaintenanceFailure("RestoreFailed", ex); }
        finally
        {
            BackupControls.IsEnabled = true;
            if (staged is not null)
            {
                try { await StudioBackup.DiscardAsync(staged); }
                catch (Exception ex) { ShowMaintenanceFailure("RestoreFailed", ex); }
            }
        }
    }

    private void ShowMaintenanceFailure(string key, Exception error)
    {
        MaintenanceStatus.Text = MaintenanceText.Get(key);
        Log.Warning("Maintenance du studio : {Operation} ({ErrorType})", key, error.GetType().Name);
    }
}
