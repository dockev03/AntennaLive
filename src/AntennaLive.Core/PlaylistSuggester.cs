namespace AntennaLive.Core;

/// <summary>Titre proposé pour remplacer une ligne (CON-25) ou combler un manque (CON-23).</summary>
/// <param name="Difference">Durée du titre moins la durée visée : positive s'il est plus long, nulle sans durée visée.</param>
/// <param name="Breaks">Règle de rotation que ce titre enfreindrait ; il reste proposable, signalé et classé après.</param>
public sealed record PlaylistSuggestion(PlaylistCandidate Candidate, TimeSpan Difference, PlaylistRelaxation Breaks);

/// <summary>
/// Propositions de titres pour le conducteur déjà construit (CON-25, CON-23), avec les règles de la génération automatique
/// (ADR-64). Fonctions pures, hors antenne : l'heure estimée et l'historique sont fournis par l'appelant.
/// </summary>
public static class PlaylistSuggester
{
    /// <summary>Nombre de propositions par défaut pour un remplacement.</summary>
    public const int DefaultCount = 10;

    /// <summary>Nombre maximal de titres proposés pour combler un manque.</summary>
    public const int MaxGapTitles = 3;

    /// <summary>
    /// Titres de la catégorie visée (sous-catégories comprises) classés : d'abord ceux qui respectent toutes les règles, puis
    /// la plus petite différence de durée, puis le moins récemment diffusé. Le titre remplacé et ses autres versions sont
    /// exclus. L'historique compte avant et après <paramref name="at"/> : les autres lignes du conducteur aussi. Sans durée
    /// visée (<paramref name="target"/> nul, ligne « à choisir »), seuls les règles et l'ancienneté de diffusion classent.
    /// </summary>
    public static IReadOnlyList<PlaylistSuggestion> Suggest(IReadOnlyList<PlaylistCandidate> candidates, long category,
        IReadOnlyDictionary<long, long?> categoryParents, TimeSpan? target, string? replacedTitleKey,
        IReadOnlyList<PlaylistPlay> history, PlaylistRules rules, DateTimeOffset at, int count = DefaultCount)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (!rules.IsValid)
            throw new ArgumentException("Invalid playlist rules.", nameof(rules));

