using AntennaLive.Core;
using System.ComponentModel;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.App;

public partial class MainWindow
{
    private IntegrationPreferences? integrationPreferences;
    private IntegrationWindow? integrationWindow;
    private OnAirDeskSync? studioSync;
    private OnAirDeskCatalogSync? catalogSync;
    private WebhookPreferences? webhookPreferences;
    private WebhookService? webhooks;
    private LiveMetadataSender? liveMetadata;
    private StudioAir? studioAir;

    internal void InitializeIntegrations(IntegrationPreferences preferences, OnAirDeskSync sync,
        WebhookPreferences webhookSettings, WebhookService webhookService, AzuraCastMonitor? azuraCast = null,
        LiveMetadataSender? metadata = null, StudioAir? air = null, OnAirDeskCatalogSync? catalog = null)
    {
        studioAir = air;
        integrationPreferences = preferences;
        studioSync = sync;
        catalogSync = catalog;
        webhookPreferences = webhookSettings;
        webhooks = webhookService;
        liveMetadata = metadata;
        settingsWindow.IntegrationsButton.IsEnabled = true;
        var airPanel = bannerModel.AzuraCastPanel;
        preferences.Changed += QueueRefresh;
        sync.StatusChanged += QueueRefresh;
        if (azuraCast is not null)
            azuraCast.Changed += QueueRefresh;

        airPanel.ExpectedChanged = expected =>
        {
            if (expected)
                output.StopOutputTest();
            SetPortalAir(expected); // D'abord : rendre l'antenne retire aussitôt le droit de lancer les écrans (POR-16).
            players.Starts.OnAir = expected; // Avant tout départ demandé ensuite : lui seul décide des passages du portail.
            air?.SetLive(expected);
            azuraCast?.SetLiveExpected(expected);
            PublishStudioState();
            webhooks?.LiveChanged(expected);
        };
        AskRelease = () => MessageBox.Show(this, AzuraCastText.ConfirmRelease,
            AzuraCastText.ConfirmReleaseTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) ==
            MessageBoxResult.Yes;
        airPanel.ConfirmRelease = ConfirmRelease;
        if (metadata is not null)
            metadata.Changed += QueueRefresh;
        micOnAir.PropertyChanged += MicChanged;
        Closed += (_, _) =>
        {
            preferences.Changed -= QueueRefresh;
            sync.StatusChanged -= QueueRefresh;
            if (azuraCast is not null)
                azuraCast.Changed -= QueueRefresh;
            if (metadata is not null)
                metadata.Changed -= QueueRefresh;
            micOnAir.PropertyChanged -= MicChanged;
        };
        RefreshIntegrations();
        PublishStudioState();
        webhooks?.MicChanged(micOnAir.State); // Repère de départ : aucun événement tant que l'état ne change pas.

        // Un changement d'état du micro vient du thread réseau : la publication relit le conducteur sur le thread UI.
        void MicChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName))
                return;
            var mic = micOnAir.State;
            if (mic == MicState.Open)
                output.StopOutputTest();
            webhooks?.MicChanged(mic); // Sans blocage : l'envoi part sur un autre thread.
            Dispatcher.InvokeAsync(PublishStudioState);
        }

        void QueueRefresh() => Dispatcher.InvokeAsync(RefreshIntegrations);
        void RefreshIntegrations()
        {
            airPanel.OnAirDeskEnabled = preferences.Current.OnAirDeskEnabled;
            var snapshot = azuraCast?.Snapshot ?? AzuraCastSnapshot.Off with { LiveExpected = airPanel.LiveExpected };
            bannerModel.SetIntegrations(snapshot, sync.Status, time.LocalTimeZone, metadata?.Status ?? LiveMetadataStatus.Off);
        }
    }

    private void PublishStudioState()
    {
        RundownRow? current = null;
        StudioPlayback? playback = null;
        double speed = 1;
        if (output.Mode != OutputMode.Offline && rundownSource is { } source && rundownNext > 0)
        {
            var snapshot = SnapshotFor(source);
            if (snapshot.State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused)
            {
                current = rundownRows[rundownNext - 1];
                // Position en temps réel à la vitesse du lecteur (AUD-16) : OnAir-Desk la fait avancer à l'horloge.
                speed = snapshot.Speed;
                playback = new(snapshot.Position / speed, time.GetTimestamp(), snapshot.State == PlayerState.Paused);
            }
        }
        // Titre en cours sur A/B : la synchronisation de la médiathèque AzuraCast attend (ADR-39).
        studioAir?.SetDecksPlaying(current is not null);
        PublishRegieTitle(current);
        PublishPortalState(current);
        if (studioSync is null)
            return;
        var (next, cutAt) = ForecastNext();
        studioSync.Publish(StudioStateBuilder.Build(current, next, players.DefaultFades.Crossfade,
            micOnAir.State, RundownHeld, cutAt, playback, bannerModel.AzuraCastPanel.LiveExpected, speed));
        // Titre du direct (AZC-04) : le service n'envoie qu'entre la prise et le rendu d'antenne, et seulement au changement.
        liveMetadata?.Publish(current is { IsTrack: true } ? new LiveMetadata(current.Display.Title, current.Display.Artist) : null);
    }

    private void IntegrationSettingsClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(settingsWindow, Permission.ChangeConfiguration))
            return;
        if (integrationWindow is not null)
        {
            integrationWindow.Activate();
            return;
        }
        if (integrationPreferences is { } preferences && webhookPreferences is { } webhookSettings && webhooks is { } service)
        {
            Action<Window>? openH24Return = h24Preferences is null ? null : OpenH24Return;
            integrationWindow = new IntegrationWindow(preferences, webhookSettings, service, catalogSync, openH24Return,
                portalService is null ? null : OpenPortal)
            { Owner = this };
            integrationWindow.Closed += (_, _) => integrationWindow = null;
            integrationWindow.Show();
        }
    }
}
