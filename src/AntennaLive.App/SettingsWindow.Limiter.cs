using System.Globalization;
using System.Text.Json;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>Rubrique Son : limiteur de sortie (AUD-13) et latence affichée (AUD-15).</summary>
public partial class SettingsWindow
{
    private const string LimiterSettingKey = "audio.limiter.v1";

    // Avant toute activation de la sortie : le limiteur ne s'engage jamais en cours de diffusion (pas de trou de 1 ms).
    private async Task LoadLimiterAsync(CancellationToken token)
    {
        var saved = new LimiterSettings();
        try
        {
            if (await settings.GetAsync(LimiterSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<LimiterSettings>(json) is { IsValid: true } valid
                    ? valid : throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Limiteur de sortie : réglage illisible ({ErrorType})", ex.GetType().Name);
            LimiterStatus.Text = LimiterText.InvalidStored;
            Warn(LimiterFields, SoundItem);
        }
        ShowLimiter(saved);
        output.ConfigureLimiter(saved);
        RefreshLatency();
    }

    private void ShowLimiter(LimiterSettings value)
    {
        LimiterEnabled.IsChecked = value.Enabled;
        LimiterCeiling.Text = LimiterEntry.Format(value.CeilingDb);
        LimiterRelease.Text = value.ReleaseMs.ToString(CultureInfo.CurrentCulture);
    }

    private async void SaveLimiterClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (LimiterEntry.Parse(LimiterEnabled.IsChecked == true, LimiterCeiling.Text, LimiterRelease.Text) is not { } selected)
        {
            LimiterStatus.Text = LimiterText.Invalid;
            return;
        }

        LimiterFields.IsEnabled = false;
        try
        {
            await settings.SetAsync(LimiterSettingKey, JsonSerializer.Serialize(selected), closing);
            output.ConfigureLimiter(selected);
            ShowLimiter(selected);
            RefreshLatency();
            ClearWarning(LimiterFields);
            LimiterStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { LimiterStatus.Text = Strings.SaveError; }
        finally { LimiterFields.IsEnabled = true; }
    }

    internal void RefreshLatency()
    {
        var lines = new List<string>(2);
        if (output.ProgramLatency is { } program)
            lines.Add(string.Format(CultureInfo.CurrentCulture, LimiterText.LatencyProgram, LimiterEntry.Describe(program)));
        if (output.HeadphoneLatency is { } headphones)
            lines.Add(string.Format(CultureInfo.CurrentCulture, LimiterText.LatencyHeadphones, LimiterEntry.Describe(headphones)));
        string text = lines.Count == 0 ? LimiterText.LatencyOffline : string.Join(Environment.NewLine, lines);
        if (LatencyStatus.Text != text)
            LatencyStatus.Text = text;
    }
}
