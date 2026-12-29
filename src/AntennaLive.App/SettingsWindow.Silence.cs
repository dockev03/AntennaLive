using System.Text.Json;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>Rubrique Sécurité antenne : détection de blanc (AUD-09). La surveillance elle-même reste dans la fenêtre principale.</summary>
public partial class SettingsWindow
{
    private const string SilenceSettingKey = "audio.silence.v1";
    private SilenceSettings silence = new();

    /// <summary>Réglage chargé ou enregistré, à appliquer à la surveillance.</summary>
    internal event Action<SilenceSettings>? SilenceApplied;

    private async Task LoadSilenceAsync(CancellationToken token)
    {
        var saved = new SilenceSettings();
        try
        {
            if (await settings.GetAsync(SilenceSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<SilenceSettings>(json) is { IsValid: true } valid
                    ? valid : throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Surveillance du programme : réglage illisible ({ErrorType})", ex.GetType().Name);
            SilenceStatus.Text = SilenceText.InvalidStored;
            Warn(SilenceFields, SafetyItem);
        }
        SilencePair.ItemsSource = Enumerable.Range(0, RoutingMatrix.ChannelCount / 2)
            .Select(i => string.Format(Strings.Pair, 2 * i + 1, 2 * i + 2)).ToArray();
        silence = saved;
        ShowSilence();
        SilenceApplied?.Invoke(saved);
    }

    private void ShowSilence()
    {
        SilenceEnabled.IsChecked = silence.Enabled;
        SilenceThreshold.Text = silence.ThresholdDb.ToString();
        SilenceSeconds.Text = silence.Seconds.ToString();
        SilencePair.SelectedIndex = silence.UsbPair / 2;
    }

    private async void SaveSilenceClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (!int.TryParse(SilenceThreshold.Text, out int threshold) || !int.TryParse(SilenceSeconds.Text, out int seconds) ||
            new SilenceSettings(SilenceEnabled.IsChecked == true, threshold, seconds, 2 * SilencePair.SelectedIndex + 1)
                is not { IsValid: true } selected)
        {
            SilenceStatus.Text = SilenceText.Invalid;
            return;
        }

        SilenceFields.IsEnabled = false;
        try
        {
            await settings.SetAsync(SilenceSettingKey, JsonSerializer.Serialize(selected), closing);
            silence = selected;
            SilenceApplied?.Invoke(selected);
            ClearWarning(SilenceFields);
            SilenceStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { SilenceStatus.Text = Strings.SaveError; }
        finally { SilenceFields.IsEnabled = true; }
    }
}
