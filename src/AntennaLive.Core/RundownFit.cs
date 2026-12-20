namespace AntennaLive.Core;

/// <summary>Tout ce que <see cref="RundownSequence.Schedule"/> demande, pour refaire la prévision sur un conducteur modifié.</summary>
public sealed record RundownForecastInput(IReadOnlyList<IRundownEntry> Entries, int Next, RundownPlayback? Current,
    DateTimeOffset Now, RundownMode Mode, bool Armed, TimeSpan Crossfade, IReadOnlyList<FixedPoint> Points,
    bool FixedArmed = false, Func<int, bool>? SkipTrack = null)
{
    public RundownSchedule Schedule() =>
        RundownSequence.Schedule(Entries, Next, Current, Now, Mode, Armed, Crossfade, Points, FixedArmed, SkipTrack);
}

/// <summary>Ce que l'ajustement propose.</summary>
public enum RundownFitKind
{
    /// <summary>L'écart tient déjà dans la tolérance.</summary>
    None,
    /// <summary>Le contenu déborde : retirer les lignes proposées.</summary>
    Remove,
    /// <summary>Le contenu manque : ajouter des titres avant l'heure fixe.</summary>
    Add,
    /// <summary>Le contenu déborde et aucune ligne ne peut être retirée utilement.</summary>
    Unreachable
}

/// <summary>Proposition d'ajustement vers la prochaine heure fixe (CON-23).</summary>
/// <param name="Drift">Écart prévu avant ajustement : positif si le contenu déborde, négatif s'il manque.</param>
/// <param name="Remove">Index des lignes à retirer, dans l'ordre du conducteur.</param>
/// <param name="Result">Écart prévu une fois les lignes retirées (égal à <paramref name="Drift"/> sinon).</param>
/// <param name="InsertAt">Index où insérer des titres pour combler un manque : juste avant la ligne calée.</param>
public sealed record RundownFitPlan(FixedPoint Point, TimeSpan Drift, RundownFitKind Kind, IReadOnlyList<int> Remove,
    TimeSpan Result, int InsertAt)
{
    /// <summary>Durée à combler, nulle s'il ne manque rien.</summary>
    public TimeSpan Missing => Kind == RundownFitKind.Add ? -Drift : TimeSpan.Zero;
}

/// <summary>
/// Ajustement au temps (CON-23, ADR-65) : propose des lignes à retirer ou une durée à combler pour tomber sur la prochaine
/// heure fixe. Fonctions pures, hors antenne : chaque proposition est vérifiée en refaisant la prévision du conducteur
/// (<see cref="RundownSequence.Schedule"/>), fondus et points de mix compris. Rien n'est appliqué ici.
/// </summary>
public static class RundownFit
{
    /// <summary>Écart accepté : juste sous le seuil orange de l'écart prévu (ADR-32).</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(30);

    /// <summary>Lignes examinées au plus pour un retrait, les plus proches de l'heure fixe (2^16 combinaisons).</summary>
    public const int MaxCandidates = 16;

    /// <summary>
    /// Prévision vers la prochaine heure fixe après avoir retiré les lignes <paramref name="removed"/> et inséré
    /// <paramref name="added"/> juste avant la ligne calée. Nulle s'il n'y a pas d'heure fixe à venir.
    /// </summary>
    public static FixedForecast? Forecast(RundownForecastInput input, IReadOnlyCollection<int>? removed = null,
        IReadOnlyList<IRundownEntry>? added = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (RundownFixedTimes.Next(input.Points, input.Now) is not { } target)
            return null;
        if ((removed is null || removed.Count == 0) && (added is null || added.Count == 0))
            return input.Schedule().Fixed;

        var gone = removed is null ? [] : new HashSet<int>(removed);
        if (gone.Any(index => index < input.Next || index >= input.Entries.Count || index == target.Index))
            throw new ArgumentOutOfRangeException(nameof(removed), "Only upcoming rows other than the fixed one can be removed.");

        List<IRundownEntry> entries = new(input.Entries.Count + (added?.Count ?? 0));
        var original = new List<int>(entries.Capacity); // index d'origine, -1 pour une ligne ajoutée
        var map = new Dictionary<int, int>();
        for (int i = 0; i < input.Entries.Count; i++)
        {
            if (i == target.Index && added is not null)
            {
                foreach (var entry in added)
                {
                    entries.Add(entry);
                    original.Add(-1);
                }
            }
            if (gone.Contains(i))
                continue;
            map[i] = entries.Count;
            entries.Add(input.Entries[i]);
            original.Add(i);
        }
        var points = input.Points.Where(point => map.ContainsKey(point.Index))
            .Select(point => point with { Index = map[point.Index] }).ToList();
        Func<int, bool>? skip = input.SkipTrack is { } skipTrack ? index => original[index] >= 0 && skipTrack(original[index]) : null;
        return (input with { Entries = entries, Points = points, SkipTrack = skip }).Schedule().Fixed;
    }

