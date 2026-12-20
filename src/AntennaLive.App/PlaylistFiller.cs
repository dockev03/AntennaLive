using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;

namespace AntennaLive.App;

/// <summary>Titres possibles, médias correspondants et historique de diffusion, prêts pour le choix ou les propositions.</summary>
internal sealed record PlaylistPool(IReadOnlyList<PlaylistCandidate> Candidates, IReadOnlyDictionary<long, MediaItem> Media,
    IReadOnlyList<PlaylistPlay> History, IReadOnlyDictionary<long, long?> Parents, PlaylistRules Rules);

/// <summary>Un emplacement rempli par la génération automatique, avec le média choisi.</summary>
internal sealed record PlaylistChoice(PlaylistPick Pick, MediaItem? Media);

/// <summary>
/// Génération automatique (CON-22) : rassemble les titres candidats (valides à la date, fichier présent) et l'historique du
/// journal de diffusion, puis laisse <see cref="PlaylistGenerator"/> choisir. Hors antenne : lectures en base et contrôle des
/// fichiers hors du thread de l'interface, rien n'est envoyé aux lecteurs.
/// </summary>
internal sealed class PlaylistFiller(MediaRepository media, AsRunRepository? asRun, SettingRepository settings, IClock clock,
    Random? random = null)
{
    internal const string RulesKey = "playlist.rules.v1";

    private sealed record StoredRules(int TitleRestMinutes, int ArtistSeparationMinutes);

    /// <summary>Règles enregistrées ; les valeurs par défaut si rien n'est enregistré ou si le réglage est illisible.</summary>
    public async Task<PlaylistRules> LoadRulesAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(RulesKey, token).ConfigureAwait(false);
        if (json is null)
            return PlaylistRules.Default;
        try
        {
            var stored = JsonSerializer.Deserialize<StoredRules>(json);
            var rules = stored is null ? null
                : new PlaylistRules(TimeSpan.FromMinutes(stored.TitleRestMinutes), TimeSpan.FromMinutes(stored.ArtistSeparationMinutes));
            return rules is { IsValid: true } ? rules : PlaylistRules.Default;
        }
        catch (JsonException)
        {
            return PlaylistRules.Default;
        }
    }

    public Task SaveRulesAsync(PlaylistRules rules, CancellationToken token)
    {
        if (!rules.IsValid)
            throw new ArgumentException("Invalid playlist rules.", nameof(rules));
        return settings.SetAsync(RulesKey, JsonSerializer.Serialize(
            new StoredRules((int)rules.TitleRest.TotalMinutes, (int)rules.ArtistSeparation.TotalMinutes)), token);
    }

    /// <summary>Un choix par emplacement musical de l'horloge, dans l'ordre ; le conducteur démarre à l'heure actuelle.</summary>
    public async Task<IReadOnlyList<PlaylistChoice>> FillAsync(ClockTemplate template, IReadOnlyList<Category> categories,
        DateOnly airDate, CancellationToken token)
    {
        var rules = await LoadRulesAsync(token).ConfigureAwait(false);
        var start = clock.Now;
        var targets = template.Slots.Where(s => s.IsPlaceholder && s.CategoryId is not null)
            .Select(s => s.CategoryId!.Value).Distinct().ToList();
        var pool = await LoadPoolAsync(targets, categories, airDate, start - rules.Lookback, start, rules, token).ConfigureAwait(false);

        var picks = PlaylistGenerator.Generate(template, pool.Candidates, pool.Parents, pool.History, rules, start,
            random ?? Random.Shared);
        return [.. picks.Select(pick => new PlaylistChoice(pick,
            pick.Candidate is { } chosen ? pool.Media[chosen.MediaId] : null))];
    }

    /// <summary>
    /// Titres possibles pour les catégories visées (sous-catégories comprises) : valides à <paramref name="airDate"/>, de durée
    /// connue, fichier présent (contrôlé hors du thread de l'interface). Historique : le journal de diffusion entre
    /// <paramref name="historyFrom"/> et <paramref name="historyTo"/>. Sert à la génération (CON-22), au remplacement rapide
    /// (CON-25) et à l'ajustement à l'heure fixe (CON-23).
    /// </summary>
    public async Task<PlaylistPool> LoadPoolAsync(IReadOnlyCollection<long> targets, IReadOnlyList<Category> categories,
        DateOnly airDate, DateTimeOffset historyFrom, DateTimeOffset historyTo, PlaylistRules rules, CancellationToken token)
    {
        Dictionary<long, long?> parents = categories.ToDictionary(c => c.Id, c => c.ParentId);
        var library = await media.ListAsync(token).ConfigureAwait(false);
        var eligible = library.Where(item => item.CategoryId is { } category && item.DurationTicks > 0 &&
            IsValidOn(item.Validity, airDate) && targets.Any(target => PlaylistGenerator.IsWithin(category, target, parents))).ToList();
        var missing = await MediaFileAvailability.CheckAsync(eligible, token).ConfigureAwait(false);
        var byId = eligible.Where(item => !missing.ContainsKey(item.Id)).ToDictionary(item => item.Id);
        var candidates = byId.Values.Select(Candidate).ToList();

        var works = library.ToDictionary(item => item.Id, item => PlaylistGenerator.TitleKey(item.Id, item.WorkId));
        var played = asRun is null ? []
            : await asRun.ReadAsync(historyFrom, historyTo.AddSeconds(1), token).ConfigureAwait(false);
        var history = played.Select(entry => new PlaylistPlay(
            entry.MediaId is { } id && works.TryGetValue(id, out var key) ? key : null,
            PlaylistGenerator.ArtistKey(entry.Artist), entry.StartedUtc)).ToList();
        return new(candidates, byId, history, parents, rules);
    }

    /// <summary>Ce que la génération et les propositions savent d'un média.</summary>
    internal static PlaylistCandidate Candidate(MediaItem item) => new(item.Id, item.CategoryId ?? 0,
        PlaylistGenerator.TitleKey(item.Id, item.WorkId), PlaylistGenerator.ArtistKey(item.Artist), PlayableDuration(item));

    /// <summary>Durée utile, repères de lecture appliqués : celle que le conducteur affichera.</summary>
    internal static TimeSpan PlayableDuration(MediaItem item)
    {
        var (start, end) = RundownTiming.PlaybackRange(item.Duration, item.PlayMarkers);
        return end > start ? end - start : item.Duration;
    }

    /// <summary>Validité au jour près, bornes comprises (MED-13).</summary>
    internal static bool IsValidOn(MediaValidity validity, DateOnly day) =>
        (validity.From is not { } from || from <= day) && (validity.To is not { } to || day <= to);
}
