using System.Windows;
using System.Windows.Threading;
using AntennaLive.Remote;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Supervision (INS-14, ADR-83) : publie chaque seconde l'état lu par le point de santé. Sans serveur à l'écoute, rien ne
/// tourne ici.
/// </summary>
public partial class MainWindow
{
    private HealthService? health;
    private HealthPreferences? healthPreferences;
    private HealthWindow? healthWindow;

    internal void InitializeHealth(HealthService service, HealthPreferences preferences, HealthBoard board,
        X32StatusViewModel x32, AzuraCastMonitor azuraCast)
    {
        health = service;
        healthPreferences = preferences;
        settingsWindow.HealthButton.IsEnabled = true;
        var healthTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        healthTimer.Tick += (_, _) => Publish();
        service.StatusChanged += QueueStatus;
        Closed += (_, _) =>
        {
            healthTimer.Stop();
            service.StatusChanged -= QueueStatus;
        };
        ShowStatus();

        void Publish()
        {
            try
            {
                board.Publish(HealthProbe.Read(output.Mode, output.IsFallback, x32.Status, azuraCast.Snapshot.Status));
            }
            catch (Exception error)
            {
                Log.Warning("Supervision : état non publié, {ErrorType}", error.GetType().Name);
            }
        }

        void QueueStatus() => Dispatcher.InvokeAsync(ShowStatus);
        void ShowStatus()
        {
            bannerModel.SetHealth(service.Status);
            bool listening = service.Status == RemoteStatus.Listening;
            if (listening && !healthTimer.IsEnabled)
                Publish(); // Pas de réponse « périmé » pendant la première seconde.
            healthTimer.IsEnabled = listening;
        }
    }

    private void HealthClick(object sender, RoutedEventArgs e)
    {
        if (healthWindow is not null)
        {
            healthWindow.Activate();
            return;
        }
        if (health is null || healthPreferences is null)
            return;
        healthWindow = new HealthWindow(health, healthPreferences) { Owner = this };
        healthWindow.Closed += (_, _) => healthWindow = null;
        healthWindow.Show();
    }
}
