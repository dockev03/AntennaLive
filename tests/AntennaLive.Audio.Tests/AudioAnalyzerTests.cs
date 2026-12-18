using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class AudioAnalyzerTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData(1, -3.01)]
    [InlineData(2, 0.0)]
    public async Task MeasuresReferenceToneWithPerChannelEnergy(int channels, double expectedLufs)
    {
        string path = WriteWave(channels, 48000 * 2, i => (float)Math.Sin(2 * Math.PI * 997 * i / 48000));
        var result = await AudioAnalyzer.AnalyzeAsync(path, default);
        Assert.InRange(result.LoudnessLufs!.Value, expectedLufs - 0.05, expectedLufs + 0.05);
    }

    [Fact]
    public async Task WaveformAndEdgeSilenceIncludePartialLastWindow()
    {
        string path = WriteWave(1, 12000, i => i is >= 4800 and < 9600 ? 0.5f : 0);
        var result = await AudioAnalyzer.AnalyzeAsync(path, default);
        Assert.Equal(new byte[] { 0, 128, 0 }, result.Waveform);
        Assert.Equal(TimeSpan.FromMilliseconds(250).Ticks, result.DurationTicks);
        Assert.Equal(TimeSpan.FromMilliseconds(100).Ticks, result.LeadingSilenceTicks);
        Assert.Equal(TimeSpan.FromMilliseconds(50).Ticks, result.TrailingSilenceTicks);
        Assert.Null(result.LoudnessLufs);
    }

    [Fact]
    public async Task SilenceThresholdIsAdjustableAndThePeakIsMeasured()
    {
        // 0,01 = -40 dBFS : du son au seuil par défaut (-50), du silence à -30.
        string path = WriteWave(1, 48000, i => i < 4800 ? 0.01f : i < 43200 ? -0.5f : 0.01f);
        var standard = await AudioAnalyzer.AnalyzeAsync(path, default);
        Assert.Equal(0, standard.LeadingSilenceTicks);
        Assert.Equal(0, standard.TrailingSilenceTicks);
        Assert.Equal(-6.0206, standard.PeakDbfs!.Value, 3);

        var strict = await AudioAnalyzer.AnalyzeAsync(path, -30, default);
        Assert.Equal(TimeSpan.FromMilliseconds(100).Ticks, strict.LeadingSilenceTicks);
        Assert.Equal(TimeSpan.FromMilliseconds(100).Ticks, strict.TrailingSilenceTicks);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => AudioAnalyzer.AnalyzeAsync(path, 1, default));
    }

    [Fact]
    public async Task SilentFileHasNoPeak()
    {
        var result = await AudioAnalyzer.AnalyzeAsync(WriteWave(1, 4800, _ => 0), default);
        Assert.Null(result.PeakDbfs);
    }

    private string WriteWave(int channels, int frames, Func<int, float> value)
    {
        var path = Path.Combine(directory.FullName, "analysis.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, channels));
        for (int i = 0; i < frames; i++)
        {
            float sample = value(i);
            for (int c = 0; c < channels; c++)
                writer.WriteSample(sample);
        }
        return path;
    }

    public void Dispose() => directory.Delete(true);
}
