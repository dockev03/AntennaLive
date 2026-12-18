using System.Globalization;
using System.Text.Json;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Lecture tolérante de <c>GET /api/station/{station}/schedule</c> (entité <c>Api/StationSchedule</c> de la branche main
/// d'AzuraCast relevée le 2026-12-18) : un tableau d'entrées <c>type</c>, <c>name</c>, <c>start_timestamp</c>,
/// <c>end_timestamp</c>, <c>is_now</c>. Une entrée sans début ou fin lisible, ou qui finit avant de commencer, est ignorée ;
/// les textes ISO <c>start</c> et <c>end</c> servent de repli. Au plus <see cref="MaxEntries"/> entrées.
/// </summary>
public static class AzuraCastScheduleParser
{
    internal const int MaxEntries = 50;
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    /// <summary>Null si le document n'est pas du JSON ou si sa racine n'est pas un tableau.</summary>
    public static IReadOnlyList<AzuraCastScheduleEntry>? Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, Options);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return null;
            var entries = new List<AzuraCastScheduleEntry>();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (entries.Count == MaxEntries)
                    break;
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                if (Time(item, "start_timestamp", "start") is not { } start || Time(item, "end_timestamp", "end") is not { } end ||
                    end <= start)
                    continue;
                entries.Add(new AzuraCastScheduleEntry(Text(item, "type"), Text(item, "name"), start, end,
                    item.TryGetProperty("is_now", out var now) && now.ValueKind == JsonValueKind.True));
            }
            return entries;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return "";
        string text = value.GetString()!.Trim();
        return text.Length <= AzuraCastNowPlayingParser.MaxText ? text : text[..AzuraCastNowPlayingParser.MaxText];
    }

    private static DateTimeOffset? Time(JsonElement item, string timestamp, string iso)
    {
        if (item.TryGetProperty(timestamp, out var number) && number.ValueKind == JsonValueKind.Number &&
            number.TryGetInt64(out long seconds) && seconds > 0 && seconds < 253402300799)
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (item.TryGetProperty(iso, out var text) && text.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(text.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            return parsed;
        return null;
    }
}
