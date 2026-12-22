using System.Net;
using System.Text.Json;
using AntennaLive.Integrations.OnAirDesk;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class OnAirDeskHttpTransportTests
{
    private static readonly Uri Endpoint = new("https://192.168.1.12");
    private static readonly DateTimeOffset Start = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SendsFullStateWithElapsedComputedAtSendTimeThenMicrophone()
    {
        var handler = new Recorder();
        var clock = new Clock(Start + TimeSpan.FromSeconds(12));
        using var transport = Create(handler, clock);
        var current = new StudioTrack("Titre", "Artiste", TimeSpan.FromSeconds(200), Start, TimeSpan.FromSeconds(8),
            TimeSpan.FromSeconds(10));
        var next = new StudioTrack("Suivant", null, TimeSpan.FromSeconds(180), null, null, null);

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(current, next, true), default));

        Assert.Equal(2, handler.Writes.Count);
        var put = handler.Writes[0];
        Assert.Equal(HttpMethod.Put, put.Method);
        Assert.Equal("https://192.168.1.12/api/connectors/antennalive/state", put.Uri);
        Assert.Equal("Bearer jeton", put.Authorization);
        using var body = JsonDocument.Parse(put.Body);
        var root = body.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        var now = root.GetProperty("nowPlaying");
        Assert.Equal("Titre", now.GetProperty("title").GetString());
        Assert.Equal(200_000, now.GetProperty("durationMs").GetInt64());
        Assert.Equal(12_000, now.GetProperty("elapsedMs").GetInt64());
        Assert.Equal(8_000, now.GetProperty("introMs").GetInt64());
        Assert.Equal(10_000, now.GetProperty("outroMs").GetInt64());
        var upcoming = root.GetProperty("next");
        Assert.Equal("", upcoming.GetProperty("artist").GetString());
        // Schéma NextTrack strict côté OnAir-Desk : un elapsedMs, même nul, est refusé (400).
        Assert.False(upcoming.TryGetProperty("elapsedMs", out _));
        Assert.Equal(["title", "artist", "durationMs", "introMs", "outroMs"],
            upcoming.EnumerateObject().Select(p => p.Name));

        var mic = handler.Writes[1];
        Assert.Equal(HttpMethod.Post, mic.Method);
        Assert.Equal("https://192.168.1.12/api/onair", mic.Uri);
        Assert.Equal("""{"state":"on"}""", mic.Body);
    }

    [Fact]
    public async Task ResendAfterOutageCarriesTheCurrentElapsedTime()
    {
        var handler = new Recorder();
        var clock = new Clock(Start + TimeSpan.FromSeconds(5));
        using var transport = Create(handler, clock);
        var state = new StudioState(new StudioTrack("T", "A", TimeSpan.FromSeconds(60), Start, null, null), null, false);

        await transport.SendAsync(Endpoint, "jeton", state, default);
        clock.Now = Start + TimeSpan.FromSeconds(40);
        await transport.SendAsync(Endpoint, "jeton", state, default);

        long Elapsed(int index)
        {
            using var doc = JsonDocument.Parse(handler.Writes[index].Body);
            return doc.RootElement.GetProperty("nowPlaying").GetProperty("elapsedMs").GetInt64();
        }
        Assert.Equal(5_000, Elapsed(0));
        Assert.Equal(40_000, Elapsed(2));
        Assert.Equal("""{"state":"off"}""", handler.Writes[1].Body);
    }

    [Fact]
    public async Task TrackNotYetStartedIsSentAsUpcomingWithNothingOnAir()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start));
        var cued = new StudioTrack("Prêt", "Artiste", TimeSpan.FromSeconds(200), null, TimeSpan.FromSeconds(8), null);
        var after = new StudioTrack("Après", "Autre", TimeSpan.FromSeconds(180), null, null, null);

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(cued, after, null), default));

        using var body = JsonDocument.Parse(handler.Writes[0].Body);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nowPlaying").ValueKind);
        var upcoming = body.RootElement.GetProperty("next");
        Assert.Equal("Prêt", upcoming.GetProperty("title").GetString());
        Assert.Equal(8_000, upcoming.GetProperty("introMs").GetInt64());
        Assert.False(upcoming.TryGetProperty("elapsedMs", out _));
    }

    [Fact]
    public async Task TextsAndDurationsStayWithinContractBounds()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start + TimeSpan.FromDays(2)));
        var current = new StudioTrack("  " + new string('t', 600), new string('a', 501), TimeSpan.FromDays(2), Start,
            TimeSpan.FromSeconds(-1), null);

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(current, null, null), default));

        using var body = JsonDocument.Parse(handler.Writes[0].Body);
        var now = body.RootElement.GetProperty("nowPlaying");
        Assert.Equal(500, now.GetProperty("title").GetString()!.Length);
        Assert.Equal(500, now.GetProperty("artist").GetString()!.Length);
        Assert.Equal(86_400_000, now.GetProperty("durationMs").GetInt64());
        Assert.Equal(86_400_000, now.GetProperty("elapsedMs").GetInt64());
        Assert.Equal(0, now.GetProperty("introMs").GetInt64());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EscapedUnicodeInBothTracksFitsTheFourKiBEnvelope(int version)
    {
        var handler = new Recorder { Version = version };
        using var transport = Create(handler, new Clock(Start));
        string name = string.Concat(Enumerable.Repeat("\U0001F3B5", 250));
        var track = new StudioTrack(name, name, TimeSpan.FromDays(1), Start, TimeSpan.Zero, TimeSpan.Zero);

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new(track, track, null, true), default));

        string body = Assert.Single(handler.Writes).Body;
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(body), 1, 4096);
        using var document = JsonDocument.Parse(body);
        var title = document.RootElement.GetProperty("nowPlaying").GetProperty("title").GetString()!;
        Assert.NotEmpty(title);
        Assert.StartsWith(title, name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownMicrophoneIsNeverSentAsClosed()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start));

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(null, null, null), default));

        Assert.Single(handler.Writes);
        Assert.Equal(HttpMethod.Put, handler.Writes[0].Method);
        using var body = JsonDocument.Parse(handler.Writes[0].Body);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nowPlaying").ValueKind);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task FailedNegotiationDoesNotSendStateOrMicrophone(HttpStatusCode status)
    {
        var handler = new Recorder { Status = status };
        using var transport = Create(handler, new Clock(Start));

        Assert.False(await transport.SendAsync(Endpoint, "jeton", new StudioState(null, null, true), default));
        Assert.Empty(handler.Writes);
        Assert.False(await transport.ProbeAsync(Endpoint, "jeton", default));
    }

    [Fact]
    public async Task ProbeIsAuthenticatedGetWithoutBody()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start));

        Assert.True(await transport.ProbeAsync(Endpoint, "jeton", default));

        var probe = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, probe.Method);
        Assert.Equal("https://192.168.1.12/api/connectors/antennalive", probe.Uri);
        Assert.Equal("Bearer jeton", probe.Authorization);
    }

    [Fact]
    public async Task V2SendsRenderedPositionAndPauseAndV1StillAcceptsTheSameStudioState()
    {
        var handler = new Recorder { Version = 2 };
        var clock = new Clock(Start) { Timestamp = TimeSpan.FromSeconds(1).Ticks };
        using var transport = Create(handler, clock);
        var track = new StudioTrack("Titre", null, TimeSpan.FromSeconds(50), Start, null, null);
        var next = track with { Title = "Suivant", Started = null };

        await VerifyAsync(17_000, false, true, 16, 0);
        await VerifyAsync(29_000, false, true, 28, 0); // saut avant
        await VerifyAsync(9_000, false, true, 8, 0); // saut retour
        await VerifyAsync(9_500, true, true, 9.5, 0);
        clock.Timestamp += TimeSpan.FromSeconds(30).Ticks;
        clock.Now += TimeSpan.FromHours(2);
        await VerifyAsync(9_500, true, false, 9.5, 0);
        await VerifyAsync(8_500, true, false, 8.5, 30); // nouvelle position en pause
        await VerifyAsync(9_500, false, false, 9.5, 31); // reprise

        handler.Version = 1;
        await VerifyAsync(9_500, true, true, 9.5, 30);
        Assert.Equal(8, handler.Requests.Count(request => request.Method == HttpMethod.Get));

        async Task VerifyAsync(long elapsed, bool paused, bool live, double positionSeconds, double observedSeconds)
        {
            var playback = new StudioPlayback(TimeSpan.FromSeconds(positionSeconds), TimeSpan.FromSeconds(observedSeconds).Ticks, paused);
            Assert.True(await transport.SendAsync(Endpoint, "jeton",
                new(track with { Playback = playback }, next, null, live), default));
            using var json = JsonDocument.Parse(handler.Writes.Last().Body);
            var root = json.RootElement;
            Assert.Equal(handler.Version, root.GetProperty("version").GetInt32());
            Assert.Equal(elapsed, root.GetProperty("nowPlaying").GetProperty("elapsedMs").GetInt64());
            Assert.False(root.GetProperty("next").TryGetProperty("paused", out _));
            if (handler.Version == 2)
            {
                Assert.Equal(live, root.GetProperty("live").GetBoolean());
                Assert.Equal(paused, root.GetProperty("nowPlaying").GetProperty("paused").GetBoolean());
            }
            else
            {
                Assert.False(root.TryGetProperty("live", out _));
                Assert.False(root.GetProperty("nowPlaying").TryGetProperty("paused", out _));
            }
        }
    }

    [Fact]
    public async Task V2SendsOffAirWithoutATrackAndMicrophoneOnSeparately()
    {
        var handler = new Recorder { Version = 2 };
        using var transport = Create(handler, new Clock(Start));

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new(null, null, true, false), default));

        Assert.Equal(2, handler.Writes.Count);
        using var json = JsonDocument.Parse(handler.Writes[0].Body);
        Assert.False(json.RootElement.GetProperty("live").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("nowPlaying").ValueKind);
        Assert.Equal("""{"state":"on"}""", handler.Writes[1].Body);
    }

    [Fact]
    public async Task ARejectedPutIsNotRetriedWithV1WithoutAdvertisingV1()
    {
        var handler = new Recorder { Version = 2, PutStatus = HttpStatusCode.BadRequest };
        using var transport = Create(handler, new Clock(Start));
        Assert.False(await transport.SendAsync(Endpoint, "jeton", new(null, null, true), default));
        Assert.Equal(HttpMethod.Put, Assert.Single(handler.Writes).Method);
        handler.Version = 1;
        handler.PutStatus = HttpStatusCode.NoContent;
        Assert.True(await transport.SendAsync(Endpoint, "jeton", new(null, null, true), default));
        using var json = JsonDocument.Parse(handler.Writes[1].Body);
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task V3IncludesOnlyTheCurrentLineFromThisServer(int version, bool sameOrigin)
    {
        var handler = new Recorder { Version = version };
        using var transport = Create(handler, new Clock(Start));
        string opaque = new('é', 100);
        var track = new StudioTrack(new string('é', 500), new string('é', 500), TimeSpan.FromSeconds(30), Start, null, null)
        {
            OnAirDesk = new(sameOrigin ? Endpoint.GetLeftPart(UriPartial.Authority) : "https://other.lan", opaque, opaque),
            Playback = new(TimeSpan.FromSeconds(7), 0, true)
        };
        Assert.True(await transport.SendAsync(Endpoint, "jeton", new(track, track, null, true), default));
        string body = Assert.Single(handler.Writes).Body;
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(body) <= 4096);
        using var json = JsonDocument.Parse(body);
        var current = json.RootElement.GetProperty("nowPlaying");
        Assert.Equal(version, json.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(version == 3 && sameOrigin, current.TryGetProperty("rundownItem", out var item));
        if (version == 3 && sameOrigin)
        {
            Assert.Equal(opaque, item.GetProperty("rundownId").GetString());
            Assert.Equal(opaque, item.GetProperty("itemId").GetString());
            Assert.True(current.GetProperty("paused").GetBoolean());
            Assert.True(json.RootElement.GetProperty("live").GetBoolean());
        }
        Assert.False(json.RootElement.GetProperty("next").TryGetProperty("rundownItem", out _));
    }

    [Fact]
    public async Task ReadsTheStudioRundownAndValidatesDistinctIds()
    {
        const string body = """
            {"id":"42","name":"Matinale","airDate":"2026-12-19","targetEndAt":"2026-12-19T10:00:00.000Z","items":[
              {"id":"a","kind":"audio","title":"Jingle","artist":null,"durationMs":1234,"cut":true},
              {"id":"b","kind":"audio","title":"Jingle","artist":null,"durationMs":1234,"cut":false}
            ]}
            """;
        var handler = new Recorder { ResponseBody = body };
        using var transport = Create(handler, new Clock(Start));
        var rundown = Assert.IsType<OnAirDeskRundown>(await transport.ReadRundownAsync(Endpoint, "jeton", default));
        Assert.Equal("42", rundown.Id);
        Assert.Equal(new DateOnly(2026, 12, 19), rundown.AirDate);
        Assert.Equal(DateTimeOffset.Parse("2026-12-19T10:00:00Z"), rundown.TargetEndAt);
        Assert.Equal(["a", "b"], rundown.Items.Select(item => item.Id));
        Assert.True(rundown.Items[0].Cut);
        var read = Assert.Single(handler.Requests);
        Assert.Equal(new Uri(Endpoint, OnAirDeskHttpTransport.RundownPath).AbsoluteUri, read.Uri);
        Assert.Equal("Bearer jeton", read.Authorization);

        handler.ResponseBody = body.Replace("\"b\"", "\"a\"", StringComparison.Ordinal);
        await Assert.ThrowsAsync<JsonException>(() => transport.ReadRundownAsync(Endpoint, "jeton", default));
        handler.Status = HttpStatusCode.NotFound;
        handler.ResponseBody = """{"error":"rundown_not_found"}""";
        Assert.Null(await transport.ReadRundownAsync(Endpoint, "jeton", default));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, null, OnAirDeskPlayResult.Accepted)]
    [InlineData(HttpStatusCode.Conflict, "event_conflict", OnAirDeskPlayResult.Conflict)]
    [InlineData(HttpStatusCode.NotFound, "rundown_item_not_found", OnAirDeskPlayResult.UnknownItem)]
    [InlineData(HttpStatusCode.NotFound, null, OnAirDeskPlayResult.Retry)]
    [InlineData(HttpStatusCode.TooManyRequests, "too_many_requests", OnAirDeskPlayResult.Retry)]
    public async Task PlaySendsTheOriginalTimeAndDistinguishesPermanentFailures(HttpStatusCode status, string? code,
        OnAirDeskPlayResult expected)
    {
        var handler = new Recorder { PutStatus = status, ResponseBody = code is null ? null : $$"""{"error":"{{code}}"}""" };
        using var transport = Create(handler, new Clock(Start.AddHours(1)));
        var play = new OnAirDeskPlay(Guid.NewGuid(), "42", "b",
            new DateTimeOffset(2026, 12, 19, 11, 15, 12, 345, TimeSpan.FromHours(1)).AddTicks(7200));
        Assert.Equal(expected, await transport.SendPlayAsync(Endpoint, "jeton", play, default));
        var write = Assert.Single(handler.Writes);
        Assert.EndsWith("/plays/" + play.EventId.ToString("D"), write.Uri);
        Assert.Equal("Bearer jeton", write.Authorization);
        Assert.Equal("""{"rundownId":"42","itemId":"b","startedAt":"2026-12-19T10:15:12.345Z"}""", write.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task CatalogUsesItsOwnRouteWithoutNegotiatingTheStateVersion(HttpStatusCode status)
    {
        var handler = new Recorder { PutStatus = status };
        using var transport = Create(handler, new Clock(Start));
        Assert.Equal(status, await transport.PublishCatalogAsync(Endpoint, "jeton",
            OnAirDeskCatalog.Encode([], default), default));
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, request.Method);
        Assert.EndsWith("/api/connectors/antennalive/catalog", request.Uri);
        Assert.Equal("Bearer jeton", request.Authorization);
        Assert.Equal("""{"version":1,"tracks":[]}""", request.Body);
    }

    [Theory]
    [InlineData("""{"ok":true,"version":3}""", 1)]
    [InlineData("""{"ok":true,"version":3,"catalogVersion":2}""", 2)]
    public async Task TheProbeAnnouncesTheCatalogueVersion(string hello, int expected)
    {
        using var transport = Create(new Recorder { ResponseBody = hello }, new Clock(Start));
        Assert.Equal((HttpStatusCode.OK, expected), await transport.ReadCatalogVersionAsync(Endpoint, "jeton", default));
    }

    private static OnAirDeskHttpTransport Create(Recorder handler, TimeProvider clock) =>
        new(clock, _ => new HttpClient(handler, disposeHandler: false));

    private sealed record Seen(HttpMethod Method, string Uri, string? Authorization, string Body);

    private sealed class Recorder : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];
        public List<Seen> Writes => Requests.Where(request => request.Method != HttpMethod.Get).ToList();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode PutStatus { get; set; } = HttpStatusCode.NoContent;
        public int Version { get; set; } = 1;
        public string? ResponseBody { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
            Requests.Add(new Seen(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            if (ResponseBody is { } response)
                return new HttpResponseMessage(request.Method == HttpMethod.Put ? PutStatus : Status)
                { Content = new StringContent(response) };
            if (request.Method == HttpMethod.Get && Status == HttpStatusCode.OK)
                return new HttpResponseMessage(Status) { Content = System.Net.Http.Json.JsonContent.Create(new { ok = true, version = Version }) };
            return new HttpResponseMessage(request.Method == HttpMethod.Put ? PutStatus : Status);
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public long Timestamp { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }
}
