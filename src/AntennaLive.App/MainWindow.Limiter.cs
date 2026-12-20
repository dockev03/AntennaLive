using System.Globalization;
using System.Text.Json;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>Limiteur de sortie (AUD-13) et latence affichée (AUD-15).</summary>
public partial class MainWindow
{
    private const string LimiterSettingKey = "audio.limiter.v1";

    /// <summary>Le voyant LIM s'allume au-delà de 1 dB de réduction, pas pour un simple effleurement du plafond.</summary>
    private const double LimiterBadgeDb = 1;

    private long? limiterLitAt;

    // Avant toute activation de la sortie : le limiteur ne s'engage jamais en cours de diffusion (pas de trou de 1 ms).
    private async Task LoadLimiterAsync(CancellationToken token)
    {
        var saved = new LimiterSettings();
        try
        {
            if (await rundownSettings.GetAsync(LimiterSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<LimiterSettings>(json) is { IsValid: true } valid
                    ? valid : throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Limiteur de sortie : réglage illisible ({ErrorType})", ex.GetType().Name);
            LimiterStatus.Text = LimiterText.InvalidStored;
            LimiterEditor.IsExpanded = true;
        }
        ShowLimiter(saved);
        output.ConfigureLimiter(saved);
        RefreshLatency();
    }

    private void ShowLimiter(LimiterSettings settings)
    {
        LimiterEnabled.IsChecked = settings.Enabled;
        LimiterCeiling.Text = LimiterEntry.Format(settings.CeilingDb);
        LimiterRelease.Text = settings.ReleaseMs.ToString(CultureInfo.CurrentCulture);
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
            await rundownSettings.SetAsync(LimiterSettingKey, JsonSerializer.Serialize(selected), lifetime.Token);
            output.ConfigureLimiter(selected);
            ShowLimiter(selected);
            RefreshLatency();
            LimiterStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { LimiterStatus.Text = Strings.SaveError; }
        finally { LimiterFields.IsEnabled = true; }
    }

    /// <summary>Voyant LIM tenu aussi longtemps que SAT, pour être vu à l'antenne.</summary>
    private void RefreshLimiterBadge()
    {
        double reduction = LimiterReduction.ToDecibels(players.LimiterReduction.Take());
        if (reduction >= LimiterBadgeDb)
            limiterLitAt = time.GetTimestamp();
        bool lit = output.Mode != OutputMode.Offline && output.Limiter?.Enabled == true &&
            limiterLitAt is { } at && time.GetElapsedTime(at) < MeterBallistics.ClipHold;
        LimiterBadge.Visibility = lit ? Visibility.Visible : Visibility.Hidden;
    }

    private void RefreshLatency()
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
