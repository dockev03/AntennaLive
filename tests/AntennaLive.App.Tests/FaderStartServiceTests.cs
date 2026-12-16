using System.Diagnostics;
using System.Net;
using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using AntennaLive.X32Simulator;
using Xunit;
using Xunit.Abstractions;

namespace AntennaLive.App.Tests;

public sealed class FaderStartServiceTests(ITestOutputHelper report) : IAsyncLifetime
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150); // Anti-rebond et plusieurs blocs audio.
    private readonly FaderStudio studio = new();

    public Task InitializeAsync() => studio.StartAsync();
    public async Task DisposeAsync() => await studio.DisposeAsync();

    private async Task LoadAsync(PlayerId player, double seconds = 5)
    {
        await studio.Players[player].LoadAsync(studio.WriteWave(seconds), default, FadeSettings.None);
        await studio.WhenAsync(player, PlayerState.Loaded);
    }

    [Fact]
    public async Task CartridgeStartsOnRiseThenPausesAndResumes()
    {
        await LoadAsync(PlayerId.Cartridge1);
        studio.Console.Fader(13, .8f);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
        studio.Console.Fader(13, 0);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Paused);
        long paused = studio.Players[PlayerId.Cartridge1].Snapshot.Frames;
        Assert.True(paused > 0);
        studio.Console.Fader(13, .8f);
        await FaderStudio.UntilAsync(() => studio.Players[PlayerId.Cartridge1].Snapshot.Frames > paused);
        Assert.Equal(PlayerState.Empty, studio.State(PlayerId.Cartridge2));
    }

    [Fact]
    public async Task EmptyCartridgeIsNotStartedWhenItIsLoadedLater()
    {
        studio.Console.Fader(13, .8f);
        await Task.Delay(Settle);
        await LoadAsync(PlayerId.Cartridge1);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge1));
    }

    [Fact]
    public async Task ConnectionAndReturnFromAnOutageNeverStartOrStopAnything()
    {
        await LoadAsync(PlayerId.Cartridge1);
        await LoadAsync(PlayerId.Cartridge2);
        studio.Console.Fader(14, .8f);
        await studio.WhenAsync(PlayerId.Cartridge2, PlayerState.Playing);

        studio.Console.Set(new X32ConsoleState(X32Status.Offline));
        studio.Console.Connect(raised: [13]); // Pendant la panne : 13 levé, 14 baissé.
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge1));
        Assert.True(studio.IsPlaying(PlayerId.Cartridge2));

        studio.Console.Fader(13, 0);
        await Task.Delay(Settle);
        studio.Console.Fader(13, .8f);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
    }

    [Fact]
    public async Task BounceDoesNotPauseAndChangingTheThresholdDoesNotStart()
    {
        await LoadAsync(PlayerId.Cartridge1);
        await LoadAsync(PlayerId.Cartridge2);
        studio.Console.Fader(13, .8f);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
        studio.Console.Fader(13, 0);
        studio.Console.Fader(13, .8f);
        await Task.Delay(Settle);
        Assert.True(studio.IsPlaying(PlayerId.Cartridge1));

        studio.Console.Fader(14, .04f);
        await studio.Preferences.SaveChannelsAsync(studio.Preferences.Channels, 2, true, [], default);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge2));
    }

    [Fact]
    public async Task LinkedPairStartsOnlyThePlayerOfTheOddChannel()
    {
        await LoadAsync(PlayerId.Cartridge1);
        await LoadAsync(PlayerId.Cartridge2);
        studio.Console.Send(X32Parameter.Link, 13, 1);
        studio.Console.Fader(13, .8f);
        studio.Console.Fader(14, .8f);
        await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge2));
        Assert.Equal("X32 · tranche 14 · liée à la 13, ignorée", studio.Faders.Describe(PlayerId.Cartridge2).Text);

        // Seule sur sa paire, la tranche paire reste utilisable.
        await studio.Preferences.SaveChannelsAsync(new X32ChannelMap([9, 10, null, 14, 15, 16, 17, 18, null, null]), 5, true, [], default);
        studio.Console.Fader(14, 0);
        await Task.Delay(Settle);
        studio.Console.Fader(14, .8f);
        await studio.WhenAsync(PlayerId.Cartridge2, PlayerState.Playing);
    }

    [Fact]
    public async Task DisabledFaderStartLeavesThePlayersAlone()
    {
        await LoadAsync(PlayerId.Cartridge1);
        await studio.Preferences.SaveChannelsAsync(studio.Preferences.Channels, 5, false, [], default);
        studio.Console.Fader(13, .8f);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge1));
        Assert.Equal("X32 · tranche 13 · fader start coupé", studio.Faders.Describe(PlayerId.Cartridge1).Text);
    }

    [Fact]
    public async Task MoveMadeWithoutOutputDoesNotPlayWhenTheOutputReturns()
    {
        await LoadAsync(PlayerId.Cartridge1);
        await studio.Output.StopAsync(default);
        studio.Console.Fader(13, .8f);
        await studio.Output.StartAsync(false, default);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge1));
    }

    [Fact]
    public async Task DeckWithoutPlanDoesNotStartAndAFinishedTitleIsNotReplayed()
    {
        await LoadAsync(PlayerId.DeckA, .1);
        studio.Console.Fader(9, .8f);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.DeckA));

        studio.Faders.SetPlan(PlayerId.DeckA, new DeckFaderPlan(null, false, true));
        studio.Console.Fader(9, 0);
        await Task.Delay(Settle);
        studio.Console.Fader(9, .8f);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Played);
        studio.Console.Fader(9, 0);
        await Task.Delay(Settle);
        studio.Console.Fader(9, .8f);
        await Task.Delay(Settle);
        Assert.Equal(PlayerState.Played, studio.State(PlayerId.DeckA));
    }

    [Fact]
    public void LabelFollowsTheConsole()
    {
        Assert.Equal(new FaderLabel("X32 · tranche 13 · fader bas", true), studio.Faders.Describe(PlayerId.Cartridge1));
        studio.Console.Fader(13, .8f);
        Assert.Equal(new FaderLabel("X32 · tranche 13 · fader levé", false), studio.Faders.Describe(PlayerId.Cartridge1));
        Assert.Equal("", studio.Faders.Describe(PlayerId.Cartridge7).Text);
        studio.Console.Set(new X32ConsoleState(X32Status.Offline));
        Assert.Equal("X32 · tranche 13 · hors ligne", studio.Faders.Describe(PlayerId.Cartridge1).Text);
        studio.Console.Set(new X32ConsoleState(X32Status.Disabled));
        Assert.Equal("", studio.Faders.Describe(PlayerId.Cartridge1).Text);
    }

    // Du geste sur le simulateur (UDP local) au premier bloc rendu avec du son. N'inclut pas la sortie de la carte.
    [Fact]
    public async Task SimulatedFaderReachesTheRenderedBlockWithinTheTarget()
    {
        await using var server = new X32SimulatorServer(new IPEndPoint(IPAddress.Loopback, 0), TimeProvider.System);
        var client = new X32Client(TimeProvider.System, server.EndPoint.Port, () => []);
        await using var live = new FaderStudio(client);
        await live.StartAsync();
        int channel = live.Players.Routing[PlayerId.Cartridge1] - 1;
        long heard = 0;
        live.Driver.Rendered = samples =>
        {
            for (int i = channel; i < samples.Length; i += RoutingMatrix.ChannelCount)
            {
                if (samples[i] != 0)
                {
                    Interlocked.CompareExchange(ref heard, Stopwatch.GetTimestamp(), 0);
                    return;
                }
            }
        };
        using var stop = new CancellationTokenSource();
        var running = client.RunAsync(IPAddress.Loopback, stop.Token);
        try
        {
            await live.Players[PlayerId.Cartridge1].LoadAsync(live.WriteWave(60), default, FadeSettings.None);
            await live.WhenAsync(PlayerId.Cartridge1, PlayerState.Loaded);
            await FaderStudio.UntilAsync(() => live.Channels.IsRaised(13) == false, "position du fader 13");

            var latencies = new List<double>();
            for (int i = 0; i < 40; i++)
            {
                Interlocked.Exchange(ref heard, 0);
                long start = Stopwatch.GetTimestamp();
                server.SetFader(13, .8f);
                await FaderStudio.UntilAsync(() => Interlocked.Read(ref heard) != 0, "son");
                latencies.Add(Stopwatch.GetElapsedTime(start, Interlocked.Read(ref heard)).TotalMilliseconds);
                server.SetFader(13, 0);
                await live.WhenAsync(PlayerId.Cartridge1, PlayerState.Paused);
                await Task.Delay(i % 7); // Décale le geste par rapport aux blocs.
            }
            latencies.Sort();
            report.WriteLine($"Fader vers bloc rendu : médiane {latencies[20]:F1} ms, 95 % {latencies[37]:F1} ms, max {latencies[^1]:F1} ms");
            Assert.True(latencies[20] < 20, $"Médiane {latencies[20]:F1} ms");
        }
        finally
        {
            await stop.CancelAsync();
            await running.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }
}
