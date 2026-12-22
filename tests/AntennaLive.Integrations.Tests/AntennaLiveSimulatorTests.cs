using System.Net;
using AntennaLive.Integrations.OnAirDesk;
using AntennaLive.Tools.FakeStudio;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class AntennaLiveSimulatorTests
{
    private const string Token = "jeton-secret";
    private static readonly Uri Endpoint = new("https://onair-desk.lan");
    private readonly ManualClock clock = new();
    private readonly OnAirDeskSimulator desk = new();
    private readonly List<string> output = [];

    private SimulatorSession Session() => new(desk, desk, desk, Endpoint, Token, clock, output.Add);

    private static Task<string?> Run(SimulatorSession session, string command) =>
        SimulatorCommands.ExecuteAsync(session, command, CancellationToken.None);

    private static OnAirDeskRundown Rundown() => new("42", "Matinale", null, null,
    [
        new("a", "audio", "Jingle", null, 12_000, false),
        new("m", "microphone", "Chronique", null, 60_000, false),
        new("b", "audio", "Été Indien", "Joe Dassin", 180_000, false),
    ]);

    [Fact]
    public async Task PositionAdvancesFreezesOnPauseAndFollowsASeek()
    {
        var session = Session();
        await Run(session, "suivant");
        clock.Advance(5);
        Assert.Equal(TimeSpan.FromSeconds(5), session.Broadcast.Position);
        await Run(session, "pause");
        clock.Advance(20);
        Assert.Equal(TimeSpan.FromSeconds(5), session.Broadcast.Position);
        await Run(session, "avance -3");
        await Run(session, "reprise");
        clock.Advance(1);
        Assert.Equal(TimeSpan.FromSeconds(3), session.Broadcast.Position);
    }

    [Fact]
    public async Task TrackChainsByItselfAtItsEnd()
    {
        var session = Session();
        await Run(session, "suivant");
        clock.Advance(12);
        await session.TickAsync(CancellationToken.None);
        Assert.Equal("Titre de test A", desk.Latest!.Current!.Title);
    }

    [Fact]
    public async Task ChangeIsSentAtOnceAndUnchangedStateEveryFifteenSeconds()
    {
        var session = Session();
        await session.TickAsync(CancellationToken.None);
        clock.Advance(14);
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(1, desk.Sends);
        clock.Advance(1);
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(2, desk.Sends);
        await Run(session, "micro on");
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(3, desk.Sends);
        Assert.True(desk.Latest!.MicrophoneOpen);
    }

    [Fact]
    public async Task SilenceSendsNothingUntilItEnds()
    {
        var session = Session();
        await Run(session, "silence 60");
        clock.Advance(59);
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(0, desk.Sends);
        clock.Advance(1);
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(1, desk.Sends);
    }

    [Fact]
    public async Task RundownLineIsReferencedAndItsPlayKeepsTheSameIdOnRetry()
    {
        desk.Rundown = Rundown();
        var session = Session();
        Assert.True(await session.LoadRundownAsync(CancellationToken.None));
        Assert.Equal(2, session.AudioLines);
        await Run(session, "suivant");
        desk.Online = false;
        await session.TickAsync(CancellationToken.None);
        Assert.Equal(1, session.PendingPlays);
        desk.Online = true;
        clock.Advance(1);
        await session.TickAsync(CancellationToken.None);
        // Renvoi de l'état avant la fin du jingle : il porte la référence de la ligne, sans second passage.
        session.Changed();
        await session.TickAsync(CancellationToken.None);
        var play = Assert.Single(desk.Plays);
        Assert.Equal(("42", "a"), (play.RundownId, play.ItemId));
        Assert.Equal("a", desk.Latest!.Current!.OnAirDesk!.ItemId);
        Assert.Equal(0, session.PendingPlays);
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("conducteur")]
    public async Task ScenarioEndsOffAirAndSucceedsWhenEverythingIsAccepted(string name)
    {
        desk.Rundown = Rundown();
        var session = Session();
        Assert.Equal(0, await RunScenario(session, name));
        Assert.False(desk.Latest!.Live);
        Assert.Null(desk.Latest.Current);
        Assert.Equal(name == "conducteur" ? 2 : 0, desk.Plays.Count);
    }

    [Theory]
    [InlineData("direct")]
    [InlineData("conducteur")]
    public async Task ScenarioFailsWhenOnAirDeskIsUnreachableAndNeverShowsTheToken(string name)
    {
        desk.Online = false;
        Assert.Equal(1, await RunScenario(Session(), name));
        Assert.NotEmpty(output);
        Assert.DoesNotContain(output, line => line.Contains(Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CatalogIsPublishedOnlyOnRequest()
    {
        var session = Session();
        await RunScenario(session, "direct");
        Assert.Equal(0, desk.CatalogSends);
        await Run(session, "catalogue");
        Assert.Equal(1, desk.CatalogSends);
    }

    [Fact]
    public async Task StateAndMicrophoneReachTheWireThroughTheRealTransport()
    {
        var requests = new List<string>();
        using var transport = new OnAirDeskHttpTransport(clock, _ => new HttpClient(new Recorder(requests)));
        var session = new SimulatorSession(transport, transport, transport, Endpoint, Token, clock, output.Add);
        await Run(session, "direct on");
        await Run(session, "suivant");
        await session.TickAsync(CancellationToken.None);
        Assert.False(session.Failed);
        Assert.Contains(requests, body => body.Contains("\"version\":3") && body.Contains("\"live\":true"));
        Assert.Contains("{\"state\":\"off\"}", requests);
    }

    private Task<int> RunScenario(SimulatorSession session, string name) => Scenarios.RunAsync(session, name,
        TimeSpan.FromSeconds(2), (wait, _) =>
        {
            clock.Advance(wait.TotalSeconds);
            return Task.CompletedTask;
        }, output.Add, CancellationToken.None);

    private sealed class Recorder(List<string> bodies) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is { } content)
                bodies.Add(await content.ReadAsStringAsync(cancellationToken));
            return new(HttpStatusCode.OK)
            {
                Content = request.Method == HttpMethod.Get ? new StringContent("{\"ok\":true,\"version\":3}") : null
            };
        }
    }
}
