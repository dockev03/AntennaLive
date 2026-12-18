using System.Text.Json;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Lecture tolérante de la réponse Now Playing (schéma des entités <c>Api/NowPlaying</c> d'AzuraCast, branche main relevée
/// le 2026-12-18). Seule exigence : un objet JSON racine. Un champ absent ou d'un autre type reste nul, un texte est coupé à
/// 500 caractères. Aucune version précise n'est supposée.
/// </summary>
public static class AzuraCastNowPlayingParser
{
    internal const int MaxText = 500;
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    /// <summary>Null si le document n'est pas du JSON ou si sa racine n'est pas un objet.</summary>
    public static AzuraCastNowPlaying? Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, Options);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var station = Child(root, "station");
            var listeners = Child(root, "listeners");
            var live = Child(root, "live");
            var current = Child(root, "now_playing");
            var next = Child(root, "playing_next");
            return new AzuraCastNowPlaying(
                Bool(root, "is_online") ?? false,
                Text(station, "name"),
                Count(listeners),
                Song(current),
                Time(current, "played_at"),
                Seconds(current, "duration"),
                Song(next),
                Bool(live, "is_live") ?? false,
                Text(live, "streamer_name"),
                Time(live, "broadcast_start"));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Child(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var child) &&
        child.ValueKind == JsonValueKind.Object ? child : null;

    private static AzuraCastSong? Song(JsonElement? entry)
    {
        if (Child(entry, "song") is not { } song)
            return null;
        string title = Text(song, "title") ?? "";
        string artist = Text(song, "artist") ?? "";
        if (title.Length == 0)
            title = Text(song, "text") ?? "";
        return title.Length == 0 && artist.Length == 0 ? null : new AzuraCastSong(title, artist);
    }

    // « total » depuis que « current » est annoncé comme amené à disparaître.
    private static int? Count(JsonElement? listeners) => Integer(listeners, "total") ?? Integer(listeners, "current");

    private static bool? Bool(JsonElement? parent, string name) =>
        Property(parent, name) is { } value && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean() : null;

    private static string? Text(JsonElement? parent, string name)
    {
        if (Property(parent, name) is not { ValueKind: JsonValueKind.String } value)
            return null;
        string text = value.GetString()!.Trim();
        return text.Length == 0 ? null : text.Length <= MaxText ? text : text[..MaxText];
    }

    private static int? Integer(JsonElement? parent, string name) =>
        Number(parent, name) is { } number && number >= 0 && number <= int.MaxValue ? (int)number : null;

    private static TimeSpan? Seconds(JsonElement? parent, string name) =>
        Number(parent, name) is { } number && number > 0 && number <= TimeSpan.FromDays(1).TotalSeconds
            ? TimeSpan.FromSeconds(number) : null;

    // Horodatage Unix en secondes ; 0 veut dire inconnu chez AzuraCast.
    private static DateTimeOffset? Time(JsonElement? parent, string name) =>
        Number(parent, name) is { } number && number > 0 && number < 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds((long)number) : null;

    private static double? Number(JsonElement? parent, string name) =>
        Property(parent, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number) &&
        double.IsFinite(number) ? number : null;

    private static JsonElement? Property(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out var child) ? child : null;
}
