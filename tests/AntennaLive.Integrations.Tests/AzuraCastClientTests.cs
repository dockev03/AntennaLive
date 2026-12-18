using System.Net;
using System.Text;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Tools.AzuraCast;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Client Now Playing AzuraCast (AZC-02, AZC-06), contre le simulateur de tools/ sans réseau.</summary>
public sealed class AzuraCastClientTests
{
    private static readonly Uri Endpoint = new("https://192.168.1.20");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReadsNowPlayingListenersNextAndLiveFromTheSimulator()
    {
        var station = new SimulatedStation("radio");
        using var client = Create(station, out var bridge);

        var result = await client.GetNowPlayingAsync(Endpoint, "radio", null, default);

        Assert.Equal(AzuraCastFetchStatus.Ok, result.Status);
        var playing = result.NowPlaying!;
        Assert.True(playing.IsOnline);
        Assert.Equal("Radio simulée", playing.StationName);
        Assert.Equal(12, playing.Listeners);
        Assert.Equal(new AzuraCastSong("Premier titre H24", "Artiste Un"), playing.Current);
        Assert.Equal(new AzuraCastSong("Deuxième titre H24", "Artiste Deux"), playing.Next);
        Assert.Equal(TimeSpan.FromSeconds(212), playing.CurrentDuration);
        Assert.Equal(Now, playing.CurrentPlayedAt);
        Assert.False(playing.IsLive);
        Assert.Equal("https://192.168.1.20/api/nowplaying/radio", bridge.LastUri);
        Assert.Null(bridge.LastKey);

        Assert.NotNull(SimulatorCommands.Execute(station, "direct 1", Now));
        SimulatorCommands.Execute(station, "auditeurs 40", Now);
        SimulatorCommands.Execute(station, "suivant", Now + TimeSpan.FromMinutes(3));
        playing = (await client.GetNowPlayingAsync(Endpoint, "radio", null, default)).NowPlaying!;
        Assert.True(playing.IsLive);
        Assert.Equal("Studio AntennaLive", playing.StreamerName);
        Assert.Equal(Now, playing.LiveSince);
        Assert.Equal(40, playing.Listeners);
        Assert.Equal("Deuxième titre H24", playing.Current?.Title);
    }

    [Fact]
    public async Task ApiKeyGoesOnlyInTheHeaderAndAWrongKeyIsRefused()
    {
        var station = new SimulatedStation("radio", "cle-test");
        using var client = Create(station, out var bridge);

        Assert.Equal(AzuraCastFetchStatus.Unauthorized, (await client.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);
        Assert.Equal(AzuraCastFetchStatus.Unauthorized, (await client.GetNowPlayingAsync(Endpoint, "radio", "autre", default)).Status);
        Assert.Equal(AzuraCastFetchStatus.Ok, (await client.GetNowPlayingAsync(Endpoint, "radio", "cle-test", default)).Status);
        Assert.Equal("cle-test", bridge.LastKey);
        Assert.DoesNotContain("cle-test", bridge.LastUri);
    }

    [Theory]
    [InlineData("panne 401", AzuraCastFetchStatus.Unauthorized)]
    [InlineData("panne 404", AzuraCastFetchStatus.NotFound)]
    [InlineData("panne 500", AzuraCastFetchStatus.ServerError)]
    [InlineData("panne json", AzuraCastFetchStatus.InvalidResponse)]
    public async Task SimulatedFailuresBecomeStatusesNotExceptions(string command, AzuraCastFetchStatus expected)
    {
        var station = new SimulatedStation("radio");
        using var client = Create(station, out _);
        SimulatorCommands.Execute(station, command, Now);

        Assert.Equal(expected, (await client.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);

        SimulatorCommands.Execute(station, "reprise", Now);
        Assert.Equal(AzuraCastFetchStatus.Ok, (await client.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);
    }

    [Fact]
    public async Task SimulatedTimeoutWaitsUntilCancelled()
    {
        var station = new SimulatedStation("radio");
        using var client = Create(station, out _);
        SimulatorCommands.Execute(station, "panne délai", Now);
        using var cancel = new CancellationTokenSource();
        var pending = client.GetNowPlayingAsync(Endpoint, "radio", null, cancel.Token);
        Assert.False(pending.IsCompleted);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task UnknownStationIsNotFound()
    {
        using var client = Create(new SimulatedStation("radio"), out _);
        Assert.Equal(AzuraCastFetchStatus.NotFound, (await client.GetNowPlayingAsync(Endpoint, "autre", null, default)).Status);
    }

    [Fact]
    public async Task RedirectOversizedBodyAndNetworkFailureAreHandled()
    {
        using (var redirect = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
                   new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://8.8.8.8/") } }))))
            Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await redirect.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);

        var huge = "{\"x\":\"" + new string('a', AzuraCastHttpClient.MaxResponseBytes) + "\"}";
        using (var oversized = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
                   new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(huge, Encoding.UTF8, "application/json") }))))
            Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await oversized.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);

