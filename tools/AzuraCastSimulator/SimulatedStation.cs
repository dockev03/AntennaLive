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
/// HTTPS de Program.cs et les tests appellent <see cref="Respond"/>. Depuis 13b : grille (<see cref="RespondSchedule"/>) et
/// réception du titre du direct par l'API AzuraCast (<see cref="RespondMetadata"/>) ou par Icecast (<see cref="RespondIcecast"/>).
/// </summary>
public sealed partial class SimulatedStation(string shortcode, string? apiKey = null, string? icecastPassword = null)
{
    private string? ApiKey => apiKey;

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
    private (DateTimeOffset Start, DateTimeOffset End)? liveSlot;
    private (string Via, string Text)? lastMetadata;
    private bool metadataFailure;
    private bool historyFailure;
    private bool fullSchedule;
    private (string Artist, string Title)? liveTitle;
    private readonly List<(DateTimeOffset At, string Text)> history = [];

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
            if (!value)
                liveTitle = null;
        }
    }

    public void NextSong(DateTimeOffset now)
    {
        lock (gate)
        {
            position = (position + 1) % Playlist.Length;
            playedAt = now;
            liveTitle = null;
        }
    }


    /// <summary>Créneau de DJ de la grille (AZC-05), ou aucun.</summary>
    public (DateTimeOffset Start, DateTimeOffset End)? LiveSlot { get { lock (gate) return liveSlot; } }

    /// <summary>Dernier titre du direct reçu : « API AzuraCast » ou « Icecast /montage », et le texte.</summary>
    public (string Via, string Text)? LastMetadata { get { lock (gate) return lastMetadata; } }

    public bool MetadataFailure { get { lock (gate) return metadataFailure; } set { lock (gate) metadataFailure = value; } }

    /// <summary>Titres inscrits à l'historique : ceux reçus par l'API et repris, comme le ferait Liquidsoap (AZC-08).</summary>
    public IReadOnlyList<(DateTimeOffset At, string Text)> History { get { lock (gate) return [.. history]; } }

    /// <summary>Titre accepté par l'API mais jamais repris : ni Now Playing, ni historique.</summary>
    public bool HistoryFailure { get { lock (gate) return historyFailure; } set { lock (gate) historyFailure = value; } }

    /// <summary>Grille d'une journée (AZC-11) : playlists programmées après le créneau en cours.</summary>
    public bool FullSchedule { get { lock (gate) return fullSchedule; } set { lock (gate) fullSchedule = value; } }

    /// <summary>Créneau de DJ qui commence maintenant (à la minute) et finit à la prochaine occurrence de <paramref name="end"/>.</summary>
    public void SetLiveSlot(TimeOnly? end, DateTimeOffset now, TimeZoneInfo zone)
    {
        lock (gate)
        {
            if (end is not { } until)
            {
                liveSlot = null;
                return;
            }
            var local = TimeZoneInfo.ConvertTime(now, zone);
            var start = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, local.Offset);
            var day = DateOnly.FromDateTime(local.DateTime);
            var candidate = day.ToDateTime(until);
            if (candidate <= local.DateTime)
                candidate = candidate.AddDays(1);
            liveSlot = (start, new DateTimeOffset(candidate, zone.GetUtcOffset(candidate)));
        }
    }

    /// <summary>Grille au format de <c>GET /api/station/{station}/schedule</c> : le créneau de DJ puis la playlist du H24.</summary>
    public SimulatedResponse RespondSchedule(string station, DateTimeOffset now)
    {
        lock (gate)
        {
            if (Outage() is { } outage)
                return outage;
            if (!IsStation(station))
                return new(404, """{"code":404,"message":"Station not found.","success":false}""");
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartArray();
                if (liveSlot is { } slot)
                {
                    WriteEntry(json, 1, "streamer", "Studio AntennaLive", "Émission du soir", slot.Start, slot.End, now);
                    WriteEntry(json, 2, "playlist", "default", "H24", slot.End, slot.End.AddHours(6), now);
                }
                if (fullSchedule)
                {
                    var from = liveSlot?.End.AddHours(6) ?? now.AddHours(-1);
                    string[] names = ["Matinale", "Rock", "Découvertes", "Nuit"];
                    for (int i = 0; i < names.Length; i++)
                        WriteEntry(json, 3 + i, "playlist", names[i], "Playlist", from.AddHours(3 * i), from.AddHours(3 * i + 3), now);
                }
                json.WriteEndArray();
            }
            return new(200, Encoding.UTF8.GetString(buffer.ToArray()));
        }
    }

    /// <summary>
    /// <c>POST /api/station/{station}/nowplaying/update</c> : clé exigée (droit Diffusion chez AzuraCast), champs
    /// <c>title</c> et <c>artist</c> en formulaire.
    /// </summary>
    public SimulatedResponse RespondMetadata(string station, string? presentedKey, string? title, string? artist,
        DateTimeOffset? now = null)
    {
        Interlocked.Increment(ref requests);
        lock (gate)
        {
            if (metadataFailure)
                return new(500, """{"code":500,"message":"Simulated failure","success":false}""");
            if (string.IsNullOrEmpty(presentedKey) || apiKey is not null && !string.Equals(apiKey, presentedKey, StringComparison.Ordinal))
                return new(403, """{"code":403,"message":"Permission denied","success":false}""");
            if (!IsStation(station))
                return new(404, """{"code":404,"message":"Station not found.","success":false}""");
            string text = string.IsNullOrEmpty(artist) ? title ?? "" : $"{artist} - {title}";
            lastMetadata = ("API AzuraCast", text);
            // Comme AzuraCast : un titre identique au précédent n'ajoute pas de ligne.
            if (!historyFailure && liveTitle != (artist ?? "", title ?? ""))
            {
                liveTitle = (artist ?? "", title ?? "");
                history.Add((now ?? DateTimeOffset.UtcNow, text));
            }
            return new(200, """{"success":true,"message":"Metadata updated successfully"}""");
        }
    }

    /// <summary>
    /// <c>GET /admin/metadata?mount=…&amp;mode=updinfo&amp;song=…</c> d'Icecast : authentification Basic, utilisateur admin
    /// ou source, mot de passe exigé s'il est configuré (sinon tout mot de passe non vide).
    /// </summary>
    public SimulatedResponse RespondIcecast(string? mount, string? mode, string? song, string? authorization)
    {
        Interlocked.Increment(ref requests);
        lock (gate)
        {
            if (metadataFailure)
                return new(500, "<iceresponse><message>Simulated failure</message><return>0</return></iceresponse>");
            if (!Authorized(authorization))
                return new(401, "");
            if (mode != "updinfo" || string.IsNullOrEmpty(mount) || mount[0] != '/' || song is null)
                return new(400, "<iceresponse><message>Missing parameter</message><return>0</return></iceresponse>");
            lastMetadata = ("Icecast " + mount, song);
            return new(200, "<iceresponse><message>Metadata update successful</message><return>1</return></iceresponse>");
        }
    }

    private bool Authorized(string? authorization)
    {
        const string prefix = "Basic ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        string decoded;
        try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[prefix.Length..])); }
        catch (FormatException) { return false; }
        int colon = decoded.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
            return false;
        string user = decoded[..colon], password = decoded[(colon + 1)..];
        return user is "admin" or "source" && password.Length > 0 &&
            (icecastPassword is null || string.Equals(icecastPassword, password, StringComparison.Ordinal));
    }

    private SimulatedResponse? Outage() => failure switch
    {
        SimulatedFailure.Timeout => new(0, null, Hang: true),
        SimulatedFailure.Unauthorized => new(401, """{"code":401,"message":"Permission denied","success":false}"""),
        SimulatedFailure.ServerError => new(500, """{"code":500,"message":"Simulated failure","success":false}"""),
        SimulatedFailure.InvalidJson => new(200, """[{"type":"stre"""),
        SimulatedFailure.NotFound => new(404, """{"code":404,"message":"Station not found.","success":false}"""),
        _ => null
    };

    private bool IsStation(string station) => string.Equals(station, Shortcode, StringComparison.Ordinal) || station == "1";

    private static void WriteEntry(Utf8JsonWriter json, int id, string type, string name, string title, DateTimeOffset start,
        DateTimeOffset end, DateTimeOffset now)
    {
        json.WriteStartObject();
        json.WriteNumber("id", id);
        json.WriteString("type", type);
        json.WriteString("name", name);
        json.WriteString("title", title);
        json.WriteString("description", (type == "streamer" ? "Streamer: " : "Playlist: ") + name);
        json.WriteNumber("start_timestamp", start.ToUnixTimeSeconds());
        json.WriteString("start", start.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture));
        json.WriteNumber("end_timestamp", end.ToUnixTimeSeconds());
        json.WriteString("end", end.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture));
        json.WriteBoolean("is_now", start <= now && now < end);
        json.WriteEndObject();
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
        var (artist, title) = liveTitle ?? (current.Artist, current.Title);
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
            WriteSong(json, artist, title);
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
