using System.Globalization;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class LocalAirSourceTests : IDisposable
{
    private const int Rate = 8000;
    private static readonly DateTime Start = new(2026, 12, 28, 17, 0, 0, DateTimeKind.Utc);

    private readonly string folder = Directory.CreateTempSubdirectory("airsource").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private LocalAirSource Source => new(folder);

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);

    private string PathAt(double second) => Path.Combine(folder,
        Start.AddSeconds(second).ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".wav");

    private string Add(double second, double length, short value, int rate = Rate, int channels = 1)
    {
        string path = PathAt(second);
        using var writer = new WaveFileWriter(path, new WaveFormat(rate, 16, channels));
        var samples = new short[(int)(length * rate) * channels];
        Array.Fill(samples, value);
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    private async Task<short[]> Export(IAirPassage passage, double from, double to)
    {
        string path = Path.Combine(folder, "extract.out");
        await passage.ExportAsync(Seconds(from), Seconds(to), path, default);
        using var reader = new WaveFileReader(path);
        var bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        var samples = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    private Task<IAirPassage> Open(double from, double to) =>
        Source.OpenAsync(Start.AddSeconds(from), Start.AddSeconds(to), default);

    [Fact]
    public async Task TheRangeGoesFromTheOldestSoundToTheEndOfTheNewest()
    {
        Assert.Null(await Source.GetRangeAsync(default));
        Add(0, 1, 1);
        Add(10, 2, 1);
        File.WriteAllBytes(PathAt(20), [0]); // illisible

        var range = await Source.GetRangeAsync(default);

        Assert.Equal(new AirRange(Start, Start.AddSeconds(12)), range);
    }

    [Fact]
    public async Task AHoleBetweenTwoFilesIsSilenceAtItsRealTime()
    {
        Add(0, 1, 1000);
        Add(3, 1, 2000);

        var passage = await Open(0, 4);
        var samples = await Export(passage, 0, 4);

        Assert.Equal([new AirGap(Seconds(1), Seconds(3))], passage.Gaps);
        Assert.Equal(4 * Rate, samples.Length);
        Assert.Equal((1000, 0, 0, 2000), (samples[Rate - 1], samples[Rate], samples[3 * Rate - 1], samples[3 * Rate]));
    }

    [Fact]
    public async Task ASmallDriftBetweenFilesIsJoinedWithoutSilence()
    {
        Add(0, 1, 1000);
        Add(1.2, 1, 2000);
        Add(1.9, 1, 3000); // en avance sur la fin du précédent

        var passage = await Open(0, 3);
        var samples = await Export(passage, 0, 3);

        Assert.Empty(passage.Gaps);
        Assert.Equal((1000, 2000, 2000, 3000), (samples[Rate - 1], samples[Rate], samples[2 * Rate - 1], samples[2 * Rate]));
    }

    [Fact]
    public async Task TheSelectionIsCutToTheSample()
    {
        Add(0, 2, 1000);
        Add(2, 2, 2000);

        var samples = await Export(await Open(1, 4), 0.5, 1.5);

        Assert.Equal(Rate, samples.Length);
        Assert.Equal((1000, 2000), (samples[Rate / 2 - 1], samples[Rate / 2]));
    }

    [Fact]
    public async Task ThePeaksFollowTheTimeline()
    {
        Add(2, 1, short.MaxValue);

        var passage = await Open(0, 4);
        var min = new sbyte[4];
        var max = new sbyte[4];
        passage.Peaks!.Columns(TimeSpan.Zero, Seconds(1), min, max);

        Assert.Equal([0, 0, sbyte.MaxValue, 0], max);
        Assert.Equal([new AirGap(TimeSpan.Zero, Seconds(2)), new AirGap(Seconds(3), Seconds(4))], passage.Gaps);
    }

    [Fact]
    public async Task APassageWithoutSoundHasNoWaveform()
    {
        var passage = await Open(0, 4);

        Assert.Null(passage.Peaks);
        Assert.Equal([new AirGap(TimeSpan.Zero, Seconds(4))], passage.Gaps);
    }

    [Fact]
    public async Task TheFileBeingWrittenIsReadWithoutStoppingTheWriter()
    {
        // Mêmes partages que le tampon antenne.
        using var file = new FileStream(PathAt(0), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        using var writer = new WaveFileWriter(file, new WaveFormat(Rate, 16, 1));
        var samples = new short[Rate];
        Array.Fill(samples, (short)1000);
        writer.WriteSamples(samples, 0, samples.Length);
        file.Flush(); // en-tête pas encore à jour

        var passage = await Open(0, 1);
        var read = await Export(passage, 0, 1);

        writer.WriteSamples(samples, 0, samples.Length);
        writer.Flush();
        Assert.Equal(1000, read[Rate - 1]);
        Assert.Empty(passage.Gaps);
        Assert.Equal(Start.AddSeconds(2), (await Source.GetRangeAsync(default))!.NewestUtc);
    }

    [Fact]
    public async Task AFilePurgedAfterOpeningBecomesSilence()
    {
        string old = Add(0, 1, 1000);
        Add(1, 1, 2000);
        var passage = await Open(0, 2);

        File.Delete(old);
        var samples = await Export(passage, 0, 2);

        Assert.Equal((0, 2000), (samples[Rate - 1], samples[Rate]));
        Assert.Equal(2 * Rate, samples.Length);
    }

    [Fact]
    public async Task AChangeOfInputFormatIsConvertedToTheFirstOne()
    {
        Add(0, 1, 1000);
        Add(1, 1, 2000, rate: 2 * Rate, channels: 2);

        var passage = await Open(0, 2);
        var samples = await Export(passage, 0, 2);

        Assert.Equal(2 * Rate, samples.Length);
        Assert.InRange(samples[Rate + Rate / 2], 1900, 2100);
        Assert.Empty(passage.Gaps);
    }
}
