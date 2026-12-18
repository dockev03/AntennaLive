using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

public partial class MainWindow
{
    private AsRunRepository? asRun;
    private IClock asRunClock = null!;
    private AsRunWindow? asRunWindow;

    private void InitializeAsRun(AsRunRepository? repository, AsRunService? service, IClock clock)
    {
        asRun = repository;
        asRunClock = clock;
        AsRunButton.IsEnabled = repository is not null;
        if (service is not null)
            estimatesTimer.Tick += (_, _) =>
            {
                var warning = service.Dropped > 0 ? AsRunText.Dropped : service.HasWriteError ? AsRunText.WriteError : "";
                AsRunWarning.Text = warning;
                AsRunWarning.Visibility = warning.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            };
    }

    private void AsRunClick(object sender, RoutedEventArgs e)
    {
        if (asRunWindow is not null)
        {
            asRunWindow.Activate();
            return;
        }

        if (asRun is not null)
        {
            asRunWindow = new AsRunWindow(asRun, asRunClock) { Owner = this };
            asRunWindow.Closed += (_, _) => asRunWindow = null;
            asRunWindow.Show();
        }
    }
}
