using System.Globalization;

namespace AntennaLive.App;

/// <summary>Règle de recherche de la médiathèque, partagée avec le sélecteur du cartoucheur (CAR-02).</summary>
internal static class MediaSearch
{
    public static string[] Words(string search) =>
        search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Chaque mot doit se retrouver dans le titre, l'artiste ou la catégorie, ou ouvrir l'année.</summary>
    public static bool Matches(string title, string? artist, string categoryName, long? year, string[] words, IReadOnlyList<string>? tags = null)
    {
        string yearText = year?.ToString(CultureInfo.InvariantCulture) ?? "";
        return words.All(word => Contains(title, word) || Contains(artist, word) ||
            Contains(categoryName, word) || yearText.StartsWith(word, StringComparison.Ordinal) ||
            tags?.Any(tag => Contains(tag, word)) == true);
    }

    private static bool Contains(string? value, string word) => value is not null &&
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, word,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
