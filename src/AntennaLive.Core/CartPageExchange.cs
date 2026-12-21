using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntennaLive.Core;

/// <summary>Identité portable d'un média d'une case (CW-14) : l'identifiant de base ne voyage pas d'une radio à l'autre.</summary>
public sealed record CartPageMedia(string Title, string? Artist, long DurationTicks, string? Isrc, string? Path);

/// <summary>Une case d'une page exportée, avec tous ses réglages (ADR-49, ADR-50, ADR-69).</summary>
public sealed record CartPageCell(int Row, int Column, CartPageMedia Media, CartButtonMode Mode, CartLane Lane,
    int ExclusiveGroup, double GainDb, string? Color, bool Ducks);

/// <summary>Contenu d'un fichier de page du cart wall (CW-14) : nom, grille et cases. Ni profil, ni droit, ni secret.</summary>
public sealed record CartPageFile(string Name, int Columns, int Rows, IReadOnlyList<CartPageCell> Cells);

/// <summary>Média de la base local, candidat au rapprochement d'une case importée.</summary>
public sealed record CartMediaCandidate(long Id, string Path, string Title, string? Artist, long DurationTicks, string? Isrc);

public enum CartPageFinding { NotFound, Ambiguous, OutsideGrid, InvalidSettings, DuplicateCell }

/// <summary>Case écartée à l'import : sa position (base zéro), le titre annoncé et la raison.</summary>
public sealed record CartPageIssue(int Row, int Column, string Title, CartPageFinding Finding);

/// <summary>Case rapprochée d'un média local, prête à être écrite.</summary>
public sealed record CartPageAssignment(int Row, int Column, long MediaId, CartButtonMode Mode, CartLane Lane,
    int ExclusiveGroup, double GainDb, string? Color, bool Ducks);

public sealed record CartPageImportPlan(string Name, CartGridLayout Layout, IReadOnlyList<CartPageAssignment> Assignments,
    IReadOnlyList<CartPageIssue> Issues);

/// <summary>Export et import d'une page du cart wall (CW-14), sans accès disque ni base.</summary>
public static class CartPageExchange
{
    public const string FormatName = "antennalive.cartpage";
    public const int CurrentVersion = 1;
    public const string Extension = ".alpage";

    /// <summary>Tolérance de durée pour départager deux médias de même identité.</summary>
    public static readonly TimeSpan DurationTolerance = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private sealed class Document
    {
        public string? Format { get; set; }
        public int Version { get; set; }
        public string? Name { get; set; }
        public int Columns { get; set; }
        public int Rows { get; set; }
        public List<CellDocument>? Cells { get; set; }
    }

    private sealed class CellDocument
    {
        public int Row { get; set; }
        public int Column { get; set; }
        public MediaDocument? Media { get; set; }
        public CartButtonMode Mode { get; set; }
        public CartLane Lane { get; set; }
        public int ExclusiveGroup { get; set; }
        public double GainDb { get; set; }
        public string? Color { get; set; }
        public bool Ducks { get; set; }
    }

    private sealed class MediaDocument
    {
        public string? Title { get; set; }
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? Isrc { get; set; }
        public string? Path { get; set; }
    }

    public static string Serialize(CartPageFile page) => JsonSerializer.Serialize(new Document
    {
        Format = FormatName,
        Version = CurrentVersion,
        Name = page.Name,
        Columns = page.Columns,
        Rows = page.Rows,
        Cells = [.. page.Cells.Select(cell => new CellDocument
        {
            Row = cell.Row, Column = cell.Column, Mode = cell.Mode, Lane = cell.Lane,
            ExclusiveGroup = cell.ExclusiveGroup, GainDb = cell.GainDb, Color = cell.Color, Ducks = cell.Ducks,
            Media = new MediaDocument
            {
                Title = cell.Media.Title, Artist = cell.Media.Artist, DurationTicks = cell.Media.DurationTicks,
                Isrc = cell.Media.Isrc, Path = cell.Media.Path
            }
        })]
    }, Options);

