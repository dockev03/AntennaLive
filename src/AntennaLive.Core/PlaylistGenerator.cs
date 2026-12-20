namespace AntennaLive.Core;

/// <summary>Règles de la génération automatique (CON-22), réglées en mode Admin.</summary>
/// <param name="TitleRest">Délai minimal avant qu'un titre (ou une autre version de la même œuvre) repasse.</param>
/// <param name="ArtistSeparation">Délai minimal entre deux titres du même artiste, pour les emplacements Titre.</param>
public sealed record PlaylistRules(TimeSpan TitleRest, TimeSpan ArtistSeparation)
{
    public static readonly TimeSpan MaxTitleRest = TimeSpan.FromHours(72);
    public static readonly TimeSpan MaxArtistSeparation = TimeSpan.FromHours(24);
    public static readonly PlaylistRules Default = new(TimeSpan.FromHours(4), TimeSpan.FromMinutes(60));

    public bool IsValid =>
        TitleRest >= TimeSpan.Zero && TitleRest <= MaxTitleRest &&
        ArtistSeparation >= TimeSpan.Zero && ArtistSeparation <= MaxArtistSeparation;

    /// <summary>Profondeur d'historique utile : au-delà, aucune règle ne s'applique.</summary>
    public TimeSpan Lookback => TitleRest > ArtistSeparation ? TitleRest : ArtistSeparation;
}

/// <summary>Un média que la génération peut choisir : déjà filtré (valide à la date, fichier présent) par l'appelant.</summary>
/// <param name="TitleKey">Identité de rotation : l'œuvre si le média en a une, sinon le média (<see cref="PlaylistGenerator.TitleKey"/>).</param>
/// <param name="ArtistKey">Artiste normalisé ; vide si inconnu, et alors jamais séparé.</param>
/// <param name="Duration">Durée utile (repères de lecture appliqués).</param>
public sealed record PlaylistCandidate(long MediaId, long CategoryId, string TitleKey, string ArtistKey, TimeSpan Duration);

/// <summary>Une diffusion passée, relue dans le journal de diffusion.</summary>
public sealed record PlaylistPlay(string? TitleKey, string ArtistKey, DateTimeOffset At);

/// <summary>Règle levée pour remplir un emplacement, faute de titre qui les respecte toutes.</summary>
public enum PlaylistRelaxation
{
    None,
    ArtistSeparation,
    TitleRest
}

/// <summary>Pourquoi un emplacement reste « à choisir ».</summary>
public enum PlaylistGap
{
    NoCategory,
    NoMedia
}

/// <summary>Résultat d'un emplacement : un titre choisi, ou la raison pour laquelle il reste vide.</summary>
public sealed record PlaylistPick(int SlotIndex, PlaylistCandidate? Candidate, PlaylistRelaxation Relaxation, PlaylistGap? Gap)
{
    public bool IsFilled => Candidate is not null;
}

/// <summary>
/// Remplit les emplacements musicaux d'une horloge (CON-22) : catégorie visée (sous-catégories comprises), titre le moins
/// récemment diffusé, repos minimal d'un titre, séparation des artistes. Fonctions pures, hors antenne : l'heure de départ
/// et le hasard sont fournis par l'appelant.
/// </summary>
public static class PlaylistGenerator
{
    /// <summary>Écart de durée en dessous duquel deux titres jamais diffusés sont jugés équivalents et tirés au hasard.</summary>
    public static readonly TimeSpan DurationStep = TimeSpan.FromSeconds(30);

    /// <summary>Identité de rotation : les versions d'une même œuvre (MED-27) partagent la leur.</summary>
    public static string TitleKey(long mediaId, long? workId) => workId is { } work ? $"w{work}" : $"m{mediaId}";

    public static string ArtistKey(string? artist) => MediaIdentity.Normalize(artist);

    /// <summary>
    /// Un choix par emplacement musical (<see cref="ClockSlot.IsPlaceholder"/>), dans l'ordre de l'horloge. L'heure estimée
    /// d'un emplacement est <paramref name="start"/> plus la durée des lignes qui le précèdent (titre choisi, ou durée prévue).
    /// </summary>
    public static IReadOnlyList<PlaylistPick> Generate(ClockTemplate template, IReadOnlyList<PlaylistCandidate> candidates,
        IReadOnlyDictionary<long, long?> categoryParents, IReadOnlyList<PlaylistPlay> history, PlaylistRules rules,
        DateTimeOffset start, Random random)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(random);
        if (!rules.IsValid)
            throw new ArgumentException("Invalid playlist rules.", nameof(rules));

        Dictionary<string, DateTimeOffset> titlePlayed = [];
        Dictionary<string, DateTimeOffset> artistPlayed = [];
        foreach (var play in history.Where(play => play.At <= start))
            Remember(play.TitleKey, play.ArtistKey, play.At, titlePlayed, artistPlayed);

