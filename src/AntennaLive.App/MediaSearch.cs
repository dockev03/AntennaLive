using System.Globalization;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Qualité d'une réponse à la recherche : exacte, approchée (MED-26) ou aucune.</summary>
public enum SearchMatch { None, Fuzzy, Exact }

/// <summary>Règle de recherche de la médiathèque, partagée avec le sélecteur du cartoucheur (CAR-02).</summary>
internal static class MediaSearch
{
    public static string[] Words(string search) =>
        search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Vrai pour une réponse exacte ou approchée.</summary>
    public static bool Matches(string title, string? artist, string categoryName, long? year, string[] words, IReadOnlyList<string>? tags = null) =>
        Match(title, artist, categoryName, year, words, tags) != SearchMatch.None;

    /// <summary>
    /// Chaque mot doit se retrouver dans le titre, l'artiste, la catégorie ou une étiquette, ou ouvrir l'année. Un mot
    /// qui n'y est pas à l'identique y est cherché à quelques fautes près (MED-26) ; la réponse est alors approchée.
    /// </summary>
    public static SearchMatch Match(string title, string? artist, string categoryName, long? year, string[] words, IReadOnlyList<string>? tags = null)
    {
        string yearText = year?.ToString(CultureInfo.InvariantCulture) ?? "";
        var result = SearchMatch.Exact;
        string[]? tokens = null;
        foreach (string word in words)
        {
            if (Contains(title, word) || Contains(artist, word) || Contains(categoryName, word) ||
                yearText.StartsWith(word, StringComparison.Ordinal) || tags?.Any(tag => Contains(tag, word)) == true)
                continue;
            string normalized = MediaIdentity.Normalize(word);
            if (FuzzyText.MaxEdits(normalized.Length) == 0)
                return SearchMatch.None;
            tokens ??= [.. FuzzyText.Tokens(title), .. FuzzyText.Tokens(artist), .. FuzzyText.Tokens(categoryName),
                .. (tags ?? []).SelectMany(FuzzyText.Tokens)];
            if (normalized.Length == 0 || !FuzzyText.ResemblesAny(normalized, tokens))
                return SearchMatch.None;
            result = SearchMatch.Fuzzy;
        }
        return result;
    }

    private static bool Contains(string? value, string word) => value is not null &&
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, word,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
