using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class MarkerPlaybackTests : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();

    [Fact]
    public async Task CueInIsTheFirstFrameOnStartAndAfterRewind()
    {
        var path = WriteTrack(frame => frame < 5 ? 0.25f : 0.75f);
        await StartAsync(path, new(CueIn: AtFrame(5)));
        Assert.Equal(0.75f, Render(1)[0]);
        Assert.True(player.TryStop());
        Assert.Equal(0, Render(1)[0]);
        Assert.True(player.TryPlay());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        float[] samples;
        do
        {
            await Task.Delay(1, timeout.Token);
            samples = Render(1);
        } while (player.Snapshot.Frames == 0);

        Assert.Equal(0.75f, samples[0]);
    }

    [Fact]
    public async Task CueOutIsExclusiveEvenInTheMiddleOfARenderBlock()
    {
        var path = WriteTrack(frame => frame < 1203 ? 0.25f : 0.75f);
        await StartAsync(path, new(CueIn: AtFrame(5), CueOut: AtFrame(1203)));
        var samples = Render(1216);
        Assert.All(samples[..(1198 * 2)], sample => Assert.Equal(0.25f, sample));
        Assert.All(samples[(1198 * 2)..], sample => Assert.Equal(0, sample));
        Assert.Equal(PlayerState.Played, player.Snapshot.State);
        Assert.Equal(1198, player.Snapshot.Frames);
    }

    [Theory]
    [InlineData(12, 4)]
    [InlineData(9, 1)]
    public async Task FadeStartsAtItsMarkerAndReachesZeroOnTheLastFrameBeforeCueOut(int cueOut, int length)
    {
        var path = WriteTrack(_ => 1);
        var globalFade = new FadeSettings(TimeSpan.Zero, TimeSpan.FromSeconds(1), TimeSpan.Zero, FadeCurve.Linear);
        await StartAsync(path, new(CueIn: AtFrame(2), FadeOut: AtFrame(8), CueOut: AtFrame(cueOut)), globalFade);
        var samples = Render(16);
        Assert.All(samples[..12], sample => Assert.Equal(1, sample));
        for (int frame = 0; frame < length; frame++)
        {
            float expected = length == 1 ? 0 : 1 - (float)frame / (length - 1);
            Assert.Equal(expected, samples[(6 + frame) * 2], 5);
            Assert.Equal(expected, samples[(6 + frame) * 2 + 1], 5);
        }
        Assert.All(samples[((6 + length) * 2)..], sample => Assert.Equal(0, sample));
    }

    private async Task StartAsync(string path, PlaybackMarkers markers, FadeSettings? fades = null)
    {
        await player.PreloadAsync(path, default, fades, markers);
        Assert.True(player.TryStartNext());
    }

    private static TimeSpan AtFrame(int frame) => TimeSpan.FromSeconds((double)frame / Player.SampleRate);

    private string WriteTrack(Func<int, float> value)
    {
        var path = Path.Combine(directory.FullName, "markers.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        for (int frame = 0; frame < 1800; frame++)
        {
            writer.WriteSample(value(frame));
            writer.WriteSample(value(frame));
        }
        return path;
    }

    private float[] Render(int frames)
    {
        var samples = new float[frames * 2];
        player.Read(MemoryMarshal.AsBytes(samples.AsSpan()));
        return samples;
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}
