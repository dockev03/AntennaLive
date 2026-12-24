using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private PortalService? portalService;
    private PortalPreferences? portalPreferences;
    private PortalReporter? portalReporter;
    private PortalWindow? portalWindow;

    internal void InitializePortal(PortalService service, PortalPreferences preferences, PortalReporter? reporter = null,
        PortalInboxService? inbox = null, PortalMarkers? markers = null)
    {
        if (inbox is not null && markers is not null)
        {
            bannerModel.Notices.Attach(inbox, markers);
            inbox.Changed += QueueAlerts;
            Closed += (_, _) => inbox.Changed -= QueueAlerts;
            bannerModel.Notices.Refresh();

            void QueueAlerts() => Dispatcher.InvokeAsync(bannerModel.Notices.Refresh);
        }
        portalService = service;
        portalPreferences = preferences;
        portalReporter = reporter;
        service.Changed += Queue;
        Closed += (_, _) => service.Changed -= Queue;
        Refresh();
        PublishStudioState();
        _ = LoadStartedAdBreaksAsync(lifetime.Token);

        void Queue() => Dispatcher.InvokeAsync(Refresh);
        void Refresh() => bannerModel.SetPortal(service.Snapshot);
    }

    /// <summary>État envoyé au portail (POR-06). Répétition et essais hors antenne : ni titre, ni micro.</summary>
    private void PublishPortalState(RundownRow? current)
    {
        bool live = bannerModel.AzuraCastPanel.LiveExpected && !rehearsing;
        bannerModel.Notices.SetState(portalPreferences?.Current.IsPaired == true, live);
        portalReporter?.Publish(!live ? new() : new(true, micOnAir.State == MicState.Open,
            current is { IsTrack: true, StartedAt: { } started }
                ? new(current.Display.Title, current.Display.Artist ?? "", started) : null));
    }

    /// <summary>Ouvert depuis la fenêtre Intégrations, déjà réservée au mode Admin.</summary>
    private void OpenPortal(Window owner)
    {
        if (portalWindow is not null)
        {
            portalWindow.Activate();
            return;
        }
        portalWindow = new PortalWindow(portalService!, portalPreferences!, portalReporter) { Owner = owner };
        portalWindow.Closed += (_, _) => portalWindow = null;
        portalWindow.Show();
    }
}
