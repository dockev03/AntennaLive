namespace AntennaLive.Core;

/// <summary>Réglages de l'enchaînement calé sur le temps (AUD-18).</summary>
public sealed record BeatMixSettings
{
    public const double MaxTolerance = 0.08;
    public const double MinReturnRate = 0.001;
    public const double MaxReturnRate = 0.02;
    public const double MinBassCutoff = 80;
    public const double MaxBassCutoff = 300;
    public const int MaxBassSwapBeats = 4;

    public static BeatMixSettings Default { get; } = new(true, 0.06, 0.005);

    /// <summary>Le départ calé avance le point de mix de 15 s au plus, jamais plus tard.</summary>
    public static readonly TimeSpan MaxAdvance = TimeSpan.FromSeconds(15);

    /// <param name="tolerance">Écart de tempo accepté, de 0 à 0,08 (borne du varispeed).</param>
    /// <param name="returnRate">Retour au tempo d'origine, en vitesse par seconde (0,005 = 0,5 % par seconde).</param>
    /// <param name="bassSwap">Échange des basses pendant le fondu calé (23h).</param>
    /// <param name="bassCutoff">Fréquence de coupure des basses, de 80 à 300 Hz.</param>
    /// <param name="bassSwapBeats">Durée de la bascule en temps, de 0 (coupure nette) à 4.</param>
    public BeatMixSettings(bool enabled, double tolerance, double returnRate, bool bassSwap = true,
        double bassCutoff = 200, int bassSwapBeats = 1)
    {
        if (!double.IsFinite(tolerance) || tolerance < 0 || tolerance > MaxTolerance)
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        if (!double.IsFinite(returnRate) || returnRate < MinReturnRate || returnRate > MaxReturnRate)
            throw new ArgumentOutOfRangeException(nameof(returnRate));
        if (!double.IsFinite(bassCutoff) || bassCutoff < MinBassCutoff || bassCutoff > MaxBassCutoff)
            throw new ArgumentOutOfRangeException(nameof(bassCutoff));
        if (bassSwapBeats is < 0 or > MaxBassSwapBeats)
            throw new ArgumentOutOfRangeException(nameof(bassSwapBeats));
        BassSwap = bassSwap;
        BassCutoff = bassCutoff;
        BassSwapBeats = bassSwapBeats;
        Enabled = enabled;
        Tolerance = tolerance;
        ReturnRate = returnRate;
    }

    public bool Enabled { get; }
    public double Tolerance { get; }
    public double ReturnRate { get; }
    public bool BassSwap { get; }
    public double BassCutoff { get; }
    public int BassSwapBeats { get; }
}

/// <summary>
/// Un titre vu par le calage : grille en temps du fichier, et temps du fichier de la trame 0 du titre lu
/// (cue in, moins le temps ajouté par une boucle d'intro déjà jouée).
/// </summary>
public readonly record struct BeatMixTrack(BeatGrid? Grid, bool Reliable, TimeSpan FileOffset, TimeSpan Length,
    bool IntroLoop = false);

/// <summary>Calé, ou raison du repli sur le fondu classique. La valeur par défaut n'est jamais un calage.</summary>
public enum BeatMixOutcome { Disabled, NoGrid, Unreliable, IntroLoop, TempoGap, TooShort, NoBeat, Matched }

/// <summary>Où tombe le point de calage dans le titre sortant, du plus au moins recherché.</summary>
public enum BeatMixAlignment { Phrase16, Phrase8, Bar, Beat }

/// <summary>Résultat du calage. Positions en temps du titre sortant, durée du fondu en temps réel.</summary>
/// <param name="Start">Départ du titre entrant.</param>
/// <param name="Point">Temps du sortant où tombe le premier temps de mesure de l'entrant.</param>
/// <param name="Speed">Vitesse de départ de l'entrant, tenue pendant tout le fondu.</param>
/// <param name="Fade">Durée du fondu, au moins l'intro de l'entrant jusqu'à son premier temps de mesure plus un temps.</param>
/// <param name="Preroll">Temps réel entre le départ et le premier temps de mesure de l'entrant.</param>
/// <param name="Bar">Durée d'une mesure de l'entrant en temps réel, à sa vitesse de départ.</param>
public readonly record struct BeatMixPlan(BeatMixOutcome Outcome, TimeSpan Start = default, TimeSpan Point = default,
    double Speed = 1, TimeSpan Fade = default, BeatMixAlignment Alignment = BeatMixAlignment.Beat,
    TimeSpan Preroll = default, TimeSpan Bar = default)
{
    public bool Matched => Outcome == BeatMixOutcome.Matched;
}

/// <summary>
/// Enchaînement calé sur le temps (AUD-18). Pur et sans allocation : le moteur l'appelle dans le rendu, l'interface pour
/// ses heures estimées. Le premier temps de mesure de l'entrant, à partir de son cue in, tombe sur un temps du sortant,
/// de préférence une fin de phrase (16 puis 8 mesures, comptées depuis la mesure 1 de la grille), puis un premier temps de
/// mesure, puis un temps. L'entrant part au tempo réel du sortant ; sinon, repli sur le fondu classique.
/// </summary>
public static class BeatMix
{
    // Marge d'arrondi entre la position du rendu et le départ prévu, sans changer de choix d'un bloc à l'autre.
    private const double Slack = 0.005;
    private static readonly double[] Ratios = [1, 2, 0.5];

