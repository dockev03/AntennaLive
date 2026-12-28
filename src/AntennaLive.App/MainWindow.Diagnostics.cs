using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private DiagnosticsWindow? diagnostics;
    private SupportArchive? supportArchive;

    internal SupportArchive? SupportArchive
    {
        set
        {
            supportArchive = value;
            settingsWindow.DiagnosticsButton.IsEnabled = value is not null;
        }
    }

    private void DiagnosticsClick(object sender, RoutedEventArgs e)
    {
        if (diagnostics is not null)
        {
            diagnostics.Activate();
            return;
        }

        if (supportArchive is null || SourcePicker.ItemsSource is not IEnumerable<string> sources)
            return;

        diagnostics = new DiagnosticsWindow(players, output, supportArchive, sources,
            () => studioAir?.IsOnAir != true && micOnAir.State != MicState.Open && panic.Phase == PanicPhase.Idle)
        {
            Owner = this
        };
        diagnostics.Closed += (_, _) => diagnostics = null;
        diagnostics.Show();
    }
}
