namespace AntennaLive.Core;

public enum TimingLevel { None, Soon, Now }

/// <summary>Minuteur de séquence (ANI-07) : reste de l'élément en cours, nul s'il n'a pas de durée prévue.</summary>
public readonly record struct SequenceState(TimeSpan Elapsed, TimeSpan? Remaining, TimingLevel Level);

/// <summary>Backtiming de fin d'émission (ANI-08).</summary>
/// <param name="Remaining">Temps avant la fin imposée, négatif une fois dépassée.</param>
/// <param name="Balance">Positif : temps à caser ; négatif : temps à couper.</param>
/// <param name="Cuttable">Durée des lignes « à couper » pas encore passées.</param>
public readonly record struct EndBacktime(DateTimeOffset EndAt, TimeSpan Remaining, DateTimeOffset ProjectedEnd,
    TimeSpan Balance, TimeSpan Cuttable, TimingLevel EndLevel, TimingLevel BalanceLevel)
{
    /// <summary>Couper les lignes marquées suffit à tenir la fin.</summary>
    public bool CutSuffices => Balance < TimeSpan.Zero && Cuttable > TimeSpan.Zero && Cuttable >= -Balance;
}

/// <summary>
/// Règles de ANI-07 et ANI-08, les mêmes seuils et le même calcul que OnAir-Desk (valeurs par défaut de sa bande de
/// temps) pour que les deux écrans concordent. Fonctions pures, sans horloge propre.
/// </summary>
public static class SequenceTiming
{
    /// <summary>Reste de séquence à partir duquel l'alerte passe à l'orange.</summary>
    public static readonly TimeSpan SequenceSoon = TimeSpan.FromSeconds(15);

    /// <summary>Reste avant la fin imposée : orange à 5 min, rouge à 1 min.</summary>
    public static readonly TimeSpan EndSoon = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan EndNow = TimeSpan.FromMinutes(1);

    /// <summary>Un élément sans durée prévue (zéro) n'a que son temps écoulé, jamais d'alerte.</summary>
    /// <param name="speed">
    /// Vitesse de lecture (AUD-16) : durée prévue et position sont en temps du titre, écoulé et reste en temps réel
    /// à la vitesse en cours (leur somme est la durée prévue à cette vitesse).
    /// </param>
    public static SequenceState Sequence(TimeSpan planned, TimeSpan position, double speed = 1)
    {
        double rate = speed > 0 ? speed : 1;
        var elapsed = (position < TimeSpan.Zero ? TimeSpan.Zero : position) / rate;
        if (planned <= TimeSpan.Zero)
            return new(elapsed, null, TimingLevel.None);
        var remaining = planned / rate - elapsed;
        return new(elapsed, remaining, remaining < TimeSpan.Zero ? TimingLevel.Now
            : remaining <= SequenceSoon ? TimingLevel.Soon : TimingLevel.None);
    }

    /// <param name="projectedEnd">Fin estimée du conducteur (<see cref="RundownSchedule.End"/>).</param>
    /// <param name="cuttable">Durée des lignes à couper qui doivent encore passer.</param>
    public static EndBacktime Backtime(DateTimeOffset targetEnd, DateTimeOffset now, DateTimeOffset projectedEnd,
        TimeSpan cuttable)
    {
        var remaining = targetEnd - now;
        var balance = targetEnd - projectedEnd;
        var endLevel = remaining <= EndNow ? TimingLevel.Now : remaining <= EndSoon ? TimingLevel.Soon : TimingLevel.None;
        var balanceLevel = balance >= TimeSpan.Zero ? TimingLevel.None
            : remaining <= EndSoon ? TimingLevel.Now : TimingLevel.Soon;
        return new(targetEnd, remaining, projectedEnd, balance, cuttable, endLevel, balanceLevel);
    }
}
