using System.Net;
using System.Net.Sockets;
using AntennaLive.Integrations.X32;
using AntennaLive.X32Simulator;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class X32ClientTests : IAsyncDisposable
{
    private static readonly IPEndPoint AnyPort = new(IPAddress.Loopback, 0);
    private readonly ManualClock clock = new();
    private readonly CancellationTokenSource stop = new();
    private readonly X32SimulatorServer server;
    private Task running = Task.CompletedTask;

    public X32ClientTests() => server = new X32SimulatorServer(AnyPort, clock);

    private X32Client Start(int port, IPAddress? address, params IPEndPoint[] targets)
    {
        var client = new X32Client(clock, port, () => targets);
        running = client.RunAsync(address, stop.Token);
        return client;
    }

    [Fact]
    public async Task FixedAddressConnectsSubscribesAndReconnectsAfterAnOutage()
    {
        var client = Start(server.EndPoint.Port, IPAddress.Loopback);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected && server.SubscriberCount == 1);
        Assert.Equal(new X32ConsoleState(X32Status.Connected, server.EndPoint, "X32", "4.06"), client.State);

        server.Online = false;
        clock.Advance(6);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Offline);
        server.Online = true;
        clock.Advance(2);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected && server.SubscriberCount == 1);
    }

    [Fact]
    public async Task SubscriptionOutlivesItsTenSeconds()
    {
        var client = Start(server.EndPoint.Port, IPAddress.Loopback);
        await Wait.UntilAsync(() => server.SubscriberCount == 1);
        for (int i = 0; i < 12; i++)
        {
            clock.Advance(1);
            await Task.Delay(150); // Plus long que la période de la boucle d'envoi.
            Assert.Equal(1, server.SubscriberCount);
        }
        Assert.Equal(X32Status.Connected, client.State.Status);
    }

    [Fact]
    public async Task ConsoleIsDiscoveredAndFoundAgainAtANewAddress()
    {
        IPEndPoint target = server.EndPoint;
        var client = new X32Client(clock, 1, () => [Volatile.Read(ref target)]);
        running = client.RunAsync(null, stop.Token);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected);
        Assert.Equal(server.EndPoint, client.State.EndPoint);

        await using var moved = new X32SimulatorServer(AnyPort, clock);
        server.Online = false;
        Volatile.Write(ref target, moved.EndPoint);
        clock.Advance(6);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected && moved.EndPoint.Equals(client.State.EndPoint));
    }

    [Fact]
    public async Task ClosedPortGoesOfflineWithoutFailing()
    {
        await server.DisposeAsync();
        var client = Start(server.EndPoint.Port, IPAddress.Loopback);
        await Task.Delay(300);
        clock.Advance(6);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Offline);
        await Task.Delay(300);
        Assert.False(running.IsCompleted);
    }

    [Fact]
    public async Task OtherSendersAndMalformedPacketsAreIgnored()
    {
        using var console = OscSocket.Open(AnyPort);
        using var stranger = OscSocket.Open(AnyPort);
        var client = Start(((IPEndPoint)console.LocalEndPoint!).Port, IPAddress.Loopback);
        var buffer = new byte[64];
        var received = await console.ReceiveFromAsync(buffer, SocketFlags.None, AnyPort).WaitAsync(TimeSpan.FromSeconds(5));
        byte[] identity = new OscMessage("/info", "V2.07", "osc-server", "X32", "4.06").ToBytes();

        await stranger.SendToAsync(identity, SocketFlags.None, received.RemoteEndPoint);
        await console.SendToAsync(new byte[] { 1, 2, 3 }, SocketFlags.None, received.RemoteEndPoint);
        await console.SendToAsync(new OscMessage("/info", 1).ToBytes(), SocketFlags.None, received.RemoteEndPoint);
        await Task.Delay(300);
        Assert.Equal(X32Status.Searching, client.State.Status);

        await console.SendToAsync(identity, SocketFlags.None, received.RemoteEndPoint);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected);
    }

    [Fact]
    public async Task StoppingDisablesTheIndicator()
    {
        var client = Start(server.EndPoint.Port, IPAddress.Loopback);
        await Wait.UntilAsync(() => client.State.Status == X32Status.Connected);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(new X32ConsoleState(X32Status.Disabled), client.State);
    }

    [Theory]
    [InlineData("192.168.1.50", 24, "192.168.1.255")]
    [InlineData("10.4.9.1", 20, "10.4.15.255")]
    [InlineData("172.16.0.6", 30, "172.16.0.7")]
    public void BroadcastAddressFollowsTheSubnet(string address, int prefix, string expected) =>
        Assert.Equal(IPAddress.Parse(expected), X32Client.Broadcast(IPAddress.Parse(address), prefix));

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await server.DisposeAsync();
        stop.Dispose();
    }
}
