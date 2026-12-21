namespace AntennaLive.Core;

/// <summary>
/// Grille de temps d'un titre (AUD-17) : tempo constant et ancre, position d'un premier temps de mesure, ramenée dans la
/// première mesure du fichier. Mesures de quatre temps. Positions en temps du fichier, comme les marqueurs.
/// </summary>
public readonly record struct BeatGrid
{
    public const int BeatsPerBar = 4;
    public const double MinBpm = 30;
    public const double MaxBpm = 300;

    /// <summary>Indice de fiabilité à partir duquel la grille sert aux enchaînements calés (AUD-18).</summary>
    public const double ReliableConfidence = 0.85;

    public BeatGrid(double bpm, TimeSpan anchor)
    {
        if (!double.IsFinite(bpm) || bpm < MinBpm || bpm > MaxBpm)
            throw new ArgumentOutOfRangeException(nameof(bpm));
        Bpm = Math.Round(bpm, 3);
        long bar = (long)Math.Round(BeatsPerBar * 60 / Bpm * TimeSpan.TicksPerSecond);
        long ticks = anchor.Ticks % bar;
        Anchor = TimeSpan.FromTicks(ticks < 0 ? ticks + bar : ticks);
    }

    public double Bpm { get; }

    /// <summary>Premier temps de mesure le plus tôt du fichier, entre 0 et une mesure.</summary>
    public TimeSpan Anchor { get; }

    public double BeatSeconds => 60 / Bpm;

    public TimeSpan Beat => TimeSpan.FromSeconds(BeatSeconds);

    /// <summary>Position du temps numéro <paramref name="index"/> (0 = ancre, négatif avant elle).</summary>
    public TimeSpan BeatTime(long index) =>
        Anchor + TimeSpan.FromTicks((long)Math.Round(index * BeatSeconds * TimeSpan.TicksPerSecond));

    /// <summary>Numéro du dernier temps à <paramref name="time"/> ou avant.</summary>
    public long IndexAt(TimeSpan time) => (long)Math.Floor((time - Anchor).TotalSeconds / BeatSeconds);

    public static bool IsDownbeat(long index) => index % BeatsPerBar == 0;

    /// <summary>Numéro de mesure d'un temps, la première mesure de l'ancre portant le numéro 1.</summary>
    public static long BarNumber(long index) => (long)Math.Floor((double)index / BeatsPerBar) + 1;

    /// <summary>Temps le plus proche de <paramref name="time"/>.</summary>
    public TimeSpan Nearest(TimeSpan time) =>
        BeatTime((long)Math.Round((time - Anchor).TotalSeconds / BeatSeconds));

    /// <summary>Toute la grille décalée.</summary>
    public BeatGrid Shift(TimeSpan delta) => new(Bpm, Anchor + delta);

    /// <summary>Le premier temps de mesure passe à <paramref name="time"/>, le tempo reste.</summary>
    public BeatGrid WithDownbeatAt(TimeSpan time) => new(Bpm, time);

    /// <summary>Autre tempo, autour du même premier temps de mesure.</summary>
    public BeatGrid WithBpm(double bpm) => new(bpm, Anchor);

    /// <summary>Tempo double (87 lu pour 174) : l'ancre reste un premier temps de mesure.</summary>
    public BeatGrid Doubled() => WithBpm(Bpm * 2);

    /// <summary>Tempo moitié : l'ancre reste un premier temps de mesure.</summary>
    public BeatGrid Halved() => WithBpm(Bpm / 2);

    public static bool IsReliable(double? confidence) => confidence >= ReliableConfidence;

    /// <summary>
    /// BPM à imposer après un réglage de la grille dans l'éditeur : le tempo arrondi s'il a changé (×2, ÷2, saisie),
    /// pour ne jamais afficher 174 avec une grille à 87 ; <c>null</c> sinon (décalage seul, retour à la détection).
    /// </summary>
    public static long? ImposedBpm(BeatGrid? before, BeatGrid? after) =>
        after is { } edited && (before is not { } original || Math.Round(original.Bpm) != Math.Round(edited.Bpm))
            ? (long)Math.Round(edited.Bpm)
            : null;

    /// <summary>Grille lue en base, ou <c>null</c> si elle manque ou sort des bornes.</summary>
    public static BeatGrid? FromStored(double? bpm, long? anchorTicks) =>
        bpm is { } value && anchorTicks is { } ticks && double.IsFinite(value) && value is >= MinBpm and <= MaxBpm
            ? new BeatGrid(value, TimeSpan.FromTicks(ticks))
            : null;
}

/// <summary>Grille calculée par l'analyse (AUD-17) et son indice de fiabilité, de 0 à 1.</summary>
public sealed record BeatAnalysis(BeatGrid Grid, double Confidence)
{
    public bool IsReliable => BeatGrid.IsReliable(Confidence);
}
