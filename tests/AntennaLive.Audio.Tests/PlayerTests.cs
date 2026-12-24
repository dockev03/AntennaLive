using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

[Collection(nameof(RenderProbe))]
public sealed class PlayerTests : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(44100, 2)]
    [InlineData(48000, 1)]
    [InlineData(48000, 2)]
    public async Task QuarterSecondToneKeepsPitchDurationAndChannels(int sampleRate, int channels)
    {
        await player.LoadAsync(WriteTone(sampleRate, channels, 0.25), CancellationToken.None);
        Assert.True(player.TryPlay());
        float[] output = new float[2 * 12500];
        Array.Fill(output, float.NaN);
        for (int block = 0; block < output.Length / 1000; block++)
            Render(output.AsSpan(block * 1000, 1000));

        var snapshot = player.Snapshot;
        Assert.Equal(PlayerState.Played, snapshot.State);
        Assert.InRange(snapshot.Frames, 11999, 12001);
        Assert.Equal(TimeSpan.FromMilliseconds(250), snapshot.Duration);
        Assert.InRange(Math.Abs((snapshot.Position - snapshot.Duration).TotalSeconds), 0, 1.0 / Player.SampleRate);
        Assert.Equal(0, snapshot.Underruns);
        int crossings = 0;
        for (int i = 2; i < snapshot.Frames * 2; i += 2)
        {
            if (output[i - 2] <= 0 && output[i] > 0)
                crossings++;
            Assert.Equal(channels == 1 ? output[i] : -output[i], output[i + 1], 4);
        }
        Assert.InRange(crossings, 109, 111);
        Assert.All(output.Skip((int)snapshot.Frames * 2), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task CommandsTakeEffectAtBlockBoundariesAndPauseFreezesTheClock()
    {
        var block = new float[960];
        Assert.True(player.TryPlay());
        AssertSilence(block, PlayerState.Empty, 0);
        await player.LoadAsync(WriteTone(), CancellationToken.None);
        Assert.Equal(PlayerState.Empty, player.Snapshot.State);
        AssertSilence(block, PlayerState.Loaded, 0);
        Assert.True(player.TryPlay());
        Render(block);
        Assert.Equal(PlayerState.Playing, player.Snapshot.State);
        Assert.Equal(TimeSpan.FromMilliseconds(10), player.Snapshot.Position);
        Assert.True(player.TryPause());
        AssertSilence(block, PlayerState.Paused, 480);
        AssertSilence(block, PlayerState.Paused, 480);
        Assert.True(player.TryPlay());
        Render(block);
        Assert.Equal(960, player.Snapshot.Frames);
        Assert.True(player.TryStop());
        AssertSilence(block, PlayerState.Loaded, 0);
        await player.UnloadAsync();
        AssertSilence(block, PlayerState.Empty, 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplayAfterStopOrEndStartsWithTheFirstFrame(bool stop)
    {
        await player.LoadAsync(WriteTone(44100, 2, 0.25), CancellationToken.None);
        player.TryPlay();
        var first = new float[960];
        Render(first);
        Assert.Equal(PlayerState.Ending, player.Snapshot.State);
        if (stop)
            player.TryStop();
        else
        {
            Render(new float[24000]);
            Assert.Equal(PlayerState.Played, player.Snapshot.State);
        }

        player.TryPlay();
        var block = new float[first.Length];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        do
        {
            await Task.Delay(1, timeout.Token);
            Render(block);
        } while (player.Snapshot.Frames == 0);
        Assert.Equal(first, block);
        Assert.Equal(480, player.Snapshot.Frames);
    }

    [Fact]
    public async Task DedicatedConsumerStreamsBeyondRingCapacityWithoutUiUpdates()
    {
        await player.LoadAsync(WriteTone(44100, 1, 1.25), CancellationToken.None);
        Assert.True(player.TryPlay());
        int caller = Environment.CurrentManagedThreadId;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await Task.Factory.StartNew(() =>
        {
            Assert.NotEqual(caller, Environment.CurrentManagedThreadId);
            var block = new float[960];
            long frames = 0;
            while (player.Snapshot.State != PlayerState.Played)
            {
                timeout.Token.ThrowIfCancellationRequested();
                Render(block);
                var snapshot = player.Snapshot;
                Assert.InRange(snapshot.Frames - frames, 0, block.Length / 2);
                if (frames == snapshot.Frames)
                    Thread.Sleep(1);
                frames = snapshot.Frames;
            }
        }, timeout.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Assert.InRange(player.Snapshot.Frames, 59999, 60001);
        Assert.False(player.Snapshot.DecodeFailed);
    }

    [Fact]
    public async Task FailedAndCancelledLoadsLeaveCurrentAudioIntact()
    {
        var path = WriteTone();
        await player.LoadAsync(path, CancellationToken.None);
        player.TryPlay();
        Render(new float[200]);
        await Assert.ThrowsAsync<FileNotFoundException>(() => player.LoadAsync(path + ".wav", CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => player.LoadAsync(path, new CancellationToken(true)));
        Render(new float[200]);
        Assert.Equal(200, player.Snapshot.Frames);
        Assert.Equal(PlayerState.Playing, player.Snapshot.State);
    }

    [Fact]
    public void FullQueueRejectsCommandsAndRecoversAfterOneBlock()
    {
        for (int i = 0; i < 64; i++)
            Assert.True(player.TryPlay());
        Assert.False(player.TryPause());
        Render(new float[2]);
        Assert.True(player.TryPause());
    }

    [Fact]
    public async Task RenderDoesNotAllocateWhileReadingOrApplyingCommands()
    {
        await player.LoadAsync(WriteTone(), CancellationToken.None);
        player.TryPlay();
        var block = new float[64];
        long allocated = await RenderProbe.MeasureAsync(() =>
        {
            Render(block);
            player.TryPause();
            player.TryPlay();
        }, () =>
        {
            for (int i = 0; i < 256; i++)
                Render(block);
        });
        Assert.Equal(0, allocated);
        Assert.Equal(257 * 32, player.Snapshot.Frames);
    }

    [Fact]
    public async Task StarvationPadsWithSilenceWithoutSkippingSourceFrames()
    {
        await player.LoadAsync(WriteTone(), CancellationToken.None);
        player.TryPlay();
        var output = new float[2 * Player.SampleRate];
        Array.Fill(output, float.NaN);
        Render(output);
        Assert.Equal(1, player.Snapshot.Underruns);
        // Environ 0,5 s d'avance ; le master tempo (AUD-19) en garde une part dans son correcteur jusqu'à la suite.
        long frames = player.Snapshot.Frames;
        Assert.InRange(frames, Player.SampleRate * 2 / 5, Player.SampleRate * 11 / 20);
        Assert.All(output.Skip(2 * (int)frames), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void RingWrapPreservesOrderAndOnlyDrainsAfterEof()
    {
        var pcm = new PcmBuffer(8);
        pcm.Write([1, 2, 3, 4, 5, 6]);
        Assert.Equal(4, pcm.Read(new float[4]));
        Assert.Equal(6, pcm.Free);
        pcm.Write([7, 8, 9, 10, 11, 12]);
        pcm.Finish();
        Assert.False(pcm.Drained);
        var result = new float[8];
        Assert.Equal(8, pcm.Read(result));
        Assert.Equal(new float[] { 5, 6, 7, 8, 9, 10, 11, 12 }, result);
        Assert.True(pcm.Drained);
    }

    private void AssertSilence(float[] block, PlayerState state, long frames)
    {
        Array.Fill(block, float.NaN);
        Render(block);
        Assert.All(block, sample => Assert.Equal(0, sample));
        Assert.Equal(state, player.Snapshot.State);
        Assert.Equal(frames, player.Snapshot.Frames);
    }

    private void Render(Span<float> block)
    {
        var bytes = MemoryMarshal.AsBytes(block);
        if (player.Read(bytes) != bytes.Length)
            throw new InvalidOperationException();
    }

    private string WriteTone(int sampleRate = 48000, int channels = 2, double seconds = 2)
    {
        string path = Path.Combine(directory.FullName, "tone.wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(sampleRate, 16, channels));
        int frames = (int)(seconds * sampleRate);
        var samples = new float[frames * channels];
        for (int frame = 0; frame < frames; frame++)
        {
            float value = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * frame / sampleRate));
            samples[frame * channels] = value;
            if (channels == 2)
                samples[frame * channels + 1] = -value;
        }
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}