    /// <summary>
    /// Proposition vers la prochaine heure fixe, nulle s'il n'y en a pas. Débordement : parmi les titres à venir avant la ligne
    /// calée que <paramref name="removable"/> accepte (et qui ne sont pas calés eux-mêmes), la combinaison qui ramène l'écart
    /// dans la tolérance en retirant le moins de lignes ordinaires, les lignes « à couper » (<paramref name="cutCandidate"/>)
    /// d'abord ; sinon, celle qui laisse le plus petit écart. Manque : la durée à combler et l'index d'insertion.
    /// </summary>
    public static RundownFitPlan? Plan(RundownForecastInput input, Func<int, bool> removable, Func<int, bool> cutCandidate,
        TimeSpan? tolerance = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(removable);
        ArgumentNullException.ThrowIfNull(cutCandidate);
        var margin = tolerance ?? Tolerance;
        if (Forecast(input) is not { } forecast)
            return null;
        var point = forecast.Point;
        var drift = forecast.Drift;
        if (drift.Duration() <= margin)
            return new(point, drift, RundownFitKind.None, [], drift, point.Index);
        if (drift < TimeSpan.Zero)
            return new(point, drift, RundownFitKind.Add, [], drift, point.Index);

        // Ce que chaque ligne retirée seule fait gagner ; une ligne déjà sautée ou ignorée ne gagne rien.
        List<(int Index, long Gain, bool Cut)> lines = [];
        for (int i = point.Index - 1; i >= input.Next && lines.Count < MaxCandidates; i--)
        {
            var entry = input.Entries[i];
            if (entry.Kind != RundownItemKind.Track || entry.Fixed is not null || !removable(i))
                continue;
            var gain = drift - (Forecast(input, [i])?.Drift ?? drift);
            if (gain > TimeSpan.Zero)
                lines.Add((i, gain.Ticks, cutCandidate(i)));
        }
        if (lines.Count == 0)
            return new(point, drift, RundownFitKind.Unreachable, [], drift, point.Index);

        // Gains additionnés pour classer les combinaisons ; la meilleure est ensuite vérifiée par la prévision réelle.
        int count = lines.Count;
        var sums = new long[1 << count];
        int bestMask = 0;
        var bestScore = Score(0, drift.Ticks);
        for (int mask = 1; mask < sums.Length; mask++)
        {
            int low = System.Numerics.BitOperations.TrailingZeroCount(mask);
            sums[mask] = sums[mask & (mask - 1)] + lines[low].Gain;
            var score = Score(mask, drift.Ticks - sums[mask]);
            if (score.CompareTo(bestScore) < 0)
                (bestMask, bestScore) = (mask, score);
        }
        if (bestMask == 0)
            return new(point, drift, RundownFitKind.Unreachable, [], drift, point.Index);

        var remove = Enumerable.Range(0, count).Where(bit => (bestMask & (1 << bit)) != 0).Select(bit => lines[bit].Index)
            .Order().ToList();
        var result = Forecast(input, remove)?.Drift ?? drift;
        return new(point, drift, RundownFitKind.Remove, remove, result, point.Index - remove.Count);

        // Dans la tolérance d'abord (le moins de lignes ordinaires, puis le moins de lignes), sinon le plus petit écart.
        (int Outside, int Ordinary, int Lines, long Residual) Score(int mask, long residual)
        {
            bool fits = Math.Abs(residual) <= margin.Ticks;
            int ordinary = 0, total = 0;
            for (int bit = 0; bit < count; bit++)
            {
                if ((mask & (1 << bit)) == 0)
                    continue;
                total++;
                if (!lines[bit].Cut)
                    ordinary++;
            }
            return fits ? (0, ordinary, total, Math.Abs(residual)) : (1, 0, 0, Math.Abs(residual));
        }
    }
}
