using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private H24ReturnPreferences? h24Preferences;
    private X32Preferences? h24Console;

    /// <summary>Retour H24 (AZC-12) : pied du 24", badge du bandeau et réglage depuis la fenêtre Intégrations.</summary>
    internal void InitializeH24Return(H24ReturnService service, H24ReturnPreferences preferences, X32Preferences x32)
    {
        h24Preferences = preferences;
        h24Console = x32;
        var panel = bannerModel.H24ReturnPanel;
        panel.PflChanged = service.SetPfl;
        service.Changed += QueueApply;
        Closed += (_, _) => service.Changed -= QueueApply;
        panel.Apply(service.Snapshot);

        void QueueApply() => Dispatcher.InvokeAsync(() => panel.Apply(service.Snapshot));
    }

    private void OpenH24Return(Window owner)
    {
        if (h24Preferences is { } preferences && h24Console is { } x32)
            new H24ReturnDialog(preferences, x32, players) { Owner = owner }.ShowDialog();
    }
}
