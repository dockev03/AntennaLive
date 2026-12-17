using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using AntennaLive.Data;

namespace AntennaLive.App;

public partial class MainWindow
{
    internal const string RundownAlertsKey = "rundown.endAlerts.v1";
    private readonly SettingRepository rundownSettings;
    private RundownAlertThresholds rundownAlerts = new(10, 3);

    private async Task LoadRundownAlertsAsync(CancellationToken token)
    {
        var json = await rundownSettings.GetAsync(RundownAlertsKey, token);
        if (json is null)
            return;

        try
        {
            var stored = JsonSerializer.Deserialize<RundownAlertThresholds>(json);
            if (stored.IsValid)
            {
                rundownAlerts = stored;
                ShowRundownAlerts();
                return;
            }
        }
        catch (JsonException) { }
        RundownAlertStatus.Text = Strings.RundownAlertLoadError;
    }

    private void ShowRundownAlerts()
    {
        RundownOrangeSeconds.Text = rundownAlerts.OrangeSeconds.ToString();
        RundownRedSeconds.Text = rundownAlerts.RedSeconds.ToString();
    }

    private async void SaveRundownAlertsClick(object sender, RoutedEventArgs e)
    {
        RundownAlertStatus.Foreground = Themed("ErrorTextBrush");
        if (!int.TryParse(RundownOrangeSeconds.Text, out int orange) ||
            !int.TryParse(RundownRedSeconds.Text, out int red) ||
            !TryCreateThresholds(orange, red, out var thresholds))
        {
            RundownAlertStatus.Text = Strings.RundownAlertInvalid;
            return;
        }

        RundownAlertEditor.IsEnabled = false;
        RundownAlertStatus.Text = "";
        try
        {
            await rundownSettings.SetAsync(RundownAlertsKey, JsonSerializer.Serialize(thresholds), lifetime.Token);
            rundownAlerts = thresholds;
            ShowRundownAlerts();
            RundownAlertStatus.Foreground = Themed("AccentBrush");
            RundownAlertStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { RundownAlertStatus.Text = Strings.SaveError; }
        finally
        {
            RundownAlertEditor.IsEnabled = true;
        }
    }

    private static bool TryCreateThresholds(int orange, int red, out RundownAlertThresholds thresholds)
    {
        thresholds = new RundownAlertThresholds(orange, red);
        return thresholds.IsValid;
    }
}
