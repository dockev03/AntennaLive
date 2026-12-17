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

        Assert.Equal(2, handler.Requests.Count);
        var put = handler.Requests[0];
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

        var mic = handler.Requests[1];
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
            using var doc = JsonDocument.Parse(handler.Requests[index].Body);
            return doc.RootElement.GetProperty("nowPlaying").GetProperty("elapsedMs").GetInt64();
        }
        Assert.Equal(5_000, Elapsed(0));
        Assert.Equal(40_000, Elapsed(2));
        Assert.Equal("""{"state":"off"}""", handler.Requests[1].Body);
    }

    [Fact]
    public async Task TrackNotYetStartedIsSentAsUpcomingWithNothingOnAir()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start));
        var cued = new StudioTrack("Prêt", "Artiste", TimeSpan.FromSeconds(200), null, TimeSpan.FromSeconds(8), null);
        var after = new StudioTrack("Après", "Autre", TimeSpan.FromSeconds(180), null, null, null);

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(cued, after, null), default));

        using var body = JsonDocument.Parse(handler.Requests[0].Body);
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

        using var body = JsonDocument.Parse(handler.Requests[0].Body);
        var now = body.RootElement.GetProperty("nowPlaying");
        Assert.Equal(500, now.GetProperty("title").GetString()!.Length);
        Assert.Equal(500, now.GetProperty("artist").GetString()!.Length);
        Assert.Equal(86_400_000, now.GetProperty("durationMs").GetInt64());
        Assert.Equal(86_400_000, now.GetProperty("elapsedMs").GetInt64());
        Assert.Equal(0, now.GetProperty("introMs").GetInt64());
    }

    [Fact]
    public async Task UnknownMicrophoneIsNeverSentAsClosed()
    {
        var handler = new Recorder();
        using var transport = Create(handler, new Clock(Start));

        Assert.True(await transport.SendAsync(Endpoint, "jeton", new StudioState(null, null, null), default));

        Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Put, handler.Requests[0].Method);
        using var body = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("nowPlaying").ValueKind);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task RejectedStateIsReportedAsNotDeliveredAndMicrophoneIsNotSent(HttpStatusCode status)
    {
        var handler = new Recorder { Status = status };
        using var transport = Create(handler, new Clock(Start));

        Assert.False(await transport.SendAsync(Endpoint, "jeton", new StudioState(null, null, true), default));
        Assert.Single(handler.Requests);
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

    private static OnAirDeskHttpTransport Create(Recorder handler, TimeProvider clock) =>
        new(clock, _ => new HttpClient(handler, disposeHandler: false));

    private sealed record Seen(HttpMethod Method, string Uri, string? Authorization, string Body);

    private sealed class Recorder : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
            Requests.Add(new Seen(request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(Status);
        }
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