    /// <summary>Lit un fichier de page. <see cref="FormatException"/> s'il n'est pas lisible, d'une autre sorte ou d'une version plus récente.</summary>
    public static CartPageFile Parse(string json)
    {
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(json, Options);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new FormatException("Unreadable cart page file.", ex);
        }
        if (document is not { Format: FormatName })
            throw new FormatException("Not a cart page file.");
        if (document.Version is < 1 or > CurrentVersion)
            throw new FormatException("Unsupported cart page file version.");
        if (string.IsNullOrWhiteSpace(document.Name) || document.Cells is null ||
            document.Columns is < CartGridLayout.MinSize or > CartGridLayout.MaxSize ||
            document.Rows is < CartGridLayout.MinSize or > CartGridLayout.MaxSize)
            throw new FormatException("Invalid cart page header.");
        return new CartPageFile(document.Name.Trim(), document.Columns, document.Rows,
            [.. document.Cells.Where(cell => cell is not null).Select(cell => new CartPageCell(cell.Row, cell.Column,
                new CartPageMedia(cell.Media?.Title ?? "", cell.Media?.Artist, cell.Media?.DurationTicks ?? 0,
                    cell.Media?.Isrc, cell.Media?.Path),
                cell.Mode, cell.Lane, cell.ExclusiveGroup, cell.GainDb, cell.Color, cell.Ducks))]);
    }

    /// <summary>
    /// Rapproche chaque case d'un média local : chemin, puis ISRC, puis artiste + titre (départagés par la durée).
    /// Une case introuvable, ambiguë, hors grille, en double ou aux réglages invalides est écartée et signalée.
    /// </summary>
    public static CartPageImportPlan Plan(CartPageFile page, IReadOnlyList<CartMediaCandidate> candidates)
    {
        var layout = new CartGridLayout(page.Columns, page.Rows);
        var byPath = new Dictionary<string, List<CartMediaCandidate>>(StringComparer.OrdinalIgnoreCase);
        var byIsrc = new Dictionary<string, List<CartMediaCandidate>>(StringComparer.Ordinal);
        var byIdentity = new Dictionary<string, List<CartMediaCandidate>>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (FullPath(candidate.Path) is { } full)
                Add(byPath, full, candidate);
            if (Isrc.Normalize(candidate.Isrc) is { } isrc)
                Add(byIsrc, isrc, candidate);
            if (MediaIdentity.DuplicateKey(candidate.Artist, candidate.Title) is { } key)
                Add(byIdentity, key, candidate);
        }

        var assignments = new List<CartPageAssignment>();
        var issues = new List<CartPageIssue>();
        var seen = new HashSet<(int, int)>();
        foreach (var cell in page.Cells)
        {
            if (!layout.Contains(cell.Row, cell.Column))
                issues.Add(new(cell.Row, cell.Column, cell.Media.Title, CartPageFinding.OutsideGrid));
            else if (!AreSettingsValid(cell))
                issues.Add(new(cell.Row, cell.Column, cell.Media.Title, CartPageFinding.InvalidSettings));
            else if (!seen.Add((cell.Row, cell.Column)))
                issues.Add(new(cell.Row, cell.Column, cell.Media.Title, CartPageFinding.DuplicateCell));
            else
            {
                var (found, ambiguous) = Resolve(cell.Media, byPath, byIsrc, byIdentity);
                if (found is null)
                    issues.Add(new(cell.Row, cell.Column, cell.Media.Title,
                        ambiguous ? CartPageFinding.Ambiguous : CartPageFinding.NotFound));
                else
                    assignments.Add(new(cell.Row, cell.Column, found.Id, cell.Mode, cell.Lane, cell.ExclusiveGroup,
                        cell.GainDb, cell.Color is null ? null : CartPalette.Normalize(cell.Color), cell.Ducks));
            }
        }
        return new CartPageImportPlan(page.Name, layout, assignments, issues);
    }

    private static (CartMediaCandidate? Found, bool Ambiguous) Resolve(CartPageMedia media,
        Dictionary<string, List<CartMediaCandidate>> byPath, Dictionary<string, List<CartMediaCandidate>> byIsrc,
        Dictionary<string, List<CartMediaCandidate>> byIdentity)
    {
        bool ambiguous = false;
        if (!string.IsNullOrWhiteSpace(media.Path) && FullPath(media.Path) is { } path && byPath.TryGetValue(path, out var samePath))
        {
            if (samePath.Count == 1)
                return (samePath[0], false);
            ambiguous = true;
        }
        foreach (var list in new[] { Lookup(byIsrc, Isrc.Normalize(media.Isrc)),
                                     Lookup(byIdentity, MediaIdentity.DuplicateKey(media.Artist, media.Title)) })
        {
            if (list is null)
                continue;
            var narrowed = list.Count == 1 ? list : [.. list.Where(c => Math.Abs(c.DurationTicks - media.DurationTicks) <= DurationTolerance.Ticks)];
            if (narrowed.Count == 1)
                return (narrowed[0], false);
            ambiguous |= narrowed.Count > 1 || (list.Count > 1 && narrowed.Count == 0);
        }
        return (null, ambiguous);
    }

    private static bool AreSettingsValid(CartPageCell cell) =>
        Enum.IsDefined(cell.Mode) && Enum.IsDefined(cell.Lane) && CartExclusiveGroup.IsValid(cell.ExclusiveGroup) &&
        CartButtonGain.IsValid(cell.GainDb) && CartPalette.IsValid(cell.Color);

    private static List<CartMediaCandidate>? Lookup(Dictionary<string, List<CartMediaCandidate>> index, string? key) =>
        key is not null && index.TryGetValue(key, out var list) ? list : null;

    private static void Add(Dictionary<string, List<CartMediaCandidate>> index, string key, CartMediaCandidate candidate)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = [];
        list.Add(candidate);
    }

    private static string? FullPath(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}
