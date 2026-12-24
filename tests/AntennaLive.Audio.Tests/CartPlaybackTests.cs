using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

// Cart wall engine rules (CW-04, CW-05). Time is counted in rendered frames, never in wall time.
[Collection(nameof(RenderProbe))]
public sealed class CartPlaybackTests : IAsyncDisposable
{
    private const int Fade = 480;
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(10);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();

    [Fact]
    public async Task FadeStopRampsLinearlyToSilenceThenStopsTheLane()
    {
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default);
        Render(100);
        Assert.True(player.TryFadeStop(FadeTime));
        var output = Render(2 * Fade);

        Assert.Equal(.5f, output[0], 4);
        for (int frame = 1; frame < Fade; frame++)
            Assert.Equal(.5f * (1 - frame / (Fade - 1f)), output[2 * frame], 4);
        Assert.All(output.Skip(2 * Fade), sample => Assert.Equal(0, sample));
        Assert.Equal(PlayerState.Played, player.Snapshot.State);
    }

    [Fact]
    public async Task ZeroDurationFadeStopIsAHardStop()
    {
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default);
        Render(100);
        Assert.True(player.TryFadeStop(TimeSpan.Zero));
        var output = Render(10);
        Assert.All(output, sample => Assert.Equal(0, sample));
        Assert.Equal(PlayerState.Loaded, player.Snapshot.State);
    }

    [Fact]
    public async Task ASecondFadeStopDoesNotRestartTheRamp()
    {
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default);
        Render(100);
        player.TryFadeStop(FadeTime);
        Render(Fade / 2);
        player.TryFadeStop(FadeTime);
        Render(Fade / 2);
        Assert.Equal(PlayerState.Played, player.Snapshot.State);
        Assert.Equal(100 + Fade, player.Snapshot.Frames);
    }

    [Fact]
    public async Task PlayingAgainAfterAFadeStopRestartsFromTheBeginning()
    {
        await player.PlayReplacingAsync(Ramp(48000), TimeSpan.Zero, null, false, default);
        Render(1000);
        player.TryFadeStop(FadeTime);
        Render(Fade);
        Assert.True(player.TryPlay());
        await RenderUntilPlayingAsync();

        var snapshot = player.Snapshot;
        Assert.Equal(PlayerState.Playing, snapshot.State);
        Assert.True(snapshot.Frames < 1000);
    }

    [Fact]
    public async Task ReplacementStartsTheNewSoundAtFullGainWhileTheOldOneFades()
    {
        await player.PlayReplacingAsync(Constant(.4f), TimeSpan.Zero, null, false, default);
        Render(100);
        await player.PlayReplacingAsync(Constant(.2f), FadeTime, null, false, default);
        var output = Render(2 * Fade);

        Assert.Equal(.2f + .4f, output[0], 4);
        for (int frame = 0; frame < Fade; frame++)
            Assert.Equal(.2f + .4f * (1 - frame / (Fade - 1f)), output[2 * frame], 4);
        Assert.All(output.Where((_, index) => index >= 2 * Fade && index % 2 == 0), sample => Assert.Equal(.2f, sample, 4));
        Assert.Equal(PlayerState.Playing, player.Snapshot.State);
    }

    [Fact]
    public async Task ReplacementWithoutFadeIsAHardCut()
    {
        await player.PlayReplacingAsync(Constant(.4f), TimeSpan.Zero, null, false, default);
        Render(100);
        await player.PlayReplacingAsync(Constant(.2f), TimeSpan.Zero, null, false, default);
        var output = Render(20);
        Assert.All(output, sample => Assert.Equal(.2f, sample, 4));
    }

    [Fact]
    public async Task ALoopKeepsPlayingAndRepeatsTheFileWithoutGaps()
    {
        const int length = 4800;
        await player.PlayReplacingAsync(Ramp(length), TimeSpan.Zero, null, true, default);
        var output = Render(3 * length + 1000);

        var snapshot = player.Snapshot;
        Assert.Equal(PlayerState.Playing, snapshot.State);
        Assert.Equal(0, snapshot.Underruns);
        for (int frame = 0; frame < 2 * length; frame++)
            Assert.Equal(output[2 * frame], output[2 * (frame + length)], 4);
        Assert.Contains(output, sample => sample > .4f);
    }

    [Fact]
    public async Task WithoutLoopTheSameFileEndsAfterOnePass()
    {
        const int length = 4800;
        await player.PlayReplacingAsync(Ramp(length), TimeSpan.Zero, null, false, default);
        Render(length + 1000);
        Assert.Equal(PlayerState.Played, player.Snapshot.State);
    }

    [Fact]
    public async Task ALoopCanBeReplacedAndFadedOut()
    {
        await player.PlayReplacingAsync(Constant(.5f, 2400), TimeSpan.Zero, null, true, default);
        Render(10_000);
        player.TryFadeStop(FadeTime);
        var output = Render(2 * Fade);
        Assert.Equal(.5f, output[0], 4);
        Assert.All(output.Skip(2 * Fade), sample => Assert.Equal(0, sample));
        Assert.Equal(PlayerState.Played, player.Snapshot.State);
    }

    [Theory]
    [InlineData(6, .5f * 1.9952623f)]
    [InlineData(-6, .5f * .5011872f)]
    [InlineData(0, .5f)]
    public async Task TheButtonGainScalesTheSamplesAtPlayback(double gainDb, float expected)
    {
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default, gainDb: gainDb);
        Assert.Equal(expected, Render(10)[0], 4);
    }

    [Fact]
    public async Task TheButtonGainComesOnTopOfTheLoudnessNormalisation()
    {
        // -24 LUFS vers la cible -18 : +6 dB de normalisation (crête -12 dBFS, pas de plafond atteint). -6 dB de case : retour à 1.
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default, new(-24, -12), gainDb: -6);
        Assert.Equal(.5f, Render(10)[0], 3);

        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default, new(-24, -12), gainDb: 0);
        Assert.Equal(.5f * 1.9952623f, Render(10)[0], 3);
    }

    [Fact]
    public async Task NewCommandsDoNotAllocateInTheRenderCallback()
    {
        await player.PlayReplacingAsync(Constant(.5f), TimeSpan.Zero, null, false, default);
        await player.PlayReplacingAsync(Constant(.3f), FadeTime, null, true, default);
        var block = new float[64];
        long allocated = await RenderProbe.MeasureAsync(() => Render(block), () =>
        {
            player.TryFadeStop(FadeTime);
            for (int i = 0; i < 40; i++)
                Render(block);
            player.TryPlay();
            for (int i = 0; i < 40; i++)
                Render(block);
        });
        Assert.Equal(0, allocated);
    }

    private float[] Render(int frames)
    {
        var output = new float[2 * frames];
        Render(output);
        return output;
    }

    private void Render(float[] block) => player.Read(MemoryMarshal.AsBytes(block.AsSpan()));

    // The decoder republishes its ring after a rewind: the lane stays silent until then.
    private async Task RenderUntilPlayingAsync()
    {
        var block = new float[64];
        Render(block);
        for (int attempt = 0; attempt < 500 && player.Snapshot.Frames == 0; attempt++)
        {
            Render(block);
            if (player.Snapshot.Frames == 0)
                await Task.Delay(5);
        }
    }

    private string Constant(float value, int frames = 48000) => Write(_ => value, frames);

    private string Ramp(int frames) => Write(frame => .5f * frame / frames, frames);

    private string Write(Func<int, float> sample, int frames)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid()}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        for (int i = 0; i < frames; i++)
        {
            writer.WriteSample(sample(i));
            writer.WriteSample(sample(i));
        }
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}
