using System.Net;
using System.Net.Sockets;
using AntennaLive.Integrations.X32;
using AntennaLive.X32Simulator;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class X32SimulatorTests : IAsyncDisposable
{
    private readonly ManualClock clock = new();
    private readonly X32SimulatorServer server;
    private readonly Socket first = OscSocket.Open(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly Socket second = OscSocket.Open(new IPEndPoint(IPAddress.Loopback, 0));

    public X32SimulatorTests() => server = new X32SimulatorServer(new IPEndPoint(IPAddress.Loopback, 0), clock);

    [Fact]
    public async Task ConsoleIdentifiesItself()
    {
        await SendAsync(first, "/info");
        Assert.Equal(["V2.07", "osc-server", "X32", "4.06"], (await ReceiveAsync(first)).Arguments);
        await SendAsync(first, "/status");
        Assert.Equal("active", (await ReceiveAsync(first)).Arguments[0]);
    }

    [Fact]
    public async Task ChangesReachSubscribersUntilTheirSubscriptionExpires()
    {
        await SubscribeAsync(first);
        server.SetFader(13, 0.75f);
        var message = await ReceiveAsync(first);
        Assert.Equal("/ch/13/mix/fader", message.Address);
        Assert.Equal([0.75f], message.Arguments);
        server.SetOn(1, true);
        message = await ReceiveAsync(first);
        Assert.Equal("/ch/01/mix/on", message.Address);
        Assert.Equal([1], message.Arguments);

        clock.Advance(9.9);
        Assert.Equal(1, server.SubscriberCount);
        clock.Advance(0.1);
        Assert.Equal(0, server.SubscriberCount);
    }

    [Fact]
    public async Task RemoteChangeIsForwardedToOthersButNotToItsAuthor()
    {
        await SubscribeAsync(first);
        await SubscribeAsync(second);
        await SendAsync(first, "/ch/09/mix/fader", 0.5f);
        Assert.Equal([0.5f], (await ReceiveAsync(second)).Arguments);
        await SendAsync(first, "/ch/09/mix/on"); // La réponse suivante reçue par l'auteur est celle-ci, pas son propre changement.
        var answer = await ReceiveAsync(first);
        Assert.Equal("/ch/09/mix/on", answer.Address);
        Assert.Equal([0], answer.Arguments);
        Assert.Equal(0.5f, server.Fader(9));
    }

    [Fact]
    public async Task InvalidRequestsAreIgnored()
    {
        await SendAsync(first, "/ch/33/mix/fader", 0.5f);
        await SendAsync(first, "/ch/00/mix/fader", 0.5f);
        await SendAsync(first, "/ch/09/mix/fader", 1.5f);
        await SendAsync(first, "/ch/09/mix/fader", float.NaN);
        await SendAsync(first, "/ch/09/mix/on", 2);
        await SendAsync(first, "/inconnu");
        await SendAsync(first, "/info");
        Assert.Equal("/info", (await ReceiveAsync(first)).Address);
        Assert.Equal(0, server.Fader(9));
        Assert.False(server.IsOn(9));
    }

    [Fact]
    public async Task KeyboardCommandsDriveTheConsole()
    {
        await SubscribeAsync(first);
        Assert.Contains("13", SimulatorCommands.Execute(server, "fader 13 0,8"));
        Assert.Equal(0.8f, server.Fader(13));
        SimulatorCommands.Execute(server, " on  13 1 ");
        Assert.True(server.IsOn(13));
        Assert.Contains("13", SimulatorCommands.Execute(server, "état"));
        SimulatorCommands.Execute(server, "panne");
        Assert.False(server.Online);
        Assert.Equal(0, server.SubscriberCount);
        SimulatorCommands.Execute(server, "reprise");
        Assert.True(server.Online);
        string help = SimulatorCommands.Execute(server, "")!;
        foreach (string invalid in new[] { "fader 0 1", "fader 33 1", "fader 13 2", "fader 13 NaN", "on 13 2", "on x 1", "fader" })
            Assert.Equal(help, SimulatorCommands.Execute(server, invalid));
        Assert.Null(SimulatorCommands.Execute(server, "quitter"));
    }

    private async Task SubscribeAsync(Socket socket)
    {
        int before = server.SubscriberCount;
        await SendAsync(socket, "/xremote");
        await Wait.UntilAsync(() => server.SubscriberCount == before + 1);
    }

    private Task<int> SendAsync(Socket socket, string address, params object[] arguments) =>
        socket.SendToAsync(new OscMessage(address, arguments).ToBytes(), SocketFlags.None, server.EndPoint);

    private static async Task<OscMessage> ReceiveAsync(Socket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[512];
        int count = await socket.ReceiveAsync(buffer, SocketFlags.None, timeout.Token);
        Assert.True(OscMessage.TryParse(buffer.AsSpan(0, count), out var message));
        return message;
    }

    public async ValueTask DisposeAsync()
    {
        await server.DisposeAsync();
        first.Dispose();
        second.Dispose();
    }
}