        using var down = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ => throw new HttpRequestException("refusé"))));
        Assert.Equal(AzuraCastFetchStatus.Unreachable, (await down.GetNowPlayingAsync(Endpoint, "radio", null, default)).Status);
    }

    [Theory]
    [InlineData("https://8.8.8.8", "radio")]
    [InlineData("http://192.168.1.20", "radio")]
    [InlineData("https://192.168.1.20", "../admin")]
    [InlineData("https://192.168.1.20", "")]
    public async Task PublicAddressPlainHttpOrOddStationSendNothing(string address, string station)
    {
        int sent = 0;
        using var client = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await client.GetNowPlayingAsync(new Uri(address), station, null, default)).Status);
        Assert.Equal(0, sent);
    }

    [Fact]
    public void ParserToleratesMissingFieldsAndFallsBackToSongText()
    {
        var minimal = AzuraCastNowPlayingParser.Parse("{}"u8.ToArray())!;
        Assert.False(minimal.IsOnline);
        Assert.False(minimal.IsLive);
        Assert.Null(minimal.Current);
        Assert.Null(minimal.Listeners);

        var older = AzuraCastNowPlayingParser.Parse("""
            {"listeners":{"current":7},"live":{"is_live":true,"streamer_name":"","broadcast_start":null},
             "now_playing":{"played_at":0,"duration":"long","song":{"text":"Artiste - Titre","title":"","artist":null}},
             "playing_next":null,"is_online":true}
            """u8.ToArray())!;
        Assert.Equal(7, older.Listeners);
        Assert.True(older.IsLive);
        Assert.Null(older.StreamerName);
        Assert.Null(older.LiveSince);
        Assert.Equal(new AzuraCastSong("Artiste - Titre", ""), older.Current);
        Assert.Null(older.CurrentPlayedAt);
        Assert.Null(older.CurrentDuration);
        Assert.Null(older.Next);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[1,2]")]
    [InlineData("{\"station\":")]
    [InlineData("\"texte\"")]
    public void ParserRejectsNonObjects(string json) =>
        Assert.Null(AzuraCastNowPlayingParser.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void ParserCutsLongTexts()
    {
        string title = new('t', 2000);
        var parsed = AzuraCastNowPlayingParser.Parse(Encoding.UTF8.GetBytes(
            """{"now_playing":{"song":{"title":""" + "\"" + title + "\"" + ""","artist":"A"}}}"""))!;
        Assert.Equal(AzuraCastNowPlayingParser.MaxText, parsed.Current!.Title.Length);
    }

    private static AzuraCastHttpClient Create(SimulatedStation station, out Bridge bridge)
    {
        var handler = bridge = new Bridge(station);
        return new AzuraCastHttpClient(_ => new HttpClient(handler, disposeHandler: false));
    }

    /// <summary>Relie le client au simulateur sans socket : même code de réponse et même corps que le serveur HTTPS de l'outil.</summary>
    private sealed class Bridge(SimulatedStation station) : HttpMessageHandler
    {
        public string? LastUri { get; private set; }
        public string? LastKey { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri!.AbsoluteUri;
            LastKey = request.Headers.TryGetValues("X-API-Key", out var keys) ? keys.Single() : null;
            string id = request.RequestUri.Segments[^1];
            var response = station.Respond(id, LastKey, Now);
            if (response.Hang)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage((HttpStatusCode)response.Status)
            {
                Content = new StringContent(response.Body ?? "", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Fixed(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
