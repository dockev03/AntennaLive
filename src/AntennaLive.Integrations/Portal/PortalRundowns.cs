using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

/// <param name="Sound">Son libre, hors du plan ; nul avec <paramref name="PlanItemId"/>.</param>
public sealed record PortalRundownLine(Guid Id, string Type, string Label, string? Artist, TimeSpan Duration,
    DateTimeOffset? FixedAt, bool ToCut, Guid? PlanItemId, PortalMedia? Sound)
{
    public const string SoundType = "sound";
    public const string MicType = "mic";
    public const string TitleType = "title";
    public const string AdBreakType = "ad_break";
    public const string NoteType = "note";
}

/// <param name="Id">Identifiant stable du conducteur ; <paramref name="BlockKey"/>, le créneau, peut changer.</param>
public sealed record PortalRundown(Guid Id, Guid BlockKey, string Show, string Kind, DateTimeOffset Start, DateTimeOffset End,
    bool Orphan, IReadOnlyList<PortalRundownLine> Lines)
{
    /// <summary>Empreinte du contenu : elle change dès qu'une ligne ou l'émission change au portail.</summary>
    [System.Text.Json.Serialization.JsonIgnore] // Sinon elle se sérialise elle-même, sans fin.
    public string Fingerprint => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(this with { BlockKey = default }))); // Un créneau remplacé ne change rien.
}

/// <summary>Conducteurs d'un jour (POR-10, contrat studio-v1).</summary>
public sealed record PortalRundownDay(DateOnly Date, IReadOnlyList<PortalRundown> Rundowns)
{
    /// <summary>Sons libres à copier.</summary>
    public IEnumerable<PortalMedia> Sounds => Rundowns.SelectMany(rundown => rundown.Lines)
        .Select(line => line.Sound).OfType<PortalMedia>();

    public static PortalRundownDay Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.GetProperty("version").GetInt32() != PortalPlan.Version)
                throw new JsonException("Version de conducteur inconnue.");
            var rundowns = root.GetProperty("rundowns").EnumerateArray().Select(rundown => new PortalRundown(
                rundown.GetProperty("id").GetGuid(), rundown.GetProperty("blockKey").GetGuid(), Text(rundown, "show"), Text(rundown, "kind"),
                rundown.GetProperty("start").GetDateTimeOffset(), rundown.GetProperty("end").GetDateTimeOffset(),
                rundown.GetProperty("orphan").GetBoolean(),
                [.. rundown.GetProperty("lines").EnumerateArray().Select(ParseLine)])).ToArray();
            return new(DateOnly.ParseExact(Text(root, "date"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                rundowns);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new JsonException("Conducteurs illisibles.", error);
        }
    }

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? "";

    private static PortalRundownLine ParseLine(JsonElement line)
    {
        var fixedAt = line.GetProperty("fixedAt");
        var item = line.GetProperty("planItemId");
        var sound = line.GetProperty("sound");
        var id = line.GetProperty("id").GetGuid();
        string label = Text(line, "label");
        var duration = TimeSpan.FromSeconds(Math.Max(0, line.GetProperty("durationSeconds").GetInt32()));
        string type = Text(line, "type");
        // L'identifiant d'une ligne d'écran peut changer au portail : son écran la désigne (contrat studio-v1).
        if (type == PortalRundownLine.AdBreakType && item.ValueKind != JsonValueKind.Null)
            id = item.GetGuid();
        return new(id, type, label, line.GetProperty("artist").GetString(), duration,
            fixedAt.ValueKind == JsonValueKind.Null ? null : fixedAt.GetDateTimeOffset(),
            line.GetProperty("toCut").GetBoolean(),
            item.ValueKind == JsonValueKind.Null ? null : item.GetGuid(),
            sound.ValueKind == JsonValueKind.Null ? null : ParseSound(sound, label));
    }

    private static PortalMedia ParseSound(JsonElement sound, string label)
    {
        string sha256 = Text(sound, "sha256");
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
            throw new JsonException("Empreinte illisible.");
        return new(sound.GetProperty("id").GetGuid(), 0, Text(sound, "role"), label, null,
            TimeSpan.FromMilliseconds(sound.GetProperty("durationMs").GetInt32()), sha256.ToLowerInvariant(),
            PortalPlan.ParseExpiry(sound));
    }
}
