using System.Globalization;
using System.Text;

namespace AntennaLive.Core;

/// <summary>Une ligne de données d'un CSV de médiathèque : son numéro (l'en-tête est la ligne 1) et ses cellules par colonne.</summary>
public sealed record MediaCsvLine(int Number, IReadOnlyDictionary<string, string> Cells)
{
    public string Cell(string column) => Cells.TryGetValue(column, out var value) ? value : "";
}

public sealed record MediaCsvTable(IReadOnlyList<string> Header, IReadOnlyList<MediaCsvLine> Lines);

/// <summary>
/// Lecture et écriture CSV de la médiathèque (MED-24), sans accès disque. Export : séparateur point-virgule et BOM UTF-8
/// pour Excel en français. Import : point-virgule ou virgule, guillemets RFC 4180, BOM toléré.
/// </summary>
public static class MediaCsv
{
    public const char ExportDelimiter = ';';
    public const char TagSeparator = '|';
    public const string CategorySeparator = " > ";

    public const string IdColumn = "id";
    public const string PathColumn = "path";

    public static readonly IReadOnlyList<string> Columns =
    [
        IdColumn, PathColumn, "title", "artist", "album", "album_artist", "composer", "year", "genre",
        "category", "tags", "bpm", "isrc", "label", "duration_s"
    ];

    /// <summary>Colonnes de métadonnées lues à l'import ; <c>id</c>, <c>path</c> et <c>duration_s</c> ne servent qu'à l'export.</summary>
    public static readonly IReadOnlyList<string> EditableColumns =
    [
        "title", "artist", "album", "album_artist", "composer", "year", "genre", "category", "tags", "bpm", "isrc", "label"
    ];

    /// <summary>Le CSV de ces médias ; <paramref name="categoryPath"/> donne le chemin « Parent > Enfant » d'une catégorie.</summary>
    public static string Write(IEnumerable<MediaItem> items, Func<long?, string?> categoryPath)
    {
        var text = new StringBuilder();
        text.Append(string.Join(ExportDelimiter, Columns)).Append("\r\n");
        foreach (var item in items)
        {
            text.Append(string.Join(ExportDelimiter,
                item.Id.ToString(CultureInfo.InvariantCulture),
                Quote(item.Path), Quote(item.Title), Quote(item.Artist), Quote(item.Album), Quote(item.AlbumArtist),
                Quote(item.Composer), item.Year?.ToString(CultureInfo.InvariantCulture), Quote(item.Genre),
                Quote(categoryPath(item.CategoryId)), Quote(string.Join(TagSeparator, item.Tags)),
                item.BpmValue.Value?.ToString(CultureInfo.InvariantCulture), Quote(item.Isrc is { } isrc ? Core.Isrc.Format(isrc) : null),
                Quote(item.Label), item.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)))
                .Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>Lit un CSV ; lève <see cref="FormatException"/> si un guillemet n'est pas refermé.</summary>
    public static MediaCsvTable Parse(string text)
    {
        if (text.StartsWith('\uFEFF'))
            text = text[1..];
        var records = Records(text, DetectDelimiter(text));
        if (records.Count == 0)
            return new MediaCsvTable([], []);

        var header = records[0].Fields.Select(name => name.Trim().ToLowerInvariant()).ToArray();
        var lines = new List<MediaCsvLine>();
        for (int row = 1; row < records.Count; row++)
        {
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int column = 0; column < header.Length && column < records[row].Fields.Count; column++)
                cells.TryAdd(header[column], Unguard(records[row].Fields[column]).Trim());
            lines.Add(new MediaCsvLine(records[row].Line, cells));
        }
        return new MediaCsvTable(header, lines);
    }

    private static char DetectDelimiter(string text)
    {
        int semicolons = 0, commas = 0;
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"')
                quoted = !quoted;
            else if (!quoted && c is '\r' or '\n')
                break;
            else if (!quoted && c == ';')
                semicolons++;
            else if (!quoted && c == ',')
                commas++;
        }
        return semicolons >= commas && semicolons > 0 ? ';' : commas > 0 ? ',' : ExportDelimiter;
    }

    private sealed record Record(int Line, List<string> Fields);

    // Chaque enregistrement porte le numéro de la ligne du fichier où il commence, lignes vides comprises.
    private static List<Record> Records(string text, char delimiter)
    {
        var records = new List<Record>();
        int line = 1, start = 1;
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, wasQuoted = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\n' || (c == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')))
                line++;
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                    quoted = false;
            }
            else if (c == '"' && field.Length == 0 && !wasQuoted)
                quoted = wasQuoted = true;
            else if (c == delimiter)
                EndField();
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                    line++;
                }
                EndRecord();
            }
            else
                field.Append(c);
        }
        if (quoted)
            throw new FormatException("Unterminated quoted field.");
        if (field.Length > 0 || wasQuoted || fields.Count > 0)
            EndRecord();
        return records;

        void EndField()
        {
            fields.Add(field.ToString());
            field.Clear();
            wasQuoted = false;
        }

        void EndRecord()
        {
            EndField();
            if (fields.Count > 1 || fields[0].Length > 0)
                records.Add(new Record(start, fields));
            fields = [];
            start = line;
        }
    }

    private static string Quote(string? value)
    {
        value ??= "";
        if (NeedsGuard(value))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    // Une cellule qui commence comme une formule serait exécutée par le tableur : on la préfixe d'une apostrophe.
    private static bool NeedsGuard(string value)
    {
        var trimmed = value.AsSpan().TrimStart();
        return (!trimmed.IsEmpty && trimmed[0] is '=' or '+' or '-' or '@') ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n');
    }

    private static string Unguard(string value) =>
        value.Length > 1 && value[0] == '\'' && NeedsGuard(value[1..]) ? value[1..] : value;
}
