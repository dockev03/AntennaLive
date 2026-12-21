using System.Text.Json;
using System.Windows;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>Enchaînement calé sur le temps (AUD-18) : réglage en mode Admin.</summary>
public partial class MainWindow
{
    internal const string BeatMixSettingKey = "audio.beatmix.v1";

    private async Task LoadBeatMixAsync(CancellationToken token)
    {
        var saved = BeatMixSettings.Default;
        try
        {
            if (await rundownSettings.GetAsync(BeatMixSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<BeatMixSettings>(json) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Enchaînement calé : réglage illisible ({ErrorType})", ex.GetType().Name);
            BeatMixStatus.Text = BeatMixText.InvalidStored;
            BeatMixEditor.IsExpanded = true;
        }
        ShowBeatMix(saved);
        players.BeatMix = saved;
    }

    private void ShowBeatMix(BeatMixSettings settings)
    {
        BeatMixEnabled.IsChecked = settings.Enabled;
        BeatMixTolerance.Text = BeatMixEntry.Percent(settings.Tolerance);
        BeatMixReturn.Text = BeatMixEntry.Percent(settings.ReturnRate);
        BeatMixBassSwap.IsChecked = settings.BassSwap;
        BeatMixCutoff.Text = BeatMixEntry.Number(settings.BassCutoff);
        BeatMixSwapBeats.Text = BeatMixEntry.Number(settings.BassSwapBeats);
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
            await rundownSettings.SetAsync(BeatMixSettingKey, JsonSerializer.Serialize(selected), lifetime.Token);
            players.BeatMix = selected;
            ShowBeatMix(selected);
            BeatMixStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { BeatMixStatus.Text = Strings.SaveError; }
        finally { BeatMixFields.IsEnabled = true; }
    }
}
