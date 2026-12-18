namespace AntennaLive.Core;

/// <summary>Mesures enregistrées par l'analyse de fond (MED-07) : loudness intégré et crête du fichier.</summary>
public readonly record struct MediaLoudness(double? Lufs, double? PeakDbfs);

/// <summary>
/// Normalisation à la lecture (MED-10) et seuil des silences de bord (MED-09). Le gain ne modifie jamais le fichier.
/// </summary>
public sealed record LoudnessSettings(bool Enabled = true, double TargetLufs = LoudnessSettings.DefaultTarget,
    double MaxBoostDb = LoudnessSettings.DefaultMaxBoost, double SilenceThresholdDb = LoudnessSettings.DefaultSilenceThreshold)
{
    public const double DefaultTarget = -18;
    public const double DefaultMaxBoost = 6;
    public const double DefaultSilenceThreshold = -50;
    public const double MinTarget = -30;
    public const double MaxTarget = -10;
    public const double MaxBoostLimit = 20;
    public const double MinSilenceThreshold = -80;
    public const double MaxSilenceThreshold = -20;

    /// <summary>Marge sous la pleine échelle qu'une remontée de niveau ne franchit jamais.</summary>
    public const double PeakCeilingDbfs = -1;

    public static LoudnessSettings Default { get; } = new();

    public bool IsValid =>
        double.IsFinite(TargetLufs) && TargetLufs is >= MinTarget and <= MaxTarget &&
        double.IsFinite(MaxBoostDb) && MaxBoostDb is >= 0 and <= MaxBoostLimit &&
        double.IsFinite(SilenceThresholdDb) && SilenceThresholdDb is >= MinSilenceThreshold and <= MaxSilenceThreshold;

    /// <summary>
    /// Gain en dB vers la cible. Une baisse n'a pas de limite. Une remontée est bornée par <see cref="MaxBoostDb"/> et
    /// par la crête mesurée, qui reste sous <see cref="PeakCeilingDbfs"/>. Sans mesure ou désactivée : 0 dB.
    /// </summary>
    public double GainDb(MediaLoudness measure)
    {
        if (!Enabled || measure.Lufs is not { } lufs || !double.IsFinite(lufs))
            return 0;
        double gain = TargetLufs - lufs;
        if (gain <= 0)
            return gain;
        gain = Math.Min(gain, MaxBoostDb);
        if (measure.PeakDbfs is { } peak && double.IsFinite(peak))
            gain = Math.Min(gain, Math.Max(0, PeakCeilingDbfs - peak));
        return gain;
    }

    /// <summary>Facteur linéaire appliqué aux échantillons par le décodeur.</summary>
    public float Gain(MediaLoudness measure) => (float)Math.Pow(10, GainDb(measure) / 20);
}

/// <summary>Cue in / cue out proposés par les silences de bord (MED-09), jamais enregistrés dans les marqueurs.</summary>
public readonly record struct AutoCues(TimeSpan? CueIn, TimeSpan? CueOut)
{
    /// <summary>
    /// Silences mesurés au seuil de l'analyse. Un fichier entièrement silencieux ne propose rien.
    /// </summary>
    public static AutoCues FromSilences(TimeSpan analyzedDuration, TimeSpan leading, TimeSpan trailing)
    {
        if (analyzedDuration <= TimeSpan.Zero || leading + trailing >= analyzedDuration)
            return default;
        return new(leading > TimeSpan.Zero ? leading : null,
            trailing > TimeSpan.Zero ? analyzedDuration - trailing : null);
    }

    /// <summary>
    /// Marqueurs de lecture : un cue saisi à la main l'emporte toujours. Un cue proposé n'est retenu que s'il laisse
    /// tous les autres marqueurs dans la plage lue ; sinon il est ignoré, seul.
    /// </summary>
    public PlaybackMarkers Apply(PlaybackMarkers markers, TimeSpan duration)
    {
        var result = markers;
        if (markers.CueIn is null && CueIn is { } cueIn && cueIn > TimeSpan.Zero &&
            (result with { CueIn = cueIn }).Fits(duration))
            result = result with { CueIn = cueIn };
        if (markers.CueOut is null && CueOut is { } cueOut && cueOut < duration &&
            (result with { CueOut = cueOut }).Fits(duration))
            result = result with { CueOut = cueOut };
        return result;
    }
}
