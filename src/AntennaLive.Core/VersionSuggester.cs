namespace AntennaLive.Core;

public sealed record VersionCandidate(long Id, string? Artist, string Title, long? WorkId);

public sealed record VersionSuggestion(IReadOnlyList<long> Ids, string BaseTitle);

/// <summary>Propose les titres à regrouper comme versions d'une même œuvre (MED-27).</summary>
public static class VersionSuggester
{
    /// <summary>
    /// Même artiste et même titre une fois la mention de version retirée, avec au moins deux titres complets différents
    /// (deux copies identiques sont des doublons) et sans que tous soient déjà regroupés.
    /// </summary>
    public static IReadOnlyList<VersionSuggestion> Suggest(IReadOnlyList<VersionCandidate> items) =>
        items.Where(item => MediaIdentity.WorkKey(item.Artist, item.Title) is not null)
            .GroupBy(item => MediaIdentity.WorkKey(item.Artist, item.Title)!)
            .Where(group => group.Select(item => MediaIdentity.Normalize(item.Title)).Distinct().Count() > 1 &&
                !(group.All(item => item.WorkId is not null) && group.Select(item => item.WorkId).Distinct().Count() == 1))
            .Select(group => new VersionSuggestion(group.Select(item => item.Id).Order().ToArray(),
                MediaIdentity.SplitVersion(group.First().Title).BaseTitle))
            .OrderBy(suggestion => suggestion.Ids[0]).ToArray();
}
