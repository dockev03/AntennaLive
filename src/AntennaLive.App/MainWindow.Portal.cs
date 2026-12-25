using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private PortalService? portalService;
    private PortalPreferences? portalPreferences;
    private PortalReporter? portalReporter;
    private PortalWindow? portalWindow;
    /// <summary>Antenne à rendre à la fin de l'écran en cours (POR-18).</summary>
    private bool releaseAfterAdBreak;
    private static readonly TimeSpan ResumeNotice = TimeSpan.FromMinutes(5);
    private DateTimeOffset resumeNoticeUntil;

    /// <summary>Remplacées par les tests : aucune boîte de dialogue ne s'ouvre alors.</summary>
    internal Func<bool> AskRelease { get; set; } = () => true;
    internal Func<ReleaseChoice> AskReleaseDuringAdBreak { get; set; } = null!;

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
        AskReleaseDuringAdBreak = () => new ReleaseDialog { Owner = this } is var dialog && dialog.ShowDialog() == true
            ? dialog.Choice : ReleaseChoice.Cancel;
        bannerModel.AzuraCastPanel.IsPortalPaired = preferences.Current.IsPaired;
        if (service.Air.IsTaken)
        {
            resumeNoticeUntil = time.GetUtcNow() + ResumeNotice;
            // Arrêt brutal récent : l'antenne était prise, les écrans du studio lui appartiennent toujours.
            if (preferences.Current.IsPaired)
                bannerModel.AzuraCastPanel.LiveExpected = true;
            else
                service.Air.Set(false);
        }
        service.Changed += Queue;
        Closed += (_, _) => service.Changed -= Queue;
        Refresh();
        PublishStudioState();
        _ = LoadStartedAdBreaksAsync(lifetime.Token);

        void Queue() => Dispatcher.InvokeAsync(Refresh);
        void Refresh()
        {
            bannerModel.SetPortal(service.Snapshot);
            bannerModel.AzuraCastPanel.IsPortalPaired = preferences.Current.IsPaired;
        }
    }

    private void SetPortalAir(bool taken)
    {
        releaseAfterAdBreak = false;
        portalService?.Air.Set(taken);
        ShowPortalAir();
    }

    /// <summary>
    /// Rendre l'antenne pendant un écran (POR-18) : le finir, l'arrêter, ou garder l'antenne. Faux si elle n'est pas rendue tout
    /// de suite.
    /// </summary>
    private bool ConfirmRelease()
    {
        ObserveRundownStarts();
        if (!AdBreakOnAir)
        {
            if (!AskRelease())
                return false;
        }
        else
        {
            var choice = AskReleaseDuringAdBreak();
            ObserveRundownStarts(); // L'écran a pu finir pendant la question.
            releaseAfterAdBreak = choice == ReleaseChoice.Finish && AdBreakOnAir;
            ShowPortalAir();
            if (choice == ReleaseChoice.Cancel || releaseAfterAdBreak)
                return false;
            if (AdBreakOnAir && rundownSource is { } source)
                StopSource((int)source.Deck);
            return true;
        }

        // Un écran prêt à partir ne doit plus le pouvoir ; parti pendant la question, il va à son terme.
        if (NextRundownRow is { IsAdBreak: true })
        {
            PublishRundown(null);
            PublishFixed(null, default);
            faderStart.ClearPlans();
        }
        ObserveRundownStarts();
        releaseAfterAdBreak = AdBreakOnAir;
        ShowPortalAir();
        return !releaseAfterAdBreak;
    }

    /// <summary>L'écran est fini : l'antenne se rend comme demandé.</summary>
    private void ReleaseAfterAdBreak()
    {
        if (releaseAfterAdBreak && !AdBreakOnAir)
            bannerModel.AzuraCastPanel.LiveExpected = false;
    }

    /// <summary>Ce que l'animateur doit savoir de l'antenne vue du portail (POR-16). Rien si tout va bien.</summary>
    private void ShowPortalAir()
    {
        if (portalService is not { } portal)
            return;
        bool taken = portal.Air.IsTaken && portalPreferences?.Current.IsPaired == true;
        bannerModel.Notices.Air = !taken ? ""
            : releaseAfterAdBreak ? PortalText.AirReleasing
            : !portal.Air.CanLaunch ? PortalText.AirWaiting
            : portal.Air.Resumed && time.GetUtcNow() < resumeNoticeUntil ? PortalText.AirResumed : "";
    }

    /// <summary>Fermeture volontaire : l'antenne est rendue. Le dernier état part après l'audio et le journal.</summary>
    private void ClosePortalAir() => portalService?.Air.Set(false);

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
