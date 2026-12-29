using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Voyant du limiteur de sortie (AUD-13). Son réglage est dans <see cref="SettingsWindow"/>.</summary>
public partial class MainWindow
{
    /// <summary>Le voyant LIM s'allume au-delà de 1 dB de réduction, pas pour un simple effleurement du plafond.</summary>
    private const double LimiterBadgeDb = 1;

    private long? limiterLitAt;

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
}
