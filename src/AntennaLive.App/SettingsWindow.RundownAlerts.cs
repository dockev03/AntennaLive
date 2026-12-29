using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace AntennaLive.App;

/// <summary>Rubrique Affichage : seuils de fin de titre du conducteur (CON-10).</summary>
public partial class SettingsWindow
{
    internal const string RundownAlertsKey = "rundown.endAlerts.v1";

    /// <summary>Seuils en vigueur, lus par la fenêtre principale.</summary>
    internal RundownAlertThresholds RundownAlerts { get; private set; } = new(10, 3);

    private async Task LoadRundownAlertsAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(RundownAlertsKey, token);
        if (json is null)
            return;

        try
        {
            var stored = JsonSerializer.Deserialize<RundownAlertThresholds>(json);
            if (stored.IsValid)
            {
                RundownAlerts = stored;
                ShowRundownAlerts();
                return;
            }
        }
        catch (JsonException) { }
        RundownAlertStatus.Text = Strings.RundownAlertLoadError;
        Warn(RundownAlertEditor, DisplayItem);
    }

    private void ShowRundownAlerts()
    {
        RundownOrangeSeconds.Text = RundownAlerts.OrangeSeconds.ToString();
        RundownRedSeconds.Text = RundownAlerts.RedSeconds.ToString();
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
            await settings.SetAsync(RundownAlertsKey, JsonSerializer.Serialize(thresholds), closing);
            RundownAlerts = thresholds;
            ShowRundownAlerts();
            RundownAlertStatus.Foreground = Themed("AccentBrush");
            RundownAlertStatus.Text = Strings.Saved;
            ClearWarning(RundownAlertEditor);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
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
