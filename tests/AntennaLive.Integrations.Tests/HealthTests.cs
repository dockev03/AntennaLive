using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AntennaLive.Remote;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Point de santé (INS-14, ADR-83) : vrai serveur HTTPS sur la boucle locale.</summary>
public sealed class HealthTests : IAsyncLifetime
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref ticks);
        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private static readonly HealthComponent Fine = new(HealthStatus.Ok, "ok");
    private static readonly HealthComponent Broken = new(HealthStatus.Down, "offline");

    private readonly Clock clock = new();
    private readonly (string Token, string Hash) secret = HealthToken.Create();
    private HealthBoard board = null!;
    private HealthServer server = null!;
    private HttpClient client = null!;
    private IPAddress? remote = IPAddress.Loopback;
    private string? hash;

    public async Task InitializeAsync()
    {
        hash = secret.Hash;
        board = new HealthBoard(clock);
        var certificate = RemoteCertificate.Create("studio", [], DateTimeOffset.UtcNow);
        server = await HealthServer.StartAsync(0, RemoteCertificate.Load(certificate), board, () => hash, default, _ => remote);
        client = Client(server.Port, secret.Token);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await server.DisposeAsync();
    }

    private static HttpClient Client(int port, string? token)
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }
        })
        { BaseAddress = new Uri($"https://localhost:{port}") };
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<(HttpStatusCode Code, JsonElement Body)> GetAsync(string path)
    {
        using var response = await client.GetAsync(path);
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement);
    }

    [Theory]
    [InlineData(HealthStatus.Ok, HealthStatus.Ok, HealthStatus.Disabled, HealthStatus.Ok, "ok", 200)]
    [InlineData(HealthStatus.Degraded, HealthStatus.Ok, HealthStatus.Ok, HealthStatus.Degraded, "degraded", 200)]
    [InlineData(HealthStatus.Ok, HealthStatus.Down, HealthStatus.Ok, HealthStatus.Degraded, "degraded", 200)]
    [InlineData(HealthStatus.Ok, HealthStatus.Ok, HealthStatus.Down, HealthStatus.Degraded, "degraded", 200)]
    [InlineData(HealthStatus.Down, HealthStatus.Ok, HealthStatus.Ok, HealthStatus.Down, "down", 503)]
    public async Task OnlyAudioFailsTheWholeStudio(HealthStatus audio, HealthStatus x32, HealthStatus azuraCast,
        HealthStatus overall, string text, int code)
    {
        var state = new HealthState(new(audio, "a"), new(x32, "x"), new(azuraCast, "z"));
        Assert.Equal(overall, HealthRules.Overall(state));
        board.Publish(state);

        var (status, body) = await GetAsync("/health");

        Assert.Equal((code, text), ((int)status, body.GetProperty("status").GetString()));
        Assert.Equal("x", body.GetProperty("components").GetProperty("x32").GetProperty("state").GetString());
    }

    [Fact]
    public async Task EachComponentHasItsOwnProbe()
    {
        board.Publish(new HealthState(Fine, Broken, new(HealthStatus.Disabled, "disabled")));

        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/health/audio")).Code);
        var x32 = await GetAsync("/health/x32");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "offline"), (x32.Code, x32.Body.GetProperty("state").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/health/azuracast")).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/autre")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync("/health", null)).StatusCode);
    }

    [Fact]
    public async Task AFrozenOrSilentStudioIsStale()
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await GetAsync("/health")).Code); // Rien de publié.
        board.Publish(new HealthState(Fine, Fine, Fine));
        clock.Advance(HealthBoard.MaxAge);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/health")).Code);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        var (code, body) = await GetAsync("/health/audio");

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "stale"), (code, body.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task NothingAnswersWithoutTheCurrentToken()
    {
        board.Publish(new HealthState(Fine, Fine, Fine));
        foreach (string? token in new[] { null, "faux", secret.Hash })
        {
            using var intruder = Client(server.Port, token);
            var response = await intruder.GetAsync("/health");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsStringAsync());
        }

        hash = HealthToken.Create().Hash; // Jeton renouvelé : l'ancien ne sert plus, sans redémarrage.

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/health")).StatusCode);
        Assert.NotEqual(secret.Token, secret.Hash);
        Assert.False(HealthToken.Matches($"Bearer {secret.Token}", null));
    }

    [Fact]
    public async Task APublicAddressIsCutOff()
    {
        remote = IPAddress.Parse("203.0.113.7");

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.GetAsync("/health"));
    }

    [Fact]
    public async Task ABusyPortIsReported()
    {
        var certificate = RemoteCertificate.Create("studio", [], DateTimeOffset.UtcNow);

        await Assert.ThrowsAnyAsync<IOException>(() =>
            HealthServer.StartAsync(server.Port, RemoteCertificate.Load(certificate), board, () => hash, default));
    }
}
