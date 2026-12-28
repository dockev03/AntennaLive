using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Faux portail écrit d'après studio-v1.openapi.json : association, hello, plan avec ETag, sons avec Range, passages, état,
/// messages avec ETag, « Vu » et marqueurs.</summary>
internal sealed class FakePortal(ManualTime time) : HttpMessageHandler
{
    public const string Code = "ABCD-EFGH";
    public const string Token = "fake-device-token";

    private readonly Dictionary<Guid, byte[]> sounds = [];
    private readonly Dictionary<Guid, byte[]> served = [];
    private readonly Dictionary<string, object[]> rundowns = [];
    private object[] items = [];
    private long revision;

    public bool Online { get; set; } = true;
    public bool Revoked { get; set; }
    public string Kind { get; set; } = "antenna_live";
    /// <summary>Avance de l'horloge du serveur sur celle du PC.</summary>
    public TimeSpan ServerAhead { get; set; }
    /// <summary>Coupe le prochain téléchargement après ce nombre d'octets.</summary>
    public int? CutAfter { get; set; }
    /// <summary>Durée de la fenêtre des écrans à une heure choisie.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromMinutes(15);
    /// <summary>Détenteur donné aux écrans créés ensuite (« Un seul détenteur »), nul pour un écran sans détenteur.</summary>
    public string? Air { get; set; } = "studio";
    /// <summary>
    /// Le portail partage lui-même les écrans, comme le vrai : tout est au H24 jusqu'à <c>live: true</c>, qui confie au studio
    /// ceux des 4 h à venir ; <c>live: false</c>, file vide, rend au H24 ceux qui n'ont pas commencé.
    /// </summary>
    public bool SharesAir { get; set; }
    /// <summary>Fin de validité des sons d'écran, nulle par défaut.</summary>
    public Dictionary<Guid, DateTimeOffset> Expiry { get; } = [];
    /// <summary>Écrans déjà partis dans AzuraCast : ils restent au H24 pendant le direct.</summary>
    public HashSet<Guid> KeptByH24 { get; } = [];
    private readonly HashSet<Guid> entrusted = [];
    public string? PlanOverride { get; set; }
    public List<string> Requests { get; } = [];
    public List<long?> Ranges { get; } = [];
    public int NotModified { get; private set; }
    public int RundownsNotModified { get; private set; }

    /// <summary>Passages enregistrés, par événement, avec leur corps exact.</summary>
    public Dictionary<Guid, string> Plays { get; } = [];
    public List<JsonElement> States { get; } = [];
    /// <summary>« play » ou « state » dans l'ordre d'arrivée.</summary>
    public List<string> Order { get; } = [];
    /// <summary>Réponse forcée à un passage, nulle pour le traitement normal.</summary>
    public Func<Guid, HttpStatusCode?>? PlayAnswer { get; set; }
    /// <summary>Le passage est enregistré mais la réponse se perd.</summary>
    public bool LoseNextAnswer { get; set; }

    /// <summary>Archive de l'antenne (ANI-14) : périodes lisibles et messages de repli.</summary>
    public List<(DateTimeOffset Start, DateTimeOffset End)> ArchiveSpans { get; } = [];
    public List<(DateTimeOffset Start, DateTimeOffset End)> ArchiveFallbacks { get; } = [];
    /// <summary>MP3 servi pour toute période.</summary>
    public byte[] ArchiveSound { get; set; } = [];
    /// <summary>Réponse forcée aux routes de l'archive.</summary>
    public HttpStatusCode? ArchiveAnswer { get; set; }
    /// <summary>Périodes dont le son a été demandé.</summary>
    public List<string> ArchiveListened { get; } = [];

