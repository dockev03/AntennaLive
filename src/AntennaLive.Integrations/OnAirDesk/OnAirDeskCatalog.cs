using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using AntennaLive.Core;

namespace AntennaLive.Integrations.OnAirDesk;

public interface IOnAirDeskCatalogTransport
{
    /// <summary>Version de catalogue annoncée par la sonde ; 1 pour un OnAir-Desk antérieur à 0.18.0.</summary>
    Task<(HttpStatusCode Status, int Version)> ReadCatalogVersionAsync(Uri endpoint, string token,
        CancellationToken cancellationToken);

    Task<HttpStatusCode> PublishCatalogAsync(Uri endpoint, string token, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken);
}

public static class OnAirDeskCatalog
{
    public const int MaxTracks = 50_000;
    internal const int MaxBytes = 16 * 1024 * 1024;
    private const int MaxTags = 100;
    private const int MaxTagLength = 100;
    private const int MaxNoteLength = 4000;
    private static readonly JsonSerializerOptions Json = new(OnAirDeskWire.Json)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Sans notes : catalogue version 1. Avec (même vide) : version 2, une note ou null par titre (OAD-14).</summary>
    public static ReadOnlyMemory<byte> Encode(IReadOnlyList<MediaItem> media, CancellationToken token,
        IReadOnlyDictionary<long, string>? notes = null)
    {
        if (media.Count > MaxTracks)
            throw new InvalidDataException();

        using var buffer = new MemoryStream();
        using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Json.Encoder });
        writer.WriteStartObject();
        writer.WriteNumber("version", notes is null ? 1 : 2);
        writer.WriteStartArray("tracks");
        foreach (var item in media)
        {
            token.ThrowIfCancellationRequested();
            var track = ToTrack(item);
            if (notes is null)
                JsonSerializer.Serialize(writer, track, Json);
            else
                JsonSerializer.Serialize(writer, new CatalogTrackV2(track.MediaId, track.Title, track.Artist, track.Year,
                    track.DurationMs, track.IntroMs, track.Tags, Note(notes, item.Id)), Json);
            if (writer.BytesCommitted + writer.BytesPending > MaxBytes)
                throw new InvalidDataException();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        if (buffer.Length > MaxBytes)
            throw new InvalidDataException();
        return buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
    }

    private static string? Note(IReadOnlyDictionary<long, string> notes, long id)
    {
        if (!notes.TryGetValue(id, out var note) || note.Length == 0)
            return null;
        return note.Length <= MaxNoteLength ? note : throw new InvalidDataException();
    }

    private static CatalogTrack ToTrack(MediaItem item)
    {
        if (item.Title.Length is 0 or > OnAirDeskWire.MaxText || item.Artist?.Length > OnAirDeskWire.MaxText ||
            item.Tags.Count > MaxTags || item.Tags.Any(tag => tag.Length is 0 or > MaxTagLength))
            throw new InvalidDataException();

        var markers = item.PlayMarkers;
        var (start, end) = RundownTiming.PlaybackRange(item.Duration, markers);
        var duration = RundownTiming.SegueOffset(markers, start, end) ?? end - start;
        long durationMs = Math.Clamp((long)duration.TotalMilliseconds, 0, OnAirDeskWire.MaxMillis);
        long? introMs = markers.IntroEnd is { } intro && intro > start && intro < end &&
            intro - start <= duration && (long)(intro - start).TotalMilliseconds <= durationMs
                ? (long)(intro - start).TotalMilliseconds : null;
        return new(item.Id.ToString(CultureInfo.InvariantCulture), item.Title, item.Artist ?? "",
            item.Year is >= 1 and <= 9999 ? item.Year : null, durationMs, introMs, item.Tags);
    }

    private sealed record CatalogTrack(string MediaId, string Title, string Artist, long? Year, long DurationMs,
        long? IntroMs, IReadOnlyList<string> Tags);

    private sealed record CatalogTrackV2(string MediaId, string Title, string Artist, long? Year, long DurationMs,
        long? IntroMs, IReadOnlyList<string> Tags, string? Note);
}
