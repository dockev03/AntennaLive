using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public enum MediaCsvFinding
{
    /// <summary>Le fichier n'a ni colonne <c>path</c> ni colonne <c>id</c> : rien ne peut être associé.</summary>
    NoKeyColumn,
    /// <summary>Ni chemin ni identifiant sur la ligne.</summary>
    MissingKey,
    UnknownMedia,
    /// <summary>Le même média apparaît déjà plus haut : la première ligne gagne.</summary>
    DuplicateRow,
    InvalidYear,
    InvalidBpm,
    InvalidIsrc,
    UnknownCategory,
    AmbiguousCategory
}

/// <summary>Un point à signaler d'un CSV. <paramref name="IsWarning"/> : seul un champ est ignoré, le reste de la ligne s'applique.</summary>
public sealed record MediaCsvIssue(int Row, string Reference, MediaCsvFinding Finding, bool IsWarning, string? Detail = null);

public sealed record MediaCsvPlan(IReadOnlyList<MediaCsvUpdate> Updates, int Unchanged, int Ignored,
    IReadOnlyList<MediaCsvIssue> Issues)
{
    public static MediaCsvPlan Empty { get; } = new([], 0, 0, []);
}

/// <summary>
/// Compare un CSV à la médiathèque (MED-24) et dresse la liste des changements, sans rien écrire. Association par
/// chemin (sans tenir compte de la casse) ; l'identifiant ne sert que si la cellule de chemin est vide, pour ne jamais
/// appliquer le CSV d'une autre médiathèque sur des identifiants qui se ressemblent.
/// </summary>
public static class MediaCsvPlanner
{
    public static MediaCsvPlan Plan(MediaCsvTable table, IReadOnlyList<MediaItem> items, IReadOnlyList<Category> categories)
    {
        if (table.Lines.Count == 0)
            return MediaCsvPlan.Empty;
        if (!table.Header.Contains(MediaCsv.PathColumn) && !table.Header.Contains(MediaCsv.IdColumn))
            return new MediaCsvPlan([], 0, table.Lines.Count, [new(1, "", MediaCsvFinding.NoKeyColumn, false)]);

        var byPath = new Dictionary<string, MediaItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
            byPath.TryAdd(item.Path, item);
        var byId = items.ToDictionary(item => item.Id);
        var seen = new HashSet<long>();
        var updates = new List<MediaCsvUpdate>();
        var issues = new List<MediaCsvIssue>();
        int unchanged = 0, ignored = 0;

        foreach (var line in table.Lines)
        {
            string path = line.Cell(MediaCsv.PathColumn), id = line.Cell(MediaCsv.IdColumn);
            string reference = path.Length > 0 ? path : id;
            if (reference.Length == 0)
            {
                issues.Add(new(line.Number, "", MediaCsvFinding.MissingKey, false));
                ignored++;
                continue;
            }

            var item = path.Length > 0
                ? Resolve(path)
                : long.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long number)
                    ? byId.GetValueOrDefault(number) : null;
            if (item is null)
            {
                issues.Add(new(line.Number, reference, MediaCsvFinding.UnknownMedia, false));
                ignored++;
                continue;
            }
            if (!seen.Add(item.Id))
            {
                issues.Add(new(line.Number, reference, MediaCsvFinding.DuplicateRow, false));
                ignored++;
                continue;
            }

            var update = Compare(line, item, categories, reference, issues);
            if (update.HasChanges)
                updates.Add(update);
            else
                unchanged++;
        }
        return new MediaCsvPlan(updates, unchanged, ignored, issues);

        MediaItem? Resolve(string path)
        {
            if (byPath.TryGetValue(path, out var found))
                return found;
            try
            {
                return byPath.GetValueOrDefault(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }
    }

    private static MediaCsvUpdate Compare(MediaCsvLine line, MediaItem item, IReadOnlyList<Category> categories,
        string reference, List<MediaCsvIssue> issues)
    {
        var update = new MediaCsvUpdate(item.Id)
        {
            Title = Changed(line.Cell("title"), item.Title),
            Artist = Changed(line.Cell("artist"), item.Artist),
            Album = Changed(line.Cell("album"), item.Album),
            AlbumArtist = Changed(line.Cell("album_artist"), item.AlbumArtist),
            Composer = Changed(line.Cell("composer"), item.Composer),
            Genre = Changed(line.Cell("genre"), item.Genre),
            Label = Changed(line.Cell("label"), item.Label)
        };

        if (line.Cell("year") is { Length: > 0 } year)
        {
            if (int.TryParse(year, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) &&
                value is > 0 and <= 9999)
                update = update with { Year = value == item.Year ? null : value };
            else
                Warn(MediaCsvFinding.InvalidYear, year);
        }

        if (line.Cell("bpm") is { Length: > 0 } bpm)
        {
            if (int.TryParse(bpm, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) &&
                value is > 0 and <= 999)
                update = update with { Bpm = value == item.BpmValue.Value ? null : value };
            else
                Warn(MediaCsvFinding.InvalidBpm, bpm);
        }

        if (line.Cell("isrc") is { Length: > 0 } isrc)
        {
            if (Isrc.Normalize(isrc) is { } normalized)
                update = update with { Isrc = normalized == item.Isrc ? null : normalized };
            else
                Warn(MediaCsvFinding.InvalidIsrc, isrc);
        }

        if (line.Cell("category") is { Length: > 0 } category)
        {
            var matches = MatchCategory(category, categories);
            if (matches.Count == 1)
                update = update with { CategoryId = matches[0].Id == item.CategoryId ? null : matches[0].Id };
            else
                Warn(matches.Count == 0 ? MediaCsvFinding.UnknownCategory : MediaCsvFinding.AmbiguousCategory, category);
        }

        if (line.Cell("tags") is { Length: > 0 } tags)
        {
            var names = tags.Split(MediaCsv.TagSeparator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .DistinctBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (names.Length > 0 &&
                !names.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(item.Tags))
                update = update with { Tags = names };
        }
        return update;

        void Warn(MediaCsvFinding finding, string detail) =>
            issues.Add(new(line.Number, reference, finding, true, detail));
    }

    // Une cellule vide laisse la valeur actuelle ; une valeur identique n'est pas un changement.
    private static string? Changed(string cell, string? current) =>
        cell.Length == 0 || string.Equals(cell, current, StringComparison.Ordinal) ? null : cell;

    /// <summary>Catégories nommées ainsi : chemin complet « Parent > Enfant », sinon nom seul s'il est sans ambiguïté.</summary>
    public static IReadOnlyList<Category> MatchCategory(string text, IReadOnlyList<Category> categories)
    {
        var byId = categories.ToDictionary(category => category.Id);
        var exact = categories.Where(category => string.Equals(PathOf(category, byId), text, StringComparison.OrdinalIgnoreCase)).ToArray();
        return exact.Length > 0 ? exact
            : [.. categories.Where(category => string.Equals(category.Name, text, StringComparison.OrdinalIgnoreCase))];
    }

    public static string? PathOf(long? categoryId, IReadOnlyList<Category> categories)
    {
        var byId = categories.ToDictionary(category => category.Id);
        return categoryId is long id && byId.TryGetValue(id, out var category) ? PathOf(category, byId) : null;
    }

    private static string PathOf(Category category, Dictionary<long, Category> byId) =>
        category.ParentId is long parent && byId.TryGetValue(parent, out var up)
            ? up.Name + MediaCsv.CategorySeparator + category.Name
            : category.Name;
}
