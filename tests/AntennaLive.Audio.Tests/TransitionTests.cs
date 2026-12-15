using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class TransitionTests : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private Player Deck => players[PlayerId.DeckA];

    [Fact]
    public async Task PreloadingDoesNotInterruptAndFailedReplacementKeepsTheReadyTrack()
    {
        await StartAsync();
        await Deck.PreloadAsync(Write(0, .25f), default);
        await Deck.PreloadAsync(Write(0, .5f), default);
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            Deck.PreloadAsync(Path.Combine(directory.FullName, "missing.wav"), default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Deck.PreloadAsync(Write(0, 1), new CancellationToken(true)));

        Assert.True(Deck.HasNext);
        Assert.Equal([.5f, 0, .5f, 0], Read(2));
        Assert.True(Deck.TryStartNext());
        Assert.False(Deck.HasNext);
        Assert.False(Deck.TryStartNext());
        Assert.Equal([0, .5f], Read(1));
        Assert.Equal(1, Deck.Snapshot.Frames);
        Assert.Equal(0, Deck.Snapshot.Underruns);
    }

    [Fact]
    public async Task FullQueueDoesNotConsumePreloadAndUnloadingReleasesBothFiles()
    {
        var current = Write(.25f, 0);
        var next = Write(0, .5f);
        await Deck.LoadAsync(current, default);
        await Deck.PreloadAsync(next, default);
        for (int i = 1; i < 64; i++)
            Assert.True(Deck.TryPlay());
        Assert.False(Deck.TryStartNext());
        Assert.True(Deck.HasNext);
        Assert.Equal([.25f, 0], Read(1));
        await Deck.UnloadAsync();
        Assert.False(Deck.TryStartNext());
        Assert.Equal([0f, 0], Read(1));
        using var a = File.Open(current, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var b = File.Open(next, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(FadeCurve.Linear)]
    [InlineData(FadeCurve.EqualPower)]
    public async Task DefaultFadesFollowSourceFramesAndCanBeOverridden(FadeCurve curve)
    {
        players.DefaultFades = new FadeSettings(Duration(5), Duration(3), Duration(10), curve);
        var path = Write(1, -1, 10);
        await Deck.PreloadAsync(path, default);
        players.DefaultFades = FadeSettings.None;
        Assert.True(Deck.TryStartNext());
        float half = curve == FadeCurve.Linear ? .5f : MathF.Sqrt(.5f);
        var audio = Read(3).Concat(Read(8)).ToArray();
        Assert.Equal(0, audio[0]);
        Assert.Equal(half, audio[4], 6);
        Assert.Equal(1, audio[8]);
        Assert.Equal(1, audio[14]);
        Assert.Equal(half, audio[16], 6);
        Assert.Equal(0, audio[18]);
        Assert.Equal(0, audio[20]);
        for (int i = 0; i < audio.Length; i += 2)
            Assert.Equal(audio[i], -audio[i + 1]);
        Assert.Equal(PlayerState.Played, Deck.Snapshot.State);

        players.DefaultFades = new FadeSettings(Duration(5), Duration(3), Duration(10), curve);
        await Deck.LoadAsync(path, default, FadeSettings.None);
        Deck.TryPlay();
        Assert.Equal([1f, -1], Read(1));
    }

    [Theory]
    [InlineData(FadeCurve.Linear)]
    [InlineData(FadeCurve.EqualPower)]
    public async Task CrossfadeSpansBlocksAndPauseFreezesBothSources(FadeCurve curve)
    {
        await StartAsync();
        await Deck.PreloadAsync(Write(0, .5f), default,
            new FadeSettings(Duration(20), TimeSpan.Zero, Duration(5), curve));
        Assert.True(Deck.TryStartNext());
        var first = Read(2);
        players.PauseAll();
        Assert.Equal([0f, 0], Read(1));
        Assert.Equal(2, Deck.Snapshot.Frames);
        Deck.TryPlay();
        var audio = first.Concat(Read(5)).ToArray();
        for (int i = 0; i < 7; i++)
        {
            float t = Math.Min(1, i / 4f);
            float left = curve == FadeCurve.Linear ? 1 - t : MathF.Cos(t * MathF.PI / 2);
            float right = curve == FadeCurve.Linear ? t : MathF.Sin(t * MathF.PI / 2);
            Assert.Equal(.5f * left, audio[2 * i], 6);
            Assert.Equal(.5f * right, audio[2 * i + 1], 6);
        }
        Assert.Equal(7, Deck.Snapshot.Frames);
    }

    [Theory]
    [InlineData(4, 20)]
    [InlineData(20, 3)]
    public async Task OverlapIsBoundedByBothFiles(int currentLength, int nextLength)
    {
        await StartAsync(currentLength);
        await Deck.PreloadAsync(Write(0, .5f, nextLength), default, Crossfade(100));
        Assert.True(Deck.TryStartNext());
        Assert.Equal([.5f, 0, .25f, .25f, 0, .5f], Read(3));
        Assert.Equal(nextLength == 3 ? PlayerState.Played : PlayerState.Ending, Deck.Snapshot.State);
    }

    [Fact]
    public async Task OneFrameCrossfadeCutsImmediatelyAndStopCancelsTheTail()
    {
        await StartAsync();
        await Deck.PreloadAsync(Write(0, .5f), default, Crossfade(1));
        Assert.True(Deck.TryStartNext());
        Assert.Equal([0f, .5f], Read(1));
        await Deck.PreloadAsync(Write(.25f, 0), default, Crossfade(50));
        Assert.True(Deck.TryStartNext());
        Assert.Equal([0f, .5f], Read(1));
        Deck.TryStop();
        Assert.Equal([0f, 0], Read(1));
        Assert.Equal(PlayerState.Loaded, Deck.Snapshot.State);
        Deck.TryPlay();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        float[] audio;
        do
        {
            await Task.Delay(1, timeout.Token);
            audio = Read(1);
        } while (Deck.Snapshot.Frames == 0);
        Assert.Equal([.25f, 0], audio);
    }

    [Fact]
    public async Task StartingDuringFadeOutKeepsCurrentLevelAndReleasesOutgoingFile()
    {
        var path = Write(1, 0, 9);
        await Deck.LoadAsync(path, default, new FadeSettings(default, Duration(5), default, FadeCurve.Linear));
        Deck.TryPlay();
        Read(6);
        await Deck.PreloadAsync(Write(0, 1), default, Crossfade(3));
        Assert.True(Deck.TryStartNext());
        Assert.Equal([.5f, 0, .25f, .5f, 0, 1], Read(3));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            try
            {
                using var released = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                break;
            }
            catch (IOException)
            {
                await Task.Delay(10, timeout.Token);
            }
        }
        Assert.Equal([0f, 1], Read(1));
    }

    [Fact]
    public async Task StreamedFadeOutAdvancesOnlyOnDecodedFramesAcrossRingRefills()
    {
        const int length = 36000;
        const int release = 30000;
        await Deck.PreloadAsync(Write(1, -1, length), default,
            new FadeSettings(default, Duration(release), default, FadeCurve.Linear));
        Assert.True(Deck.TryStartNext());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (Deck.Snapshot.State != PlayerState.Played)
        {
            timeout.Token.ThrowIfCancellationRequested();
            int position = (int)Deck.Snapshot.Frames;
            var audio = Read(777);
            int consumed = (int)Deck.Snapshot.Frames - position;
            for (int i = 0; i < consumed; i++)
            {
                float gain = Math.Min(1, (length - 1 - position - i) / (release - 1f));
                Assert.Equal(gain, audio[i * 2], 1e-7f);
                Assert.Equal(-gain, audio[i * 2 + 1], 1e-7f);
            }
            Assert.True(audio.AsSpan(consumed * 2).IndexOfAnyExcept(0f) < 0);
            if (consumed == 0)
                await Task.Delay(1, timeout.Token);
        }
        Assert.Equal(length, Deck.Snapshot.Frames);
    }

    [Fact]
    public async Task LargeCrossfadeStaysOnRoutedPairWithoutAllocating()
    {
        await StartAsync();
        var routes = players.Routing.ToArray();
        routes[0] = 29;
        players.Routing = new RoutingMatrix(routes);
        await Deck.PreloadAsync(Write(0, .5f), default, Crossfade(4501));
        var output = new float[5000 * 32];
        var bytes = MemoryMarshal.AsBytes(output.AsSpan());
        players.Read(bytes[..(32 * sizeof(float))]);
        Assert.True(Deck.TryStartNext());
        long before = GC.GetAllocatedBytesForCurrentThread();
        players.Read(bytes);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        for (int i = 0; i < 5000; i++)
        {
            float t = Math.Min(i / 4500f, 1);
            Assert.Equal(.5f * (1 - t), output[i * 32 + 28], 6);
            Assert.Equal(.5f * t, output[i * 32 + 29], 6);
            output[i * 32 + 28] = output[i * 32 + 29] = 0;
        }
        Assert.True(output.AsSpan().IndexOfAnyExcept(0f) < 0);
    }

    [Fact]
    public void InvalidFadesAreRejectedBeforePlayback()
    {
        var negative = TimeSpan.FromTicks(-1);
        Assert.Throws<ArgumentOutOfRangeException>(() => new FadeSettings(negative, default, default, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FadeSettings(default, negative, default, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FadeSettings(default, default, negative, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FadeSettings(default, default, default, (FadeCurve)2));
    }

    private static FadeSettings Crossfade(int frames) => new(default, default, Duration(frames), FadeCurve.Linear);
    private static TimeSpan Duration(int frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);

    private async Task StartAsync(int frames = 10000)
    {
        await Deck.LoadAsync(Write(.5f, 0, frames), default);
        Assert.True(Deck.TryPlay());
        Assert.Equal([.5f, 0], Read(1));
    }

    private float[] Read(int frames)
    {
        float[] output = new float[frames * 2];
        Deck.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        return output;
    }

    private string Write(float left, float right, int frames = 10000)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid()}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        for (int i = 0; i < frames; i++)
        {
            writer.WriteSample(left);
            writer.WriteSample(right);
        }
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await players.DisposeAsync();
        directory.Delete(true);
    }
}
