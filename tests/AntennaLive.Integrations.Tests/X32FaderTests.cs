using System.Collections.Concurrent;
using System.Net;
using AntennaLive.Integrations.X32;
using AntennaLive.X32Simulator;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class X32FaderTests
{
    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0.05f, false)]
    [InlineData(0.8f, true)]
    public void FirstPositionIsAReferenceAndNeverAMove(float level, bool raised)
    {
        var fader = new X32FaderState();
        Assert.Null(fader.IsRaised);
        Assert.Equal(X32FaderMove.None, fader.Update(level, 5, Ms(0)));
        Assert.Equal(raised, fader.IsRaised);
        Assert.Equal(X32FaderMove.None, fader.Confirm(Ms(1000)));
    }

    [Fact]
    public void RiseIsImmediateAndReportedOnce()
    {
        var fader = new X32FaderState();
        fader.Update(0, 5, Ms(0));
        Assert.Equal(X32FaderMove.None, fader.Update(0.05f, 5, Ms(1)));
        Assert.Equal(X32FaderMove.Raised, fader.Update(0.051f, 5, Ms(2)));
        Assert.Equal(X32FaderMove.None, fader.Update(0.9f, 5, Ms(3)));
    }

    [Fact]
    public void LoweringWaitsThirtyMillisecondsBelowTheLowerLimit()
    {
        var fader = new X32FaderState();
        fader.Update(0.8f, 5, Ms(0));
        fader.Update(0.04f, 5, Ms(10)); // Entre 3 et 5 % : hystérésis.
        Assert.False(fader.IsLowering);
        fader.Update(0.03f, 5, Ms(20));
        fader.Update(0, 5, Ms(40)); // La fin de course ne relance pas le délai.
        Assert.Equal(X32FaderMove.None, fader.Confirm(Ms(49)));
        Assert.True(fader.IsRaised);
        Assert.Equal(X32FaderMove.Lowered, fader.Confirm(Ms(50)));
        Assert.False(fader.IsRaised);
        Assert.Equal(X32FaderMove.None, fader.Confirm(Ms(200)));
    }

    [Fact]
    public void BounceShorterThanTheDelayIsNotAMove()
    {
        var fader = new X32FaderState();
        fader.Update(0.8f, 5, Ms(0));
        fader.Update(0, 5, Ms(10));
        Assert.Equal(X32FaderMove.None, fader.Update(0.8f, 5, Ms(35)));
        Assert.Equal(X32FaderMove.None, fader.Confirm(Ms(100)));
        Assert.True(fader.IsRaised);
    }

    [Fact]
    public void NewThresholdReclassifiesWithoutAMove()
    {
        var fader = new X32FaderState();
        fader.Rebase(50);
        Assert.Null(fader.IsRaised);
        fader.Update(0.2f, 5, Ms(0));
        fader.Rebase(50);
        Assert.False(fader.IsRaised);
        Assert.Equal(X32FaderMove.Raised, fader.Update(0.6f, 50, Ms(1)));
    }

    [Theory]
    [InlineData(1, 0.005f)]
    [InlineData(3, 0.015f)]
    [InlineData(5, 0.03f)]
    [InlineData(95, 0.93f)]
    public void LowerLimitStaysReachable(int threshold, float expected) =>
        Assert.Equal(expected, X32FaderState.LowerLimit(threshold), 5);

    [Theory]
    [InlineData("/ch/09/mix/fader", 0.5f, X32Parameter.Fader, 9, 0.5f)]
    [InlineData("/ch/32/mix/on", 1, X32Parameter.On, 32, 1f)]
    [InlineData("/config/chlink/13-14", 1, X32Parameter.Link, 13, 1f)]
    public void ChannelValuesAreRead(string address, object argument, X32Parameter parameter, int channel, float level)
    {
        Assert.True(X32ChannelValue.TryRead(new OscMessage(address, argument), out var value));
        Assert.Equal(new X32ChannelValue(parameter, channel, level), value);
        Assert.Equal(address, X32ChannelValue.Address(parameter, channel));
    }

    [Theory]
    [InlineData("/ch/09/mix/fader", 1)]
    [InlineData("/ch/09/mix/fader", 1.1f)]
    [InlineData("/ch/09/mix/fader", float.NaN)]
    [InlineData("/ch/09/mix/on", 2)]
    [InlineData("/ch/00/mix/on", 1)]
    [InlineData("/ch/33/mix/fader", 0.5f)]
    [InlineData("/ch/9/mix/fader", 0.5f)]
    [InlineData("/config/chlink/14-15", 1)]
    [InlineData("/config/chlink/13", 1)]
    [InlineData("/bus/01/mix/fader", 0.5f)]
    public void OtherMessagesAreNotChannelValues(string address, object argument) =>
        Assert.False(X32ChannelValue.TryRead(new OscMessage(address, argument), out _));

    [Fact]
    public async Task PositionsAreReadAtConnectionThenFollowedAndReadAgainAfterAnOutage()
    {
        var clock = new ManualClock();
        await using var server = new X32SimulatorServer(new IPEndPoint(IPAddress.Loopback, 0), clock);
        server.SetFader(9, 0.75f);
        server.SetOn(1, true);
        server.SetLinked(14, true);
        var client = new X32Client(clock, server.EndPoint.Port, () => []);
        var received = new ConcurrentQueue<X32ChannelValue?>(); // Null : nouvelle synchronisation.
        client.Synchronizing += () => received.Enqueue(null);
        client.ValueReceived += value => received.Enqueue(value);
        using var stop = new CancellationTokenSource();
        var running = client.RunAsync(IPAddress.Loopback, stop.Token);
        try
        {
            await ReadAllAsync(clock, received, 1);
            Assert.Null(received.First());
            Assert.Contains(new X32ChannelValue(X32Parameter.Fader, 9, 0.75f), received);
            Assert.Contains(new X32ChannelValue(X32Parameter.On, 1, 1), received);
            Assert.Contains(new X32ChannelValue(X32Parameter.Link, 13, 1), received);

            server.SetFader(13, 0.5f);
            await Wait.UntilAsync(() => received.Contains(new X32ChannelValue(X32Parameter.Fader, 13, 0.5f)) &&
                received.Contains(new X32ChannelValue(X32Parameter.Fader, 14, 0.5f))); // Tranches liées.

            server.Online = false;
            server.SetFader(9, 0.25f);
            clock.Advance(6);
            await Wait.UntilAsync(() => client.State.Status == X32Status.Offline);
            server.Online = true;
            clock.Advance(2);
            await ReadAllAsync(clock, received, 2);
            Assert.Equal(0.25f, received.Last(value => value is { Parameter: X32Parameter.Fader, Channel: 9 })!.Value.Level);
        }
        finally
        {
            await stop.CancelAsync();
            await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    /// <summary>Attend les 80 réglages de la n-ième synchronisation. Un paquet perdu est redemandé après 1 s.</summary>
    private static async Task ReadAllAsync(ManualClock clock, ConcurrentQueue<X32ChannelValue?> received, int synchronization)
    {
        int seen = 0;
        for (int i = 0; i < 200 && seen < 80; i++)
        {
            await Task.Delay(20);
            if (i % 25 == 24)
                clock.Advance(1);
            var all = received.ToArray();
            int start = all.Index().Where(item => item.Item is null).Select(item => item.Index).ElementAtOrDefault(synchronization - 1);
            seen = all.Count(value => value is null) < synchronization ? 0
                : all[start..].OfType<X32ChannelValue>().Select(value => (value.Parameter, value.Channel)).Distinct().Count();
        }
        Assert.Equal(80, seen);
    }

    [Fact]
    public async Task SimulatorLinksPairsFromTheKeyboard()
    {
        await using var server = new X32SimulatorServer(new IPEndPoint(IPAddress.Loopback, 0), new ManualClock());
        Assert.Contains("13 et 14", SimulatorCommands.Execute(server, "lier 14 1"));
        Assert.True(server.IsLinked(13));
        SimulatorCommands.Execute(server, "fader 14 0.5");
        Assert.Equal(0.5f, server.Fader(13));
        SimulatorCommands.Execute(server, "lier 13 0");
        SimulatorCommands.Execute(server, "fader 13 0.9");
        Assert.Equal(0.5f, server.Fader(14));
        Assert.Equal(SimulatorCommands.Execute(server, ""), SimulatorCommands.Execute(server, "lier 13 2"));
    }
}