        var plays = new History(history);
        return [.. candidates
            .Where(c => c.TitleKey != replacedTitleKey && PlaylistGenerator.IsWithin(c.CategoryId, category, categoryParents))
            .Select(c => new PlaylistSuggestion(c, target is { } wanted ? c.Duration - wanted : TimeSpan.Zero,
                plays.Breaks(c, rules, at)))
            .OrderBy(s => s.Breaks)
            .ThenBy(s => s.Difference.Duration())
            .ThenBy(s => plays.Last(s.Candidate.TitleKey))
            .ThenBy(s => s.Candidate.MediaId)
            .Take(count)];
    }

    /// <summary>
    /// Un à <see cref="MaxGapTitles"/> titres de la catégorie visée dont la durée totale tombe au plus près de
    /// <paramref name="gap"/>. <paramref name="overlap"/> est le temps perdu à chaque enchaînement (fondu) : un titre ajouté
    /// n'allonge le conducteur que de sa durée moins ce temps. Une solution dans <paramref name="tolerance"/> qui respecte les
    /// règles passe avant une solution plus juste qui les enfreint. Vide si la catégorie n'a aucun titre.
    /// </summary>
    public static IReadOnlyList<PlaylistSuggestion> FillGap(IReadOnlyList<PlaylistCandidate> candidates, long category,
        IReadOnlyDictionary<long, long?> categoryParents, TimeSpan gap, TimeSpan overlap, TimeSpan tolerance,
        IReadOnlyList<PlaylistPlay> history, PlaylistRules rules, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (!rules.IsValid)
            throw new ArgumentException("Invalid playlist rules.", nameof(rules));
        if (gap <= TimeSpan.Zero)
            return [];

        var plays = new History(history);
        var pool = candidates.Where(c => PlaylistGenerator.IsWithin(c.CategoryId, category, categoryParents))
            .Select(c => new PlaylistSuggestion(c, c.Duration - gap, plays.Breaks(c, rules, at)))
            .OrderBy(s => plays.Last(s.Candidate.TitleKey)).ThenBy(s => s.Candidate.MediaId)
            .ToList();
        (List<PlaylistSuggestion> Titles, TimeSpan Residual)? best = null;
        foreach (var level in new[] { PlaylistRelaxation.None, PlaylistRelaxation.ArtistSeparation, PlaylistRelaxation.TitleRest })
        {
            var allowed = pool.Where(s => s.Breaks <= level).ToList();
            if (allowed.Count == 0)
                continue;
            var found = Combine(allowed, gap, overlap, tolerance);
            if (found.Residual.Duration() <= tolerance)
                return found.Titles;
            if (best is not { } current || found.Residual.Duration() < current.Residual.Duration())
                best = found;
        }
        return best?.Titles ?? [];
    }

    /// <summary>Le meilleur d'un titre seul, d'une paire, ou du plus long suivi d'une paire.</summary>
    private static (List<PlaylistSuggestion> Titles, TimeSpan Residual) Combine(List<PlaylistSuggestion> pool, TimeSpan gap,
        TimeSpan overlap, TimeSpan tolerance)
    {
        TimeSpan Gain(PlaylistSuggestion s) => s.Candidate.Duration > overlap ? s.Candidate.Duration - overlap : TimeSpan.Zero;
        var sorted = pool.OrderBy(Gain).ToList();
        var gains = sorted.Select(s => Gain(s).Ticks).ToArray();

        var best = Single(gap, []);
        if (best.Residual.Duration() <= tolerance)
            return best;
        var pair = Pair(gap, []);
        if (pair is { } two && two.Residual.Duration() < best.Residual.Duration())
            best = two;
        if (best.Residual.Duration() <= tolerance)
            return best;

        // Trois titres : le plus long qui laisse de la place, puis la meilleure paire sur le reste.
        var first = sorted.LastOrDefault(s => Gain(s) < gap);
        if (first is not null && Pair(gap - Gain(first), [first]) is { } rest)
        {
            var three = (Titles: (List<PlaylistSuggestion>)[first, .. rest.Titles], rest.Residual);
            if (three.Residual.Duration() < best.Residual.Duration())
                best = three;
        }
        return best;

        (List<PlaylistSuggestion> Titles, TimeSpan Residual) Single(TimeSpan target, List<PlaylistSuggestion> taken)
        {
            var chosen = Closest(target, taken) ?? sorted[0];
            return ([chosen], target - Gain(chosen));
        }

        (List<PlaylistSuggestion> Titles, TimeSpan Residual)? Pair(TimeSpan target, List<PlaylistSuggestion> taken)
        {
            (List<PlaylistSuggestion> Titles, TimeSpan Residual)? found = null;
            foreach (var a in sorted)
            {
                if (Gain(a) >= target || !Compatible(a, taken))
                    continue;
                if (Closest(target - Gain(a), [.. taken, a]) is not { } b)
                    continue;
                var residual = target - Gain(a) - Gain(b);
                if (found is not { } current || residual.Duration() < current.Residual.Duration())
                    found = ([a, b], residual);
            }
            return found;
        }

        // Recherche dichotomique du gain le plus proche, puis on s'écarte jusqu'à un titre compatible.
        PlaylistSuggestion? Closest(TimeSpan target, List<PlaylistSuggestion> taken)
        {
            int index = Array.BinarySearch(gains, target.Ticks);
            if (index < 0)
                index = ~index;
            for (int step = 0; step <= sorted.Count; step++)
            {
                PlaylistSuggestion? below = index - 1 - step >= 0 ? sorted[index - 1 - step] : null;
                PlaylistSuggestion? above = index + step < sorted.Count ? sorted[index + step] : null;
                if (below is null && above is null)
                    return null;
                bool belowOk = below is not null && Compatible(below, taken);
                bool aboveOk = above is not null && Compatible(above, taken);
                if (belowOk && aboveOk)
                    return (target - Gain(below!)).Duration() <= (Gain(above!) - target).Duration() ? below : above;
                if (belowOk)
                    return below;
                if (aboveOk)
                    return above;
            }
            return null;
        }
    }

    /// <summary>Deux titres ajoutés ensemble ne partagent ni l'œuvre ni l'artiste (artiste inconnu : jamais séparé).</summary>
    private static bool Compatible(PlaylistSuggestion candidate, List<PlaylistSuggestion> taken) =>
        taken.TrueForAll(t => t.Candidate.TitleKey != candidate.Candidate.TitleKey &&
            (candidate.Candidate.ArtistKey.Length == 0 || t.Candidate.ArtistKey != candidate.Candidate.ArtistKey));

    /// <summary>Diffusions passées et prévues, par titre et par artiste.</summary>
    private sealed class History
    {
        private readonly Dictionary<string, List<DateTimeOffset>> titles = [];
        private readonly Dictionary<string, List<DateTimeOffset>> artists = [];

        public History(IReadOnlyList<PlaylistPlay> plays)
        {
            foreach (var play in plays)
            {
                if (play.TitleKey is { } title)
                    Add(titles, title, play.At);
                if (play.ArtistKey.Length > 0)
                    Add(artists, play.ArtistKey, play.At);
            }
        }

        /// <summary>Dernière diffusion connue d'un titre, la plus ancienne date possible s'il n'est jamais passé.</summary>
        public DateTimeOffset Last(string titleKey) =>
            titles.TryGetValue(titleKey, out var times) ? times.Max() : DateTimeOffset.MinValue;

        /// <summary>La règle la plus forte enfreinte à <paramref name="at"/>, dans un sens ou dans l'autre.</summary>
        public PlaylistRelaxation Breaks(PlaylistCandidate candidate, PlaylistRules rules, DateTimeOffset at)
        {
            if (Near(titles, candidate.TitleKey, at, rules.TitleRest))
                return PlaylistRelaxation.TitleRest;
            if (candidate.ArtistKey.Length > 0 && Near(artists, candidate.ArtistKey, at, rules.ArtistSeparation))
                return PlaylistRelaxation.ArtistSeparation;
            return PlaylistRelaxation.None;
        }

        private static bool Near(Dictionary<string, List<DateTimeOffset>> plays, string key, DateTimeOffset at, TimeSpan window) =>
            plays.TryGetValue(key, out var times) && times.Exists(time => (at - time).Duration() < window);

        private static void Add(Dictionary<string, List<DateTimeOffset>> plays, string key, DateTimeOffset at)
        {
            if (!plays.TryGetValue(key, out var times))
                plays[key] = times = [];
            times.Add(at);
        }
    }
}
