using System.ComponentModel;
using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private IntegrationPreferences? integrationPreferences;
    private IntegrationWindow? integrationWindow;
    private OnAirDeskSync? studioSync;
    private WebhookPreferences? webhookPreferences;
    private WebhookService? webhooks;

    internal void InitializeIntegrations(IntegrationPreferences preferences, OnAirDeskSync sync,
        WebhookPreferences webhookSettings, WebhookService webhookService, AzuraCastMonitor? azuraCast = null)
    {
        integrationPreferences = preferences;
        studioSync = sync;
        webhookPreferences = webhookSettings;
        webhooks = webhookService;
        IntegrationSettingsButton.IsEnabled = true;
        preferences.Changed += QueueRefresh;
        sync.StatusChanged += QueueRefresh;
        if (azuraCast is not null)
        {
            azuraCast.Changed += QueueRefresh;
            bannerModel.AzuraCastPanel.ExpectedChanged = azuraCast.SetLiveExpected;
        }
        micOnAir.PropertyChanged += MicChanged;
        Closed += (_, _) =>
        {
            preferences.Changed -= QueueRefresh;
            sync.StatusChanged -= QueueRefresh;
            if (azuraCast is not null)
                azuraCast.Changed -= QueueRefresh;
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
            webhooks?.MicChanged(micOnAir.State); // Sans blocage : l'envoi part sur un autre thread.
            Dispatcher.InvokeAsync(PublishStudioState);
        }

        void QueueRefresh() => Dispatcher.InvokeAsync(RefreshIntegrations);
        void RefreshIntegrations() =>
            bannerModel.SetIntegrations(azuraCast?.Snapshot ?? AzuraCastSnapshot.Off, sync.Status, time.LocalTimeZone);
    }

    private void PublishStudioState()
    {
        if (studioSync is null)
            return;
        RundownRow? current = null;
        if (rundownSource is { } source && rundownNext > 0 &&
            SnapshotFor(source).State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused)
            current = rundownRows[rundownNext - 1];
        var (next, cutAt) = ForecastNext();
        studioSync.Publish(StudioStateBuilder.Build(current, next, players.DefaultFades.Crossfade, micOnAir.State, RundownHeld, cutAt));
    }

    private void IntegrationSettingsClick(object sender, RoutedEventArgs e)
    {
        if (integrationWindow is not null)
        {
            integrationWindow.Activate();
            return;
        }
        if (integrationPreferences is { } preferences && webhookPreferences is { } webhookSettings && webhooks is { } service)
        {
            integrationWindow = new IntegrationWindow(preferences, webhookSettings, service) { Owner = this };
            integrationWindow.Closed += (_, _) => integrationWindow = null;
            integrationWindow.Show();
        }
    }
}
