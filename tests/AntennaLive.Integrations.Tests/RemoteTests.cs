using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Remote;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Télécommande web (ANI-10, ADR-76) : vrai serveur HTTPS sur la boucle locale, vraie base, faux studio.</summary>
public sealed class RemoteTests : IAsyncLifetime
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref ticks);
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero) + TimeSpan.FromTicks(GetTimestamp());
        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class FakeStudio : IRemoteStudio
    {
        public List<string> Commands { get; } = [];
        public RemoteResult Result { get; set; } = RemoteResult.Done;
        public RemoteSnapshot Snapshot { get; set; } = RemoteSnapshot.Empty;

        public Task<RemoteResult> PressAsync(long pageId, int row, int column, long mediaId, CancellationToken token)
        {
            Commands.Add($"press {pageId}/{row}/{column}/{mediaId}");
            return Task.FromResult(Result);
        }

        public Task<RemoteResult> StopAsync(long pageId, int row, int column, long mediaId, CancellationToken token)
        {
            Commands.Add($"stop {pageId}/{row}/{column}/{mediaId}");
            return Task.FromResult(Result);
        }
    }

    private readonly string directory = Directory.CreateTempSubdirectory("antennalive-remote-").FullName;
    private readonly Clock clock = new();
    private readonly FakeStudio studio = new();
    private readonly byte[] certificate = RemoteCertificate.Create("studio", [IPAddress.Parse("192.168.1.20")], DateTimeOffset.UtcNow);
    private RemoteDeviceRepository devices = null!;
    private CartWallRepository wall = null!;
    private RemoteAccess access = null!;
    private RemoteServer server = null!;
    private IPAddress? remote = IPAddress.Loopback;
    private long page;

    public async Task InitializeAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory, "studio.db"));
        await database.InitializeAsync(default);
        wall = new CartWallRepository(database);
        page = (await wall.ListPagesAsync(default))[0].Id;
        devices = new RemoteDeviceRepository(database);
        access = new RemoteAccess(devices, clock);
        server = await RemoteServer.StartAsync(0, RemoteCertificate.Load(certificate), studio, access,
            CultureInfo.GetCultureInfo("fr"), null, default, _ => remote);
    }

    public async Task DisposeAsync()
    {
        await server.DisposeAsync();
        access.Dispose();
        Directory.Delete(directory, true);
    }

    private HttpClient Tablet(string? origin = null)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        })
        { BaseAddress = new Uri($"https://localhost:{server.Port}") };
        client.DefaultRequestHeaders.Add("Origin", origin ?? $"https://localhost:{server.Port}");
        return client;
    }

    private static Task<HttpResponseMessage> PairAsync(HttpClient client, string code) =>
        client.PostAsJsonAsync("/api/pair", new { code });

    private static Task<HttpResponseMessage> PressAsync(HttpClient client, string path = "/api/press", object? body = null) =>
        client.PostAsJsonAsync(path, body ?? new { row = 1, column = 2, mediaId = 7 });

    private async Task<HttpClient> PairedAsync(bool permanent = false)
    {
        var client = Tablet();
        var response = await PairAsync(client, access.CreateCode("Invité", page, permanent).Code);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    private static string WrongCode(string code) => code == "000000" ? "111111" : "000000";

    [Fact]
    public async Task NothingIsReadableOrCommandableWithoutPairing()
    {
        using var client = Tablet();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/state")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PressAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PressAsync(client, "/api/stop")).StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", $"{RemoteServer.CookieName}={new string('A', 64)}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/state")).StatusCode);
        Assert.Empty(studio.Commands);
    }

    [Fact]
    public async Task APairedTabletCommandsOnlyItsOwnPage()
    {
        using var client = await PairedAsync();
        var response = await PressAsync(client, body: new { row = 1, column = 2, mediaId = 7, pageId = 99 });
        Assert.Equal("done", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString());
        await PressAsync(client, "/api/stop");
        Assert.Equal([$"press {page}/1/2/7", $"stop {page}/1/2/7"], studio.Commands);

        studio.Result = RemoteResult.Changed;
        response = await PressAsync(client);
        Assert.Equal("changed", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString());
    }

    [Fact]
    public async Task TheStateCarriesOnlyThePageOfTheTablet()
    {
        RemotePage Page(string name) => new(name, 4, 4, [new(0, 0, 7, "Jingle", null, "#112233", 3000, true, 1500, 0.5)]);
        studio.Snapshot = new("Radio", "20:00:00", true, null, false, new("Titre", "Artiste", 180_000, 60_000), null,
            [new("", "Suite", null, "3:00", "20:01:00")],
            new Dictionary<long, RemotePage> { [page] = Page("Invité"), [page + 1] = Page("Privée") });
        using var client = await PairedAsync();
        string json = await client.GetStringAsync("/api/state");
        Assert.DoesNotContain("Privée", json);
        var state = JsonDocument.Parse(json).RootElement;
        Assert.Equal("Invité", state.GetProperty("page").GetProperty("name").GetString());
        Assert.Equal(1500, state.GetProperty("page").GetProperty("cells")[0].GetProperty("remainingMs").GetInt64());
        Assert.Equal(60_000, state.GetProperty("studio").GetProperty("current").GetProperty("remainingMs").GetInt64());
        Assert.False(state.GetProperty("studio").TryGetProperty("pages", out _));
    }

    [Fact]
    public async Task ACodeServesOnceAndExpiresAfterFiveMinutes()
    {
        var code = access.CreateCode("Invité", page, false).Code;
        using var first = Tablet();
        using var second = Tablet();
        Assert.Equal(HttpStatusCode.NoContent, (await PairAsync(first, code)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PairAsync(second, code)).StatusCode);

        code = access.CreateCode("Invité", page, false).Code;
        clock.Advance(RemoteAccess.CodeLifetime);
        Assert.False(access.HasPendingCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PairAsync(second, code)).StatusCode);
    }

    [Fact]
    public async Task OnlyOneOfTwoSimultaneousTabletsUsesTheCode()
    {
        var code = access.CreateCode("Invité", page, false).Code;
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => access.PairAsync(code, default)));
        Assert.Single(results, r => r.Status == PairingStatus.Paired);
        Assert.Single(access.Devices);
    }

    [Fact]
    public async Task WrongCodesAreDelayedAndANewCodeUnlocks()
    {
        using var client = Tablet();
        for (int i = 0; i < 10; i++) // Aucun code en attente : rien n'est compté.
            Assert.Equal(HttpStatusCode.Unauthorized, (await PairAsync(client, "000000")).StatusCode);
        var code = access.CreateCode("Invité", page, false).Code;
        for (int i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await PairAsync(client, WrongCode(code))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PairAsync(client, code)).StatusCode);

        code = access.CreateCode("Invité", page, false).Code;
        Assert.Equal(HttpStatusCode.NoContent, (await PairAsync(client, code)).StatusCode);
    }

    [Fact]
    public async Task APresenterAccessEndsAfterTwelveHoursAndAPermanentOneDoesNot()
    {
        using var guest = await PairedAsync();
        using var studioTablet = await PairedAsync(permanent: true);
        clock.Advance(RemoteAccess.PresenterLifetime - TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await guest.GetAsync("/api/state")).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/state")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await studioTablet.GetAsync("/api/state")).StatusCode);
        await access.ReloadAsync(default);
        Assert.Single(await devices.ListAsync(clock.GetUtcNow(), default));
    }

    [Fact]
    public async Task RevokingOrDeletingThePageCutsTheTablet()
    {
        using var client = await PairedAsync();
        await access.RevokeAsync(access.Devices[0].Id, default);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PressAsync(client)).StatusCode);

        var other = await wall.AddPageAsync("Invités", default);
        Assert.Equal(PairingStatus.Paired, (await access.PairAsync(access.CreateCode("B", other.Id, true).Code, default)).Status);
        Assert.True(await wall.DeletePageAsync(other.Id, default));
        Assert.Equal(other.Id, (await wall.AddPageAsync("Privée", default)).Id); // SQLite reprend le numéro libéré.
        await access.ReloadAsync(default);
        Assert.Empty(access.Devices);
    }

    [Fact]
    public async Task ACodeForADeletedPageIsRefused()
    {
        var code = access.CreateCode("Invité", 999, false).Code;
        Assert.Equal(PairingStatus.Wrong, (await access.PairAsync(code, default)).Status);
        Assert.Empty(access.Devices);
    }

    [Fact]
    public async Task TheTokenIsStoredHashedAndTheCookieIsLocked()
    {
        using var client = Tablet();
        var response = await PairAsync(client, access.CreateCode("Invité", page, false).Code);
        string cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        foreach (var attribute in new[] { "secure", "httponly", "samesite=strict", "path=/", "max-age=43200" })
            Assert.Contains(attribute, cookie, StringComparison.OrdinalIgnoreCase);
        string token = cookie.Split('=', ';')[1];
        Assert.Equal(64, token.Length);
        Assert.NotEqual(token, Assert.Single(access.Devices).TokenHash);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("null")]
    [InlineData("http://localhost")]
    public async Task AnotherOriginCannotPairOrCommand(string origin)
    {
        using var paired = await PairedAsync();
        paired.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.Forbidden, (await PressAsync(paired)).StatusCode);
        paired.DefaultRequestHeaders.Add("Origin", origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await PressAsync(paired)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PairAsync(paired, "123456")).StatusCode);
        Assert.Empty(studio.Commands);
    }

    [Fact]
    public async Task APublicAddressGetsNoAnswerEvenPaired()
    {
        using var client = await PairedAsync();
        remote = IPAddress.Parse("203.0.113.9");
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("/"));
        await Assert.ThrowsAsync<HttpRequestException>(() => PressAsync(client));
        Assert.Empty(studio.Commands);
    }

    [Theory]
    [InlineData("192.168.1.4", true)]
    [InlineData("10.200.0.1", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("169.254.3.4", true)]
    [InlineData("::ffff:192.168.1.4", true)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("fd00::1", true)]
    [InlineData("2001:db8::1", false)]
    public void OnlyLocalNetworksAreAccepted(string address, bool accepted) =>
        Assert.Equal(accepted, RemoteNetwork.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public async Task CommandsAreLimitedPerTablet()
    {
        using var client = await PairedAsync();
        using var other = await PairedAsync();
        for (int i = 0; i < RemoteAccess.MaxCommandsPerSecond; i++)
            Assert.Equal(HttpStatusCode.OK, (await PressAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PressAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PressAsync(other)).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await PressAsync(client)).StatusCode);
    }

    [Fact]
    public async Task MalformedAndUnknownRequestsAreRefused()
    {
        using var client = await PairedAsync();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsync("/api/press", new StringContent("{", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/press", new StringContent("row=1"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PressAsync(client, "/api/panic")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/press")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/../studio.db")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync("/api/state")).StatusCode);
        Assert.Empty(studio.Commands);
    }

    [Fact]
    public async Task ThePageIsServedWithAStrictPolicyAndPlainHttpIsNot()
    {
        using var client = Tablet();
        foreach (var path in new[] { "/", "/app.js", "/app.css", "/texts.json" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("default-src 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.False(response.Headers.Contains("Server"));
        }
        using var plain = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        await Assert.ThrowsAsync<HttpRequestException>(() => plain.GetAsync($"http://localhost:{server.Port}/"));
    }

    [Fact]
    public async Task ABusyPortIsReported()
    {
        await Assert.ThrowsAnyAsync<IOException>(() => RemoteServer.StartAsync(server.Port, RemoteCertificate.Load(certificate), studio, access,
            CultureInfo.InvariantCulture, null, default));
    }

    [Fact]
    public void TheCertificateIsRenewedBeforeItsEnd()
    {
        var now = DateTimeOffset.UtcNow;
        using var loaded = RemoteCertificate.Load(certificate);
        Assert.True(loaded.HasPrivateKey);
        Assert.False(RemoteCertificate.NeedsRenewal(loaded, now));
        Assert.False(RemoteCertificate.NeedsRenewal(loaded, now + TimeSpan.FromDays(780)));
        Assert.True(RemoteCertificate.NeedsRenewal(loaded, now + TimeSpan.FromDays(800)));
        Assert.True(loaded.NotAfter - loaded.NotBefore <= TimeSpan.FromDays(825));
        Assert.Matches("^([0-9A-F]{2}:){31}[0-9A-F]{2}$", RemoteCertificate.Fingerprint(loaded));
        Assert.True(loaded.MatchesHostname("192.168.1.20"));
    }

    [Fact]
    public void ThePageTextsExistInBothLanguagesAndCoverThePage()
    {
        var french = RemotePageText.All(CultureInfo.GetCultureInfo("fr"));
        var english = RemotePageText.All(CultureInfo.GetCultureInfo("en"));
        Assert.Equal(french.Keys.Order(), english.Keys.Order());
        Assert.Equal("fr", french["Lang"]);
        Assert.Equal("en", english["Lang"]);
        using var reader = new StreamReader(typeof(RemoteServer).Assembly.GetManifestResourceStream("Web/index.html")!);
        foreach (System.Text.RegularExpressions.Match used in System.Text.RegularExpressions.Regex.Matches(reader.ReadToEnd(), "data-text=\"(\\w+)\""))
            Assert.Contains(used.Groups[1].Value, french.Keys);
    }
}
