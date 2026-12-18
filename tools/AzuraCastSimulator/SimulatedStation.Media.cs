using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AntennaLive.Tools.AzuraCast;

/// <summary>Fichier servi par le simulateur : code, contenu et type.</summary>
public sealed record SimulatedFile(int Status, byte[] Body, string ContentType);

/// <summary>
/// Médiathèque simulée (AZC-03) : <c>GET /api/station/{station}/files</c> au format des entités <c>Api/StationMedia</c> et
/// <c>StationMediaMetadata</c> relevées le 2026-12-18 (tableau sans <c>per_page</c>, objet paginé avec), et
/// <c>GET /api/station/{station}/file/{id}/play</c> qui sert un WAV muet de la durée du titre. Clé exigée (droit Media).
/// </summary>
public sealed partial class SimulatedStation
{
    private const int SampleRate = 8000;
    private readonly List<(long Id, string Path, string Artist, string Title, double Seconds, bool Cues)> media = [.. Generate(1, 6)];
    private long nextMediaId = 7;
    private bool mediaFailure;

    public int MediaCount { get { lock (gate) return media.Count; } }
    public bool MediaFailure { get { lock (gate) return mediaFailure; } set { lock (gate) mediaFailure = value; } }

    /// <summary>Remplace la médiathèque par <paramref name="count"/> titres (10 000 au plus).</summary>
    public void SetMedia(int count)
    {
        lock (gate)
        {
            media.Clear();
            media.AddRange(Generate(1, Math.Clamp(count, 0, 10_000)));
            nextMediaId = media.Count + 1;
        }
    }

    /// <summary>Retire les derniers titres, comme une suppression dans AzuraCast.</summary>
    public void RemoveMedia(int count)
    {
        lock (gate)
            media.RemoveRange(Math.Max(0, media.Count - count), Math.Min(count, media.Count));
    }

    public SimulatedResponse RespondMedia(string station, string? presentedKey, int? perPage, int page)
    {
        Interlocked.Increment(ref requests);
        lock (gate)
        {
            if (mediaFailure)
                return new(500, """{"code":500,"message":"Simulated failure","success":false}""");
            if (!KeyAccepted(presentedKey))
                return new(403, """{"code":403,"message":"Permission denied","success":false}""");
            if (!IsStation(station))
                return new(404, """{"code":404,"message":"Station not found.","success":false}""");
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                if (perPage is { } size and > 0)
                {
                    int pages = Math.Max(1, (media.Count + size - 1) / size);
                    json.WriteStartObject();
                    json.WriteNumber("page", page);
                    json.WriteNumber("per_page", size);
                    json.WriteNumber("total", media.Count);
                    json.WriteNumber("total_pages", pages);
                    json.WriteStartArray("rows");
                    foreach (var item in media.Skip((Math.Max(1, page) - 1) * size).Take(size))
                        WriteMedia(json, item);
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
                else
                {
                    json.WriteStartArray();
                    foreach (var item in media)
                        WriteMedia(json, item);
                    json.WriteEndArray();
                }
            }
            return new(200, Encoding.UTF8.GetString(buffer.ToArray()));
        }
    }

    public SimulatedFile RespondFile(string station, string? presentedKey, string id)
    {
        Interlocked.Increment(ref requests);
        (long Id, string Path, string Artist, string Title, double Seconds, bool Cues) found;
        lock (gate)
        {
            if (mediaFailure)
                return new(500, [], "application/json");
            if (!KeyAccepted(presentedKey))
                return new(403, [], "application/json");
            if (!IsStation(station) || !long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ||
                media.FirstOrDefault(item => item.Id == number) is not { Path: not null } match)
                return new(404, [], "application/json");
            found = match;
        }
        return new(200, SilentWave(found.Seconds), "audio/wav");
    }

    private bool KeyAccepted(string? presented) =>
        !string.IsNullOrEmpty(presented) && (ApiKey is null || string.Equals(ApiKey, presented, StringComparison.Ordinal));

    private static IEnumerable<(long, string, string, string, double, bool)> Generate(int first, int count) =>
        Enumerable.Range(first, count).Select(index =>
        {
            string artist = "Artiste " + ((index - 1) % 20 + 1).ToString(CultureInfo.InvariantCulture);
            string title = "Titre " + index.ToString(CultureInfo.InvariantCulture);
            double seconds = 30 + index % 7 * 5;
            return ((long)index, $"Musique/{artist}/{artist} - {title}.wav", artist, title, seconds, index % 2 == 1);
        });

    private static void WriteMedia(Utf8JsonWriter json, (long Id, string Path, string Artist, string Title, double Seconds, bool Cues) item)
    {
        json.WriteStartObject();
        json.WriteNumber("id", item.Id);
        json.WriteString("unique_id", "sim" + item.Id.ToString("x8", CultureInfo.InvariantCulture));
        json.WriteString("song_id", "song" + item.Id.ToString(CultureInfo.InvariantCulture));
        json.WriteString("path", item.Path);
        json.WriteString("text", item.Artist + " - " + item.Title);
        json.WriteString("artist", item.Artist);
        json.WriteString("title", item.Title);
        json.WriteString("album", "Album simulé");
        json.WriteString("genre", "Pop");
        json.WriteNumber("length", item.Seconds);
        json.WriteString("length_text", TimeSpan.FromSeconds(item.Seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture));
        json.WriteNumber("mtime", 1766000000);
        json.WriteStartObject("extra_metadata");
        if (item.Cues)
        {
            json.WriteNumber("cue_in", 1.5);
            json.WriteNumber("cue_out", item.Seconds - 2);
            json.WriteNumber("cross_start_next", item.Seconds - 5);
            json.WriteNumber("fade_out", 3.0);
            json.WriteNumber("amplify", -1.5);
        }
        json.WriteEndObject();
        json.WriteStartArray("playlists");
        json.WriteEndArray();
        json.WriteStartObject("links");
        json.WriteString("self", "/api/station/1/file/" + item.Id.ToString(CultureInfo.InvariantCulture));
        json.WriteString("play", "/api/station/1/file/" + item.Id.ToString(CultureInfo.InvariantCulture) + "/play");
        json.WriteEndObject();
        json.WriteEndObject();
    }

    /// <summary>WAV PCM 8 bits mono à 8 kHz, muet : petit, et lisible par l'import et l'analyse d'AntennaLive.</summary>
    public static byte[] SilentWave(double seconds)
    {
        int samples = (int)(seconds * SampleRate);
        var bytes = new byte[44 + samples];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BitConverter.GetBytes(36 + samples).CopyTo(bytes, 4);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(bytes, 8);
        BitConverter.GetBytes(16).CopyTo(bytes, 16);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 22);
        BitConverter.GetBytes(SampleRate).CopyTo(bytes, 24);
        BitConverter.GetBytes(SampleRate).CopyTo(bytes, 28);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 32);
        BitConverter.GetBytes((short)8).CopyTo(bytes, 34);
        Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BitConverter.GetBytes(samples).CopyTo(bytes, 40);
        Array.Fill(bytes, (byte)128, 44, samples); // Le silence en PCM 8 bits non signé.
        return bytes;
    }
}
