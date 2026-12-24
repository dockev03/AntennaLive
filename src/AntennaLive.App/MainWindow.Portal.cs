using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private PortalService? portalService;
    private PortalPreferences? portalPreferences;
    private PortalWindow? portalWindow;

    internal void InitializePortal(PortalService service, PortalPreferences preferences)
    {
        portalService = service;
        portalPreferences = preferences;
        service.Changed += Queue;
        Closed += (_, _) => service.Changed -= Queue;
        Refresh();
        _ = LoadStartedAdBreaksAsync(lifetime.Token);

        void Queue() => Dispatcher.InvokeAsync(Refresh);
        void Refresh() => bannerModel.SetPortal(service.Snapshot);
    }

    /// <summary>Ouvert depuis la fenêtre Intégrations, déjà réservée au mode Admin.</summary>
    private void OpenPortal(Window owner)
    {
        if (portalWindow is not null)
        {
            portalWindow.Activate();
            return;
        }
        portalWindow = new PortalWindow(portalService!, portalPreferences!) { Owner = owner };
        portalWindow.Closed += (_, _) => portalWindow = null;
        portalWindow.Show();
    }
}
