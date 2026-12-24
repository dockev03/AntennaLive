using System.Runtime.InteropServices;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Retour H24 (AZC-12, ADR-48) : connexion, réserve d'une seconde et isolation du programme dans le moteur.</summary>
[Collection(nameof(RenderProbe))]
public sealed class H24ReturnTests
{
    private const int Frames = 256;
    private static readonly Uri Source = new("http://radio.test/listen/radio/radio.mp3");

    [Fact]
    public async Task NothingIsAudibleBeforeOneSecondOfDecodedSound()
    {
        var factory = new FakeStreamDecoder.Factory();
        using var stream = new H24Stream(Source, factory.Open, TimeProvider.System);
        stream.Start();
        await FakeStreamDecoder.UntilAsync(() => factory.Opened == 1, "connexion");
        Assert.Null(stream.LastAudio);

        factory.Last.Push(.5);
        await FakeStreamDecoder.UntilAsync(() => stream.BufferedFrames == Player.SampleRate / 2, "une demi-seconde");
        Assert.NotNull(stream.LastAudio); // Réception : le voyant s'allume dès le son décodé, avant d'être audible.
        var block = new float[2 * Frames];
        Assert.Equal(0, stream.Render(block));

        factory.Last.Push(.5);
        await FakeStreamDecoder.UntilAsync(() => stream.BufferedFrames == Player.SampleRate, "une seconde");
        Assert.Equal(block.Length, stream.Render(block));
        Assert.All(block, sample => Assert.Equal(FakeStreamDecoder.Level, sample));
    }

    [Fact]
    public async Task AShortageRebuildsTheOneSecondReserve()
    {
        using var stream = await FakeStreamDecoder.PrimedAsync(1);
        var second = new float[2 * Player.SampleRate];
        Assert.Equal(second.Length, stream.Render(second));
        var block = new float[2 * Frames];
        Assert.Equal(0, stream.Render(block)); // Manque : plus rien jusqu'à une nouvelle seconde de réserve.
        Assert.Equal(0, stream.Render(block));
    }

    [Fact]
    public async Task ARefusedConnectionEndsWithoutSound()
    {
        var factory = new FakeStreamDecoder.Factory { Refuse = true };
        using var stream = new H24Stream(Source, factory.Open, TimeProvider.System);
        stream.Start();
        await FakeStreamDecoder.UntilAsync(() => stream.Ended, "fin");
        Assert.True(stream.OpenFailed);
        Assert.Null(stream.LastAudio);
    }

    [Fact]
    public async Task TheEndOfTheStreamIsReportedAndTheDecoderClosed()
    {
        var factory = new FakeStreamDecoder.Factory();
        using var stream = new H24Stream(Source, factory.Open, TimeProvider.System);
        stream.Start();
        await FakeStreamDecoder.UntilAsync(() => factory.Opened == 1, "connexion");
        factory.Last.Push(.1);
        factory.Last.End();
        await FakeStreamDecoder.UntilAsync(() => stream.Ended && factory.Last.Disposed, "fin du flux");
        Assert.False(stream.OpenFailed);
        Assert.NotNull(stream.LastAudio);
    }

    [Fact]
    public async Task StoppingReleasesAThreadWaitingForSound()
    {
        var factory = new FakeStreamDecoder.Factory();
        var stream = new H24Stream(Source, factory.Open, TimeProvider.System);
        stream.Start();
        await FakeStreamDecoder.UntilAsync(() => factory.Opened == 1, "connexion");
        stream.Dispose();
        await FakeStreamDecoder.UntilAsync(() => factory.Last.Disposed, "décodeur fermé");
        Assert.True(stream.Ended);
    }