    /// <param name="position">Position actuelle du sortant, en temps du titre.</param>
    /// <param name="outgoingSpeed">Vitesse du lecteur du sortant (AUD-16).</param>
    /// <param name="classicStart">Départ du fondu classique, en temps du titre sortant.</param>
    /// <param name="crossfade">Fondu demandé pour l'entrant, en temps réel.</param>
    public static BeatMixPlan Plan(BeatMixSettings settings, BeatMixTrack outgoing, TimeSpan position,
        double outgoingSpeed, TimeSpan classicStart, BeatMixTrack incoming, TimeSpan crossfade)
    {
        if (!settings.Enabled)
            return new(BeatMixOutcome.Disabled);
        if (outgoing.Grid is not { } a || incoming.Grid is not { } b)
            return new(BeatMixOutcome.NoGrid);
        if (!outgoing.Reliable || !incoming.Reliable)
            return new(BeatMixOutcome.Unreliable);
        if (incoming.IntroLoop)
            return new(BeatMixOutcome.IntroLoop);

        double speedA = double.IsFinite(outgoingSpeed) && outgoingSpeed > 0 ? outgoingSpeed : 1;
        double tempo = a.Bpm * speedA;
        double speed = 0;
        foreach (double ratio in Ratios)
        {
            double candidate = tempo / (b.Bpm * ratio);
            if (speed == 0 || Math.Abs(candidate - 1) < Math.Abs(speed - 1))
                speed = candidate;
        }
        if (Math.Abs(speed - 1) > settings.Tolerance + 1e-9 || Math.Abs(speed - 1) > BeatMixSettings.MaxTolerance + 1e-9)
            return new(BeatMixOutcome.TempoGap);

        // Premier temps de mesure de l'entrant à partir de son cue in.
        double barB = BeatGrid.BeatsPerBar * b.BeatSeconds;
        double cueIn = incoming.FileOffset.TotalSeconds;
        double anchorB = b.Anchor.TotalSeconds;
        double downbeat = anchorB + Math.Ceiling((cueIn - anchorB) / barB - 1e-9) * barB;
        double preroll = (downbeat - cueIn) / speed; // Temps réel.
        if (preroll > BeatMixSettings.MaxAdvance.TotalSeconds || downbeat - cueIn >= incoming.Length.TotalSeconds)
            return new(BeatMixOutcome.TooShort);

        double beat = a.BeatSeconds / speedA;
        double fade = Math.Max(Math.Max(crossfade.TotalSeconds, 0), preroll + beat);
        if (fade * speed > incoming.Length.TotalSeconds)
            return new(BeatMixOutcome.TooShort);
        double prerollTrack = preroll * speedA;
        double lo = Math.Max(position.TotalSeconds - Slack,
            classicStart.TotalSeconds - BeatMixSettings.MaxAdvance.TotalSeconds * speedA);
        double hi = Math.Min(classicStart.TotalSeconds, outgoing.Length.TotalSeconds - fade * speedA);
        if (hi < lo)
            return new(BeatMixOutcome.NoBeat);

        // Temps du sortant en temps du fichier : le titre lu commence à FileOffset.
        double offsetA = outgoing.FileOffset.TotalSeconds;
        double anchorA = a.Anchor.TotalSeconds;
        long first = (long)Math.Ceiling((lo + prerollTrack + offsetA - anchorA) / a.BeatSeconds - 1e-9);
        long last = (long)Math.Floor((hi + prerollTrack + offsetA - anchorA) / a.BeatSeconds + 1e-9);
        long best = long.MinValue;
        var alignment = BeatMixAlignment.Beat;
        for (long index = last; index >= first; index--)
        {
            var level = Level(index);
            if (best == long.MinValue || level < alignment)
            {
                best = index;
                alignment = level;
                if (level == BeatMixAlignment.Phrase16)
                    break;
            }
        }
        if (best == long.MinValue)
            return new(BeatMixOutcome.NoBeat);

        double point = anchorA + best * a.BeatSeconds - offsetA;
        return new(BeatMixOutcome.Matched, TimeSpan.FromSeconds(point - prerollTrack), TimeSpan.FromSeconds(point),
            speed, TimeSpan.FromSeconds(fade), alignment, TimeSpan.FromSeconds(preroll),
            TimeSpan.FromSeconds(barB / speed));
    }

    /// <summary>
    /// Échange des basses d'un départ calé : début et durée en temps réel depuis le départ de l'entrant. La bascule commence
    /// sur le premier temps de mesure de l'entrant le plus proche du milieu du fondu et se termine avant sa fin (durée
    /// raccourcie s'il le faut) ; <c>null</c> sans calage ou sans échange.
    /// </summary>
    public static (TimeSpan Start, TimeSpan Length)? BassSwap(BeatMixSettings settings, BeatMixPlan plan)
    {
        if (!settings.BassSwap || !plan.Matched || plan.Bar <= TimeSpan.Zero)
            return null;
        double bar = plan.Bar.TotalSeconds;
        double fade = plan.Fade.TotalSeconds;
        double preroll = plan.Preroll.TotalSeconds;
        double length = settings.BassSwapBeats * bar / BeatGrid.BeatsPerBar;
        double best = preroll;
        for (double start = preroll; start + 1e-9 < fade; start += bar)
        {
            if (start + length <= fade + 1e-9 && Math.Abs(start - fade / 2) < Math.Abs(best - fade / 2))
                best = start;
        }
        return (TimeSpan.FromSeconds(best), TimeSpan.FromSeconds(Math.Max(0, Math.Min(length, fade - best))));
    }

    private static BeatMixAlignment Level(long index)
    {
        if (!BeatGrid.IsDownbeat(index))
            return BeatMixAlignment.Beat;
        long bar = BeatGrid.BarNumber(index) - 1;
        return bar % 16 == 0 ? BeatMixAlignment.Phrase16 : bar % 8 == 0 ? BeatMixAlignment.Phrase8 : BeatMixAlignment.Bar;
    }
}
