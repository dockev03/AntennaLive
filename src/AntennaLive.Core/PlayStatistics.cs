namespace AntennaLive.Core;

/// <summary>Une diffusion du journal d'un titre lié à la médiathèque (STA-01, STA-02).</summary>
public sealed record PlayedTrack(string Title, string? Artist, bool French);

/// <summary>Une ligne de classement ; <paramref name="Artist"/> est nul dans le classement des artistes.</summary>
public sealed record PlayRank(int Rank, string Name, string? Artist, int Count);

public sealed record PlayReport(int Total, int French, IReadOnlyList<PlayRank> Titles, IReadOnlyList<PlayRank> Artists)
{
    public double FrenchPercent => Total == 0 ? 0 : 100.0 * French / Total;
}

/// <summary>
/// Classements des titres et des artistes et part francophone (STA-01, STA-02), en nombre de diffusions. Les graphies
/// sont regroupées comme pour les doublons (casse, accents, ponctuation) ; les featurings ne sont pas découpés.
/// </summary>
public static class PlayStatistics
{
    public const int DefaultTop = 50;

    /// <param name="plays">Dans l'ordre chronologique : la graphie affichée est la plus récente.</param>
    public static PlayReport Compute(IReadOnlyList<PlayedTrack> plays, int top = DefaultTop)
    {
        var titles = plays
            .GroupBy(play => (Key(play.Artist), Key(play.Title)))
            .Select(group => (group.Last().Title, group.Last().Artist, Count: group.Count()));
        var artists = plays
            .Where(play => !string.IsNullOrWhiteSpace(play.Artist))
            .GroupBy(play => Key(play.Artist))
            .Select(group => (Title: group.Last().Artist!, Artist: (string?)null, Count: group.Count()));
        return new(plays.Count, plays.Count(play => play.French), Rank(titles, top), Rank(artists, top));
    }

    // Un nom fait uniquement de ponctuation (« !!! ») n'a rien à normaliser : il se compare tel quel.
    private static string Key(string? text) =>
        MediaIdentity.Normalize(text) is { Length: > 0 } key ? key : text?.Trim() ?? "";

    private static PlayRank[] Rank(IEnumerable<(string Name, string? Artist, int Count)> groups, int top) =>
        [.. groups
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(group => group.Artist, StringComparer.CurrentCultureIgnoreCase)
            .Take(top)
            .Select((group, index) => new PlayRank(index + 1, group.Name, group.Artist, group.Count))];
}
