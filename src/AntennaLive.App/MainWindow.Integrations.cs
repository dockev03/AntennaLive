using System.Windows;

namespace AntennaLive.App;

public partial class MainWindow
{
    private IntegrationPreferences? integrationPreferences;
    private IntegrationWindow? integrationWindow;

    internal void InitializeIntegrations(IntegrationPreferences preferences, OnAirDeskSync sync)
    {
        integrationPreferences = preferences;
        IntegrationSettingsButton.IsEnabled = true;
        preferences.Changed += QueueRefresh;
        sync.StatusChanged += QueueRefresh;
        Closed += (_, _) =>
        {
            preferences.Changed -= QueueRefresh;
            sync.StatusChanged -= QueueRefresh;
        };
        RefreshIntegrations();

        void QueueRefresh() => Dispatcher.InvokeAsync(RefreshIntegrations);
        void RefreshIntegrations() =>
            bannerModel.SetIntegrations(preferences.Current.AzuraCastEnabled, sync.Status);
    }

    private void IntegrationSettingsClick(object sender, RoutedEventArgs e)
    {
        if (integrationWindow is not null)
        {
            integrationWindow.Activate();
            return;
        }
        if (integrationPreferences is { } preferences)
        {
            integrationWindow = new IntegrationWindow(preferences) { Owner = this };
            integrationWindow.Closed += (_, _) => integrationWindow = null;
            integrationWindow.Show();
        }
    }
}
