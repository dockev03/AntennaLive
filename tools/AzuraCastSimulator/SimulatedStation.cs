using System.Text;
using System.Text.Json;

namespace AntennaLive.Tools.AzuraCast;

/// <summary>Panne simulée sur la prochaine réponse et les suivantes, jusqu'à « reprise ».</summary>
public enum SimulatedFailure { None, Timeout, Unauthorized, ServerError, InvalidJson, NotFound }

/// <summary>Réponse HTTP préparée : code, corps JSON, ou aucune réponse (délai dépassé côté client).</summary>
public sealed record SimulatedResponse(int Status, string? Body, bool Hang = false);

/// <summary>
/// Station AzuraCast simulée : Now Playing au format de <c>GET /api/nowplaying/{station}</c> (entités <c>Api/NowPlaying</c>
/// de la branche main d'AzuraCast relevées le 2026-12-18), auditeurs, DJ connecté et pannes. Sans réseau : le serveur
/// HTTPS de Program.cs et les tests appellent <see cref="Respond"/>.
/// </summary>
public sealed class SimulatedStation(string shortcode, string? apiKey = null)
{
    private static readonly (string Artist, string Title, int Seconds)[] Playlist =
    [
        ("Artiste Un", "Premier titre H24", 212),
        ("Artiste Deux", "Deuxième titre H24", 187),
        ("Artiste Trois", "Troisième titre H24", 240),
        ("Artiste Quatre", "Quatrième titre H24", 199)
    ];

    private readonly Lock gate = new();
    private int position;
    private int listeners = 12;
    private bool live;
    private DateTimeOffset? liveSince;
    private DateTimeOffset? playedAt;
    private SimulatedFailure failure;
    private long requests;

    public string Shortcode { get; } = shortcode;
    public long Requests => Interlocked.Read(ref requests);

    public int Listeners { get { lock (gate) return listeners; } set { lock (gate) listeners = Math.Max(0, value); } }
    public bool IsLive { get { lock (gate) return live; } }
    public SimulatedFailure Failure { get { lock (gate) return failure; } set { lock (gate) failure = value; } }
    public string CurrentTitle { get { lock (gate) return Playlist[position].Title; } }

    public void SetLive(bool value, DateTimeOffset now)
    {
        lock (gate)
        {
            live = value;
            liveSince = value ? now : null;
        }
    }

    public void NextSong(DateTimeOffset now)
    {
        lock (gate)
        {
            position = (position + 1) % Playlist.Length;
            playedAt = now;
        }
    }

    public SimulatedResponse Respond(string station, string? presentedKey, DateTimeOffset now)
    {
        Interlocked.Increment(ref requests);
        lock (gate)
        {
            switch (failure)
            {
                case SimulatedFailure.Timeout:
                    return new(0, null, Hang: true);
                case SimulatedFailure.Unauthorized:
                    return new(401, """{"code":401,"type":"PermissionDeniedException","message":"Permission denied","success":false}""");
                case SimulatedFailure.ServerError:
                    return new(500, """{"code":500,"message":"Simulated failure","success":false}""");
                case SimulatedFailure.InvalidJson:
                    return new(200, """{"station":{"name":"tronqué""");
                case SimulatedFailure.NotFound:
                    return new(404, """{"code":404,"message":"Station not found.","success":false}""");
            }
            if (apiKey is not null && !string.Equals(apiKey, presentedKey, StringComparison.Ordinal))
                return new(401, """{"code":401,"message":"Invalid API key.","success":false}""");
            if (!string.Equals(station, Shortcode, StringComparison.Ordinal) && station != "1")
                return new(404, """{"code":404,"message":"Station not found.","success":false}""");
            playedAt ??= now;
            return new(200, Write(now));
        }
    }

    private string Write(DateTimeOffset now)
    {
        var current = Playlist[position];
        var next = Playlist[(position + 1) % Playlist.Length];
        long started = playedAt!.Value.ToUnixTimeSeconds();
        long elapsed = Math.Clamp(now.ToUnixTimeSeconds() - started, 0, current.Seconds);

        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("station");
            json.WriteNumber("id", 1);
            json.WriteString("name", "Radio simulée");
            json.WriteString("shortcode", Shortcode);
            json.WriteString("timezone", "Europe/Paris");
            json.WriteBoolean("is_public", true);
            json.WriteEndObject();

            json.WriteStartObject("listeners");
            json.WriteNumber("total", listeners);
            json.WriteNumber("unique", listeners);
            json.WriteNumber("current", listeners);
            json.WriteEndObject();

            json.WriteStartObject("live");
            json.WriteBoolean("is_live", live);
            json.WriteString("streamer_name", live ? "Studio AntennaLive" : "");
            if (liveSince is { } since)
                json.WriteNumber("broadcast_start", since.ToUnixTimeSeconds());
            else
                json.WriteNull("broadcast_start");
            json.WriteNull("art");
            json.WriteEndObject();

            json.WriteStartObject("now_playing");
            json.WriteNumber("sh_id", 1000 + position);
            json.WriteNumber("played_at", started);
            json.WriteNumber("duration", current.Seconds);
            json.WriteString("playlist", "default");
            json.WriteString("streamer", live ? "Studio AntennaLive" : "");
            json.WriteBoolean("is_request", false);
            WriteSong(json, current.Artist, current.Title);
            json.WriteNumber("elapsed", elapsed);
            json.WriteNumber("remaining", current.Seconds - elapsed);
            json.WriteEndObject();

            json.WriteStartObject("playing_next");
            json.WriteNumber("cued_at", started + current.Seconds - 10);
            json.WriteNull("played_at");
            json.WriteNumber("duration", (double)next.Seconds);
            json.WriteString("playlist", "default");
            json.WriteBoolean("is_request", false);
            WriteSong(json, next.Artist, next.Title);
            json.WriteEndObject();

            json.WriteStartArray("song_history");
            json.WriteEndArray();
            json.WriteBoolean("is_online", true);
            json.WriteString("cache", "station");
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteSong(Utf8JsonWriter json, string artist, string title)
    {
        json.WriteStartObject("song");
        json.WriteString("id", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(artist + title)))[..32]);
        json.WriteString("art", "https://azuracast.invalid/static/img/generic_song.jpg");
        json.WriteStartArray("custom_fields");
        json.WriteEndArray();
        json.WriteString("text", $"{artist} - {title}");
        json.WriteString("artist", artist);
        json.WriteString("title", title);
        json.WriteString("album", "");
        json.WriteString("genre", "");
        json.WriteString("isrc", "");
        json.WriteString("lyrics", "");
        json.WriteEndObject();
    }
}