        List<PlaylistPick> picks = [];
        var at = start;
        for (int index = 0; index < template.Slots.Count; index++)
        {
            var slot = template.Slots[index];
            if (!slot.IsPlaceholder)
            {
                at += slot.Kind == ClockSlotKind.Chronicle ? slot.Duration : TimeSpan.Zero;
                continue;
            }
            var pick = Choose(index, slot, candidates, categoryParents, titlePlayed, artistPlayed, rules, at, random);
            picks.Add(pick);
            if (pick.Candidate is { } chosen)
            {
                Remember(chosen.TitleKey, chosen.ArtistKey, at, titlePlayed, artistPlayed);
                at += chosen.Duration;
            }
            else
            {
                at += slot.Duration;
            }
        }
        return picks;
    }

    /// <summary>Vrai si <paramref name="categoryId"/> est <paramref name="target"/> ou l'une de ses sous-catégories.</summary>
    public static bool IsWithin(long categoryId, long target, IReadOnlyDictionary<long, long?> parents)
    {
        long? current = categoryId;
        for (int depth = 0; current is { } id && depth <= parents.Count; depth++) // la borne protège d'un cycle
        {
            if (id == target)
                return true;
            current = parents.TryGetValue(id, out var parent) ? parent : null;
        }
        return false;
    }

    private static PlaylistPick Choose(int index, ClockSlot slot, IReadOnlyList<PlaylistCandidate> candidates,
        IReadOnlyDictionary<long, long?> parents, Dictionary<string, DateTimeOffset> titlePlayed,
        Dictionary<string, DateTimeOffset> artistPlayed, PlaylistRules rules, DateTimeOffset at, Random random)
    {
        if (slot.CategoryId is not { } target)
            return new(index, null, PlaylistRelaxation.None, PlaylistGap.NoCategory);
        var pool = candidates.Where(c => IsWithin(c.CategoryId, target, parents)).ToList();
        if (pool.Count == 0)
            return new(index, null, PlaylistRelaxation.None, PlaylistGap.NoMedia);

        bool separateArtists = slot.Kind == ClockSlotKind.Track;
        bool Rested(PlaylistCandidate c) => !titlePlayed.TryGetValue(c.TitleKey, out var last) || at - last >= rules.TitleRest;
        bool Separated(PlaylistCandidate c) => !separateArtists || c.ArtistKey.Length == 0 ||
            !artistPlayed.TryGetValue(c.ArtistKey, out var last) || at - last >= rules.ArtistSeparation;

        var strict = pool.Where(c => Rested(c) && Separated(c)).ToList();
        if (strict.Count > 0)
            return new(index, Best(strict, slot, titlePlayed, random), PlaylistRelaxation.None, null);
        var rested = pool.Where(Rested).ToList();
        if (rested.Count > 0)
            return new(index, Best(rested, slot, titlePlayed, random), PlaylistRelaxation.ArtistSeparation, null);
        return new(index, Best(pool, slot, titlePlayed, random), PlaylistRelaxation.TitleRest, null);
    }

    /// <summary>Le moins récemment diffusé ; à égalité, la durée la plus proche de l'emplacement, puis le hasard.</summary>
    private static PlaylistCandidate Best(List<PlaylistCandidate> pool, ClockSlot slot,
        Dictionary<string, DateTimeOffset> titlePlayed, Random random)
    {
        long DurationRank(PlaylistCandidate c) =>
            slot.Duration > TimeSpan.Zero ? (c.Duration - slot.Duration).Duration().Ticks / DurationStep.Ticks : 0;
        var ranked = pool
            .Select(c => (Candidate: c, Last: titlePlayed.TryGetValue(c.TitleKey, out var last) ? last : DateTimeOffset.MinValue,
                Rank: DurationRank(c)))
            .OrderBy(x => x.Last).ThenBy(x => x.Rank).ThenBy(x => x.Candidate.MediaId)
            .ToList();
        var first = ranked[0];
        var ties = ranked.TakeWhile(x => x.Last == first.Last && x.Rank == first.Rank).ToList();
        return ties[random.Next(ties.Count)].Candidate;
    }

    private static void Remember(string? titleKey, string artistKey, DateTimeOffset at,
        Dictionary<string, DateTimeOffset> titlePlayed, Dictionary<string, DateTimeOffset> artistPlayed)
    {
        if (titleKey is not null && (!titlePlayed.TryGetValue(titleKey, out var title) || title < at))
            titlePlayed[titleKey] = at;
        if (artistKey.Length > 0 && (!artistPlayed.TryGetValue(artistKey, out var artist) || artist < at))
            artistPlayed[artistKey] = at;
    }
}
