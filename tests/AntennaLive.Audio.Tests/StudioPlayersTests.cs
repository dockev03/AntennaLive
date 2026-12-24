using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

[Collection(nameof(RenderProbe))]
public sealed class StudioPlayersTests : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(32)]
    [InlineData(33)]
    public void RejectsInvalidOrSharedPairs(int channel)
    {
        int[] routes = RoutingMatrix.Default.ToArray();
        routes[0] = channel;
        Assert.Throws<ArgumentException>(() => new RoutingMatrix(routes));
        Assert.Throws<ArgumentException>(() => new RoutingMatrix(routes.AsSpan(1)));
    }

    [Fact]
    public async Task AllPlayersRemainIsolatedAcrossPairSwapAndLargeBlocks()
    {
        Assert.Equal(32, players.WaveFormat.Channels);
        Assert.Equal(48000, players.WaveFormat.SampleRate);
        Assert.Equal(WaveFormatEncoding.IeeeFloat, players.WaveFormat.Encoding);
        foreach (var id in Enum.GetValues<PlayerId>())
            await StartAsync(id);

        var block = new float[32 * 4097];
        Array.Fill(block, float.NaN);
        Render(block);
        AssertChannels(block, players.Routing);
        var routes = players.Routing.ToArray();
        routes[(int)PlayerId.DeckA] = 31;
        routes[(int)PlayerId.Preview] = 29;
        players.Routing = new RoutingMatrix(routes);
        Array.Fill(routes, 1);
        Render(block);
        AssertChannels(block, players.Routing);
        Assert.Equal(31, players.Routing[PlayerId.DeckA]);
        Assert.Equal(29, players.Routing[PlayerId.Preview]);
        foreach (var id in Enum.GetValues<PlayerId>())
            Assert.Equal(8194, players[id].Snapshot.Frames);
    }

    private static void AssertChannels(float[] block, RoutingMatrix matrix)
    {
        var expected = new float[32];
        foreach (var id in Enum.GetValues<PlayerId>())
        {
            int index = matrix[id] - 1;
            expected[index] = Value(id);
            expected[index + 1] = -Value(id);
        }
        for (int i = 0; i < block.Length; i += 32)
            Assert.True(block.AsSpan(i, 32).SequenceEqual(expected));
    }

    [Fact]
    public async Task PauseAndPartialFrameLeaveNoResidualAudio()
    {
        await StartAsync(PlayerId.DeckB);
        var block = new float[32 * 128 + 1];
        Array.Fill(block, float.NaN);
        Render(block);
        Assert.Equal(Value(PlayerId.DeckB), block[2]);
        Assert.Equal(0, block[^1]);
        players[PlayerId.DeckB].TryPause();
        Render(block);
        Assert.All(block, value => Assert.Equal(0, value));
        Assert.Equal(128, players[PlayerId.DeckB].Snapshot.Frames);
    }

    [Fact]
    public async Task DisconnectPausesAllSourcesEvenWithQueuedPlaybackAndFullQueue()
    {
        await StartAsync(PlayerId.DeckA);
        await StartAsync(PlayerId.Preview);
        var block = new float[32 * 128];
        Render(block);
        for (int i = 0; i < 64; i++)
            Assert.True(players[PlayerId.Preview].TryPlay());
        players.PauseAll();
        Render(block);
        Assert.All(block, value => Assert.Equal(0, value));
        Assert.Equal(PlayerState.Paused, players[PlayerId.DeckA].Snapshot.State);
        Assert.Equal(PlayerState.Paused, players[PlayerId.Preview].Snapshot.State);
        Assert.Equal(128, players[PlayerId.Preview].Snapshot.Frames);
    }

    [Fact]
    public async Task ProgrammeStartCancelsTheToneInItsFirstRenderBlock()
    {
        var block = new float[32 * 128];
        Assert.True(players.TryStartOutputTest(players.Routing, PlayerId.DeckA, false));
        Render(block);
        Assert.NotEqual(0f, block[12 * 32]);

        await StartAsync(PlayerId.Cartridge1);
        Render(block);
        Assert.Equal(0f, block[12 * 32]);
        Assert.Equal(Value(PlayerId.Cartridge1), block[players.Routing[PlayerId.Cartridge1] - 1]);
        Assert.False(players.TryStartOutputTest(players.Routing, PlayerId.DeckA, false));

        Assert.True(players[PlayerId.Cartridge1].TryPause());
        Render(block);
        Assert.All(block, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public async Task RenderIncludingRouteChangesDoesNotAllocate()
    {
        await StartAsync(PlayerId.DeckA);
        await StartAsync(PlayerId.Preview);
        var block = new float[32 * 64];
        var routes = players.Routing.ToArray();
        routes[0] = 29;
        var alternate = new RoutingMatrix(routes);
        long bytes = await RenderProbe.MeasureAsync(() => Render(block), () =>
        {
            for (int i = 0; i < 128; i++)
            {
                players.Routing = i % 2 == 0 ? RoutingMatrix.Default : alternate;
                Render(block);
            }
        });
        Assert.Equal(0, bytes);
        Assert.Equal(129 * 64, players[PlayerId.Preview].Snapshot.Frames);
    }

    private static float Value(PlayerId id) => ((int)id + 1) / 32f;

    private async Task StartAsync(PlayerId id)
    {
        string path = Path.Combine(directory.FullName, $"{id}.wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            float[] samples = new float[24000];
            for (int i = 0; i < samples.Length; i += 2)
            {
                samples[i] = Value(id);
                samples[i + 1] = -Value(id);
            }
            writer.WriteSamples(samples, 0, samples.Length);
        }
        await players[id].LoadAsync(path, default);
        Assert.True(players[id].TryPlay());
    }

    private void Render(Span<float> block)
    {
        var bytes = MemoryMarshal.AsBytes(block);
        if (players.Read(bytes) != bytes.Length)
            throw new InvalidOperationException();
    }

    public async ValueTask DisposeAsync()
    {
        await players.DisposeAsync();
        directory.Delete(true);
    }
}