    private HttpResponseMessage Archive(string route, string query)
    {
        if (ArchiveAnswer is { } answer)
            return Problem(answer, "refused");
        var bounds = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => DateTimeOffset.Parse(part.Split('=')[1], System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        if (route == "archive/audio")
        {
            ArchiveListened.Add(query);
            var audio = new HttpResponseMessage { Content = new ByteArrayContent(ArchiveSound) };
            audio.Content.Headers.ContentType = new("audio/mpeg");
            return audio;
        }
        (DateTimeOffset, DateTimeOffset)[] Clip(List<(DateTimeOffset Start, DateTimeOffset End)> periods) => bounds.Length < 2 ? [] :
            [.. periods.Where(p => p.End > bounds[0] && p.Start < bounds[1]).Select(p =>
                (p.Start > bounds[0] ? p.Start : bounds[0], p.End < bounds[1] ? p.End : bounds[1]))];
        return Json(new
        {
            version = 1,
            oldest = ArchiveSpans.Count == 0 ? (DateTimeOffset?)null : ArchiveSpans.Min(p => p.Start),
            newest = ArchiveSpans.Count == 0 ? (DateTimeOffset?)null : ArchiveSpans.Max(p => p.End),
            spans = Clip(ArchiveSpans).Select(p => new { start = p.Item1, end = p.Item2 }),
            gaps = Clip(ArchiveFallbacks).Select(p => new { start = p.Item1, end = p.Item2, cause = "fallback" })
        });
    }

    private object[] messages = [];
    private readonly HashSet<Guid> knownMessages = [];

    public int InboxReads { get; private set; }
    public int InboxNotModified { get; private set; }
    /// <summary>« Vu » reçus, dans l'ordre.</summary>
    public List<Guid> Seen { get; } = [];
    /// <summary>Marqueurs enregistrés, avec leur corps exact.</summary>
    public Dictionary<Guid, string> Markers { get; } = [];
    public int MarkerRequests { get; private set; }
    public Func<Guid, HttpStatusCode?>? MarkerAnswer { get; set; }

    public object Message(Guid id, string change, long messageRevision, DateTimeOffset dueAt, string label = "La chronique éco",
        DateTimeOffset? seenAt = null, string type = "plan_change") => new
        {
            id,
            type,
            change,
            planItemId = Guid.NewGuid(),
            label,
            dueAt,
            windowEnd = dueAt + Window,
            createdAt = time.GetUtcNow(),
            revision = messageRevision,
            seenAt
        };

    public void PublishInbox(params object[] published)
    {
        messages = published;
        foreach (var message in published)
            knownMessages.Add(JsonSerializer.SerializeToElement(message).GetProperty("id").GetGuid());
    }

    public void ForgetMessages() => knownMessages.Clear();

    public int MediaRequests(Guid id) => Requests.Count(r => r.EndsWith($"media/{id:D}", StringComparison.Ordinal));

    /// <summary>Son annoncé avec l'empreinte de <paramref name="content"/> ; <paramref name="actual"/> est ce qui est servi.</summary>
    public Guid AddSound(byte[] content, byte[]? actual = null)
    {
        var id = Guid.NewGuid();
        sounds[id] = content;
        served[id] = actual ?? content;
        return id;
    }

    public void Repair(Guid id) => served[id] = sounds[id];

    public object Screen(params Guid[] media) => new
    {
        id = Guid.NewGuid(),
        kind = "ad_break",
        air = Air,
        label = "Écran 7h20",
        dueAt = "2027-01-11T06:20:00Z",
        windowEnd = "2027-01-11T06:35:00Z",
        mode = "soft",
        locked = true,
        intro = (string?)null,
        champInconnu = 1,
        media = media.Select((id, position) => new
        {
            id,
            position,
            role = "spot",
            title = "Spot",
            artist = (string?)null,
            durationMs = 30000,
            sha256 = Convert.ToHexStringLower(SHA256.HashData(sounds[id]))
        }).ToArray()
    };

    /// <summary>Écran à une heure choisie, avec la fenêtre <see cref="Window"/>.</summary>
    public object Screen(Guid id, DateTimeOffset dueAt, string mode, params (Guid Sound, string Role, double Seconds)[] media) => new
    {
        id,
        kind = "ad_break",
        air = Air,
        label = "Écran",
        dueAt,
        windowEnd = dueAt + Window,
        mode,
        locked = true,
        intro = (string?)null,
        media = media.Select((sound, position) => new
        {
            id = sound.Sound,
            position,
            role = sound.Role,
            title = $"{sound.Role} {position}",
            artist = (string?)null,
            durationMs = (int)(sound.Seconds * 1000),
            sha256 = Convert.ToHexStringLower(SHA256.HashData(sounds[sound.Sound])),
            expiresAt = Expiry.TryGetValue(sound.Sound, out var expiry) ? expiry : (DateTimeOffset?)null
        }).ToArray()
    };

    /// <summary>Chronique ou secours du plan : un son par identifiant.</summary>
    public object Chronicle(Guid id, string kind, DateTimeOffset dueAt, DateTimeOffset? expiresAt, params Guid[] media) =>
        Chronicle(id, kind, "soft", dueAt, expiresAt, media);

    public object Chronicle(Guid id, string kind, string mode, DateTimeOffset dueAt, DateTimeOffset? expiresAt, params Guid[] media) => new
    {
        id,
        kind,
        label = "Chronique cinéma",
        dueAt,
        windowEnd = dueAt + Window,
        mode,
        locked = false,
        intro = "Place au cinéma.",
        media = media.Select((sound, position) => new
        {
            id = sound,
            position,
            role = "segment",
            title = "Cinéma",
            artist = (string?)null,
            durationMs = 90000,
            sha256 = Hash(sound),
            expiresAt
        }).ToArray()
    };

    /// <summary>Ligne d'un conducteur du portail.</summary>
    public object Line(Guid id, string type, string label, Guid? planItemId = null, Guid? sound = null, int seconds = 0,
        DateTimeOffset? fixedAt = null, bool toCut = false, string? artist = null) => new
        {
            id,
            type,
            label,
            artist,
            durationSeconds = seconds,
            fixedAt,
            toCut,
            planItemId,
            sound = sound is { } free
            ? new { id = free, role = "segment", durationMs = 60000, sha256 = Hash(free), expiresAt = "2030-01-01T00:00:00Z" }
            : null
        };

    public object Show(Guid id, DateTimeOffset start, bool orphan, params object[] lines) => Show(id, id, start, orphan, lines);

    public object Show(Guid id, Guid blockKey, DateTimeOffset start, bool orphan, params object[] lines) => new
    {
        id,
        blockKey,
        show = "La Matinale",
        kind = "live",
        start,
        end = start.AddHours(2),
        orphan,
        lines
    };

    public void PublishRundowns(DateOnly date, params object[] shows) => rundowns[date.ToString("yyyy-MM-dd")] = shows;

    private string Hash(Guid sound) => Convert.ToHexStringLower(SHA256.HashData(sounds[sound]));

    public void Publish(params object[] screens)
    {
        items = screens;
        revision++;
    }

    private JsonNode[] Items() => [.. items.Select(item =>
    {
        var node = JsonSerializer.SerializeToNode(item)!;
        if (SharesAir && (string?)node["kind"] == "ad_break")
            node["air"] = entrusted.Contains(node["id"]!.GetValue<Guid>()) ? "studio" : "h24";
        return node;
    })];

    private void ShareAir(bool live, int pendingPlays)
    {
        if (!SharesAir || (!live && pendingPlays > 0))
            return;
        var before = entrusted.ToHashSet();
        if (live)
        {
            var limit = time.GetUtcNow() + TimeSpan.FromHours(4);
            entrusted.UnionWith(items.Select(item => JsonSerializer.SerializeToElement(item))
                .Where(item => item.GetProperty("kind").GetString() == "ad_break" && item.GetProperty("dueAt").GetDateTimeOffset() <= limit)
                .Select(item => item.GetProperty("id").GetGuid()).Where(id => !KeptByH24.Contains(id)));
        }
        else
        {
            // Une preuve reçue vaut écran commencé.
            var started = Plays.Values.Select(body => JsonDocument.Parse(body).RootElement.GetProperty("planItemId"))
                .Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetGuid()).ToHashSet();
            entrusted.IntersectWith(started);
        }
        if (!before.SetEquals(entrusted))
            revision++;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!Online)
            throw new HttpRequestException("coupure");
        string path = request.RequestUri!.AbsolutePath;
        Requests.Add(path);
        Assert.StartsWith("/api/studio/v1/", path, StringComparison.Ordinal);
        string route = path["/api/studio/v1/".Length..];
        if (route == "pair")
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return body.Contains(Code, StringComparison.Ordinal)
                ? Json(new { token = Token, deviceId = Guid.NewGuid(), name = "Studio", kind = Kind })
                : Problem(HttpStatusCode.BadRequest, "pairing_invalid");
        }
        if (Revoked || request.Headers.Authorization is not { Scheme: "Bearer", Parameter: Token })
            return Problem(HttpStatusCode.Unauthorized, "unauthenticated");
        if (route == "hello")
            return Json(new { version = "1", serverTime = time.GetUtcNow() + ServerAhead, stationName = "Radio Test" });
        if (route == "plan")
        {
            string json = PlanOverride ?? JsonSerializer.Serialize(new { version = 1, revision, items = Items() });
            var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))}\"");
            if (request.Headers.IfNoneMatch.Contains(etag))
            {
                NotModified++;
                return new(HttpStatusCode.NotModified);
            }
            var response = new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            response.Headers.ETag = etag;
            return response;
        }
        if (route.StartsWith("rundowns/", StringComparison.Ordinal))
        {
            string date = route["rundowns/".Length..];
            string json = JsonSerializer.Serialize(new { version = 1, date, rundowns = rundowns.GetValueOrDefault(date, []) });
            var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))}\"");
            if (request.Headers.IfNoneMatch.Contains(etag))
            {
                RundownsNotModified++;
                return new(HttpStatusCode.NotModified);
            }
            var response = new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            response.Headers.ETag = etag;
            return response;
        }
        if (route == "state")
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Order.Add("state");
            var state = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
            States.Add(state);
            ShareAir(state.GetProperty("live").GetBoolean(), state.GetProperty("pendingPlays").GetInt32());
            return new(HttpStatusCode.NoContent);
        }
        if (route == "inbox")
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            InboxReads++;
            string json = JsonSerializer.Serialize(new { version = 1, messages });
            var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)))}\"");
            if (request.Headers.IfNoneMatch.Contains(etag))
            {
                InboxNotModified++;
                return new(HttpStatusCode.NotModified);
            }
            var response = new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            response.Headers.ETag = etag;
            return response;
        }
        if (route.StartsWith("inbox/", StringComparison.Ordinal))
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.EndsWith("/seen", route, StringComparison.Ordinal);
            var message = Guid.Parse(route.Split('/')[1]);
            if (!knownMessages.Contains(message))
                return Problem(HttpStatusCode.NotFound, "not_found");
            Seen.Add(message);
            return new(HttpStatusCode.NoContent);
        }
        if (route.StartsWith("events/", StringComparison.Ordinal))
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            return Marker(Guid.Parse(route["events/".Length..]), await request.Content!.ReadAsStringAsync(cancellationToken));
        }
        if (route.StartsWith("plays/", StringComparison.Ordinal))
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            return Play(Guid.Parse(route["plays/".Length..]), await request.Content!.ReadAsStringAsync(cancellationToken));
        }
        if (route is "archive" or "archive/audio")
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            return Archive(route, request.RequestUri.Query);
        }
        var id = Guid.Parse(route["media/".Length..]);
        var content = served[id];
        long? from = request.Headers.Range?.Ranges.Single().From;
        Ranges.Add(from);
        if (from >= content.Length)
            return new(HttpStatusCode.RequestedRangeNotSatisfiable);
        var bytes = content.AsSpan((int)(from ?? 0)).ToArray();
        Stream stream = new MemoryStream(bytes);
        if (CutAfter is { } cut)
        {
            CutAfter = null;
            stream = new CutStream(bytes[..cut]);
        }
        var media = new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        {
            Content = new StreamContent(stream)
        };
        media.Content.Headers.ContentType = new("audio/wav");
        if (from is { } start)
            media.Content.Headers.ContentRange = new(start, content.Length - 1, content.Length);
        return media;
    }

    private HttpResponseMessage Play(Guid id, string body)
    {
        Order.Add("play");
        if (PlayAnswer?.Invoke(id) is { } forced)
            return Problem(forced, "forced");
        var play = JsonDocument.Parse(body).RootElement;
        bool planned = play.GetProperty("planItemId").ValueKind != JsonValueKind.Null;
        bool valid = planned
            ? play.GetProperty("mediaId").TryGetGuid(out _) && play.GetProperty("mediaPosition").GetInt32() >= 0
            : play.GetProperty("title").GetString() is { Length: > 0 } && play.GetProperty("artist").GetString() is not null;
        if (!valid || play.GetProperty("endedAt").GetDateTimeOffset() < play.GetProperty("startedAt").GetDateTimeOffset())
            return Problem(HttpStatusCode.BadRequest, "invalid_request");
        if (Plays.TryGetValue(id, out var known) && known != body)
            return Problem(HttpStatusCode.Conflict, "event_conflict");
        Plays[id] = body;
        if (LoseNextAnswer)
        {
            LoseNextAnswer = false;
            throw new HttpRequestException("réponse perdue");
        }
        return new(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage Marker(Guid id, string body)
    {
        Order.Add("marker");
        MarkerRequests++;
        if (MarkerAnswer?.Invoke(id) is { } forced)
            return Problem(forced, "forced");
        var marker = JsonDocument.Parse(body).RootElement;
        if (marker.GetProperty("type").GetString() != "marker")
            return Problem(HttpStatusCode.BadRequest, "invalid_request");
        if (marker.GetProperty("at").GetDateTimeOffset() > time.GetUtcNow() + ServerAhead + TimeSpan.FromMinutes(5))
            return Problem(HttpStatusCode.UnprocessableEntity, "clock_skew");
        if (Markers.TryGetValue(id, out var known) && known != body)
            return Problem(HttpStatusCode.Conflict, "event_conflict");
        Markers[id] = body;
        if (LoseNextAnswer)
        {
            LoseNextAnswer = false;
            throw new HttpRequestException("réponse perdue");
        }
        return new(HttpStatusCode.NoContent);
    }

    private static HttpResponseMessage Json(object value) =>
        new() { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Problem(HttpStatusCode status, string code) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { code }), Encoding.UTF8, "application/problem+json")
    };

    /// <summary>Rend le début du fichier, puis la connexion tombe.</summary>
    private sealed class CutStream(byte[] head) : MemoryStream(head)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await base.ReadAsync(buffer, cancellationToken);
            return read > 0 ? read : throw new IOException("coupure");
        }
    }
}