    [Fact]
    public async Task ReturnGoesToItsPairAndToThePflNeverToThePlayersOrTheMix()
    {
        await using var players = new StudioPlayers();
        using var stream = await FakeStreamDecoder.PrimedAsync();
        players.H24Return.Route = new H24Route(stream, 29, Pfl: true);

        var console = Console(players);
        for (int channel = 0; channel < RoutingMatrix.ChannelCount; channel++)
        {
            // Paire 29/30 de la tranche d'écoute studio et paire 31/32 de la pré-écoute ; aucune autre.
            float expected = channel is 28 or 29 or 30 or 31 ? FakeStreamDecoder.Level : 0;
            Assert.All(Channel(console, channel), sample => Assert.Equal(expected, sample));
        }

        var mix = new float[2 * Frames];
        players.MixProgram.Read(MemoryMarshal.AsBytes(mix.AsSpan()));
        Assert.All(mix, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task WithoutPflTheReturnStaysOnItsPair()
    {
        await using var players = new StudioPlayers();
        using var stream = await FakeStreamDecoder.PrimedAsync();
        players.H24Return.Route = new H24Route(stream, 29, Pfl: false);
        var console = Console(players);
        Assert.All(Channel(console, 28), sample => Assert.Equal(FakeStreamDecoder.Level, sample));
        Assert.All(Channel(console, 30), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task ATitlePreviewCutsTheReturnOnThePflOnly()
    {
        using var stream = await FakeStreamDecoder.PrimedAsync();
        var h24 = new H24Return { Route = new H24Route(stream, 29, Pfl: true) };
        var output = new float[Frames * RoutingMatrix.ChannelCount];
        h24.RenderConsole(output, RoutingMatrix.ChannelCount, Frames, RoutingMatrix.Default, previewIdle: false);
        Assert.All(Channel(output, 28), sample => Assert.Equal(FakeStreamDecoder.Level, sample));
        Assert.All(Channel(output, 30), sample => Assert.Equal(0, sample));

        Assert.True(H24Return.IsIdle(PlayerState.Empty));
        Assert.True(H24Return.IsIdle(PlayerState.Played));
        Assert.False(H24Return.IsIdle(PlayerState.Loaded));
        Assert.False(H24Return.IsIdle(PlayerState.Playing));
        Assert.False(H24Return.IsIdle(PlayerState.Paused));
    }

    [Fact]
    public async Task APairUsedByAPlayerNeverReceivesTheReturn()
    {
        await using var players = new StudioPlayers();
        players.Routing = new RoutingMatrix([1, 3, 29, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 31]);
        using var stream = await FakeStreamDecoder.PrimedAsync();
        players.H24Return.Route = new H24Route(stream, 29, Pfl: false);
        var console = Console(players);
        Assert.All(console, sample => Assert.Equal(0, sample));

        Assert.False(H24Return.IsFreePair(players.Routing, 29));
        Assert.False(H24Return.IsFreePair(players.Routing, 31)); // Pré-écoute.
        Assert.True(H24Return.IsFreePair(players.Routing, 5));
        Assert.False(H24Return.IsFreePair(players.Routing, 6));
        Assert.False(H24Return.IsFreePair(players.Routing, 32));
        Assert.False(H24Return.IsFreePair(players.Routing, 0));
    }

    [Fact]
    public async Task RenderingTheReturnDoesNotAllocate()
    {
        await using var players = new StudioPlayers();
        using var stream = await FakeStreamDecoder.PrimedAsync(2);
        players.H24Return.Route = new H24Route(stream, 29, Pfl: true);
        var buffer = new byte[Frames * RoutingMatrix.ChannelCount * sizeof(float)];
        long bytes = await RenderProbe.MeasureAsync(() => players.Read(buffer), () =>
        {
            for (int i = 0; i < 100; i++)
                players.Read(buffer);
        });
        Assert.Equal(0, bytes);
    }

    private static float[] Console(StudioPlayers players)
    {
        var samples = new float[Frames * RoutingMatrix.ChannelCount];
        players.Read(MemoryMarshal.AsBytes(samples.AsSpan()));
        return samples;
    }

    private static IEnumerable<float> Channel(float[] interleaved, int channel)
    {
        for (int i = channel; i < interleaved.Length; i += RoutingMatrix.ChannelCount)
            yield return interleaved[i];
    }
}
