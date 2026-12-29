using System.Text.Json;
using System.Windows;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>Enchaînement calé sur le temps (AUD-18) : réglage en mode Admin.</summary>
public partial class SettingsWindow
{
    internal const string BeatMixSettingKey = "audio.beatmix.v1";

    private async Task LoadBeatMixAsync(CancellationToken token)
    {
        var saved = BeatMixSettings.Default;
        try
        {
            if (await settings.GetAsync(BeatMixSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<BeatMixSettings>(json) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Enchaînement calé : réglage illisible ({ErrorType})", ex.GetType().Name);
            BeatMixStatus.Text = BeatMixText.InvalidStored;
            Warn(BeatMixFields, SoundItem);
        }
        ShowBeatMix(saved);
        players.BeatMix = saved;
    }

    private void ShowBeatMix(BeatMixSettings value)
    {
        BeatMixEnabled.IsChecked = value.Enabled;
        BeatMixTolerance.Text = BeatMixEntry.Percent(value.Tolerance);
        BeatMixReturn.Text = BeatMixEntry.Percent(value.ReturnRate);
        BeatMixBassSwap.IsChecked = value.BassSwap;
        BeatMixCutoff.Text = BeatMixEntry.Number(value.BassCutoff);
        BeatMixSwapBeats.Text = BeatMixEntry.Number(value.BassSwapBeats);
    }

    private async void SaveBeatMixClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (BeatMixEntry.Parse(BeatMixEnabled.IsChecked == true, BeatMixTolerance.Text, BeatMixReturn.Text,
                BeatMixBassSwap.IsChecked == true, BeatMixCutoff.Text, BeatMixSwapBeats.Text) is not { } selected)
        {
            BeatMixStatus.Text = BeatMixText.Invalid;
            return;
        }

        BeatMixFields.IsEnabled = false;
        try
        {
            await settings.SetAsync(BeatMixSettingKey, JsonSerializer.Serialize(selected), closing);
            players.BeatMix = selected;
            ShowBeatMix(selected);
            ClearWarning(BeatMixFields);
            BeatMixStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { BeatMixStatus.Text = Strings.SaveError; }
        finally { BeatMixFields.IsEnabled = true; }
    }
}
