using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Ce que montre un vumètre : deux barres de 0 à 1 (échelle en dB) et le voyant de saturation.</summary>
public readonly record struct MeterReading(double Left, double Right, bool Clipped);

/// <summary>
/// Balistique d'un vumètre (AUD-08) : montée immédiate, descente régulière, saturation tenue assez longtemps pour être vue.
/// Le temps vient de l'horloge injectée, pas du nombre d'affichages.
/// </summary>
internal sealed class MeterBallistics(LevelMeter meter, TimeProvider time)
{
    public const double FloorDecibels = -48;
    public const double FallDecibelsPerSecond = 20;
    public static readonly TimeSpan ClipHold = TimeSpan.FromSeconds(1.5);

    private double left = FloorDecibels;
    private double right = FloorDecibels;
    private long? last;
    private long? clipped;

    public MeterReading Update()
    {
        var peak = meter.Take();
        long now = time.GetTimestamp();
        // Premier relevé : la crête accumulée avant l'ouverture de la vue n'est plus d'actualité.
        if (last is not { } before)
        {
            last = now;
            return default;
        }
        last = now;
        double fall = FallDecibelsPerSecond * time.GetElapsedTime(before, now).TotalSeconds;
        left = Math.Max(Decibels(peak.Left), left - fall);
        right = Math.Max(Decibels(peak.Right), right - fall);
        if (peak.Max > 1)
            clipped = now;
        else if (clipped is { } since && time.GetElapsedTime(since, now) >= ClipHold)
            clipped = null;
        return new(Scale(left), Scale(right), clipped is not null);
    }

    /// <summary>Position d'un niveau en dB sur la barre.</summary>
    public static double Scale(double decibels) => Math.Clamp(1 - decibels / FloorDecibels, 0, 1);

    private static double Decibels(float peak) => peak <= 0 ? FloorDecibels : Math.Clamp(20 * Math.Log10(peak), FloorDecibels, 0);
}
