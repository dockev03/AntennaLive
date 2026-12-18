using System.Globalization;
using System.Text.Json;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Points d'un fichier tels qu'AzuraCast les donne (<c>extra_metadata</c>, entité <c>StationMediaMetadata</c>), en
/// secondes : <see cref="FadeOutFromEnd"/> compte depuis la fin du fichier, les autres depuis le début. Nul = non saisi.
/// </summary>
public readonly record struct AzuraCastCues(TimeSpan? CueIn = null, TimeSpan? CueOut = null, TimeSpan? FadeOutFromEnd = null,
    TimeSpan? CrossStartNext = null);

/// <summary>Titre de la médiathèque AzuraCast (<c>GET /api/station/{station}/files</c>), AZC-03.</summary>
public sealed record AzuraCastMediaItem(long RemoteId, string UniqueId, string Path, string Title, string? Artist,
    string? Album, string? Genre, TimeSpan? Length, AzuraCastCues Cues);

/// <summary>Une page de la liste : ses titres et le nombre total de pages (1 pour une réponse en tableau).</summary>
public sealed record AzuraCastMediaPage(AzuraCastFetchStatus Status, IReadOnlyList<AzuraCastMediaItem>? Items = null,
    int TotalPages = 1)
{
    public static AzuraCastMediaPage Success(IReadOnlyList<AzuraCastMediaItem> items, int totalPages) =>
        new(AzuraCastFetchStatus.Ok, items, totalPages);
}

/// <summary>
/// Lecture tolérante de la liste des fichiers d'une station (entités <c>Api/StationMedia</c> et
/// <c>StationMediaMetadata</c> de la branche main d'AzuraCast, relevées le 2026-12-18). La racine est un tableau (liste
/// complète) ou un objet paginé (<c>rows</c>, <c>total_pages</c>) : ⚠️ la forme exacte reste à confirmer sur une vraie
/// instance. Un titre sans identifiant ou sans chemin est ignoré ; un cue négatif, illisible ou au-delà de 24 h reste vide.
/// Les cues sont lus sous leur nom actuel (<c>cue_in</c>…) puis sous l'ancien préfixe <c>liq_</c>.
/// </summary>
public static class AzuraCastMediaParser
{
    internal const int MaxItemsPerPage = 1000;
    public const int MaxPages = 500;
    internal const int MaxPath = 1024;
    private static readonly TimeSpan MaxTime = TimeSpan.FromHours(24);
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    /// <summary>Null si le document n'est pas du JSON ou n'a ni tableau racine ni <c>rows</c>.</summary>
    public static AzuraCastMediaPage? Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, Options);
            var root = document.RootElement;
            JsonElement rows;
            int totalPages = 1;
            if (root.ValueKind == JsonValueKind.Array)
                rows = root;
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("rows", out rows) &&
                     rows.ValueKind == JsonValueKind.Array)
            {
                if (root.TryGetProperty("total_pages", out var pages) && pages.ValueKind == JsonValueKind.Number &&
                    pages.TryGetInt32(out int count))
                    totalPages = Math.Clamp(count, 1, MaxPages);
            }
            else
                return null;

            var items = new List<AzuraCastMediaItem>();
            foreach (var row in rows.EnumerateArray())
            {
                if (items.Count == MaxItemsPerPage)
                    break;
                if (row.ValueKind == JsonValueKind.Object && Item(row) is { } item)
                    items.Add(item);
            }
            return AzuraCastMediaPage.Success(items, totalPages);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AzuraCastMediaItem? Item(JsonElement row)
    {
        if (!row.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out long remoteId) ||
            remoteId <= 0)
            return null;
        string path = Text(row, "path", int.MaxValue) ?? "";
        if (path.Length is 0 or > MaxPath)
            return null;
        string unique = Text(row, "unique_id", 100) ?? remoteId.ToString(CultureInfo.InvariantCulture);
        string title = Text(row, "title") ?? Text(row, "text") ?? System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/').Split('/')[^1]);
        if (title.Length == 0)
            title = path;
        TimeSpan? length = row.TryGetProperty("length", out var seconds) ? Seconds(seconds) : null;

        var cues = new AzuraCastCues();
        if (row.TryGetProperty("extra_metadata", out var extra) && extra.ValueKind == JsonValueKind.Object)
            cues = new AzuraCastCues(Cue(extra, "cue_in"), Cue(extra, "cue_out"), Cue(extra, "fade_out"),
                Cue(extra, "cross_start_next"));
        return new AzuraCastMediaItem(remoteId, unique, path, title, Text(row, "artist"), Text(row, "album"), Text(row, "genre"),
            length is { } value && value > TimeSpan.Zero ? value : null, cues);
    }

    private static TimeSpan? Cue(JsonElement extra, string name) =>
        extra.TryGetProperty(name, out var value) || extra.TryGetProperty("liq_" + name, out value) ? Seconds(value) : null;

    /// <summary>Nombre ou texte en secondes (« 3.5 »), ou « m:ss » comme l'accepte AzuraCast.</summary>
    internal static TimeSpan? Seconds(JsonElement value)
    {
        double seconds;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
            seconds = number;
        else if (value.ValueKind == JsonValueKind.String && ParseText(value.GetString()!.Trim()) is { } parsed)
            seconds = parsed;
        else
            return null;
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > MaxTime.TotalSeconds)
            return null;
        return TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
    }

    private static double? ParseText(string text)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double plain))
            return plain;
        var parts = text.Split(':');
        if (parts.Length is < 2 or > 3)
            return null;
        double total = 0;
        foreach (string part in parts[..^1])
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int whole))
                return null;
            total = total * 60 + whole;
        }
        return double.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double last) && last < 60
            ? total * 60 + last
            : null;
    }

    private static string? Text(JsonElement item, string name, int max = AzuraCastNowPlayingParser.MaxText)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        var text = new string(value.GetString()!.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (text.Length == 0)
            return null;
        return text.Length <= max ? text : text[..max];
    }
}
