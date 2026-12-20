using AntennaLive.Core;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class TempoTests
{
    private static int? Detect(double bpm, double seconds, double swing = 0, int seed = 1)
    {
        var detector = new BpmDetector();
        var random = new Random(seed);
        double beat = 60 / bpm;
        int total = (int)(seconds * BpmDetector.SampleRate);
        var samples = new float[total];
        for (double t = 0; t < seconds; t += beat)
        {
            int start = (int)((t + (swing == 0 ? 0 : (random.NextDouble() - 0.5) * swing)) * BpmDetector.SampleRate);
            for (int i = 0; i < 480 && start + i < total && start + i >= 0; i++)
                samples[start + i] = (float)((random.NextDouble() * 2 - 1) * 0.8 * (1 - i / 480.0));
        }
        foreach (float sample in samples)
            detector.Add(sample);
        return detector.Estimate();
    }

    [Theory]
    [InlineData(90)]
    [InlineData(100)]
    [InlineData(120)]
    [InlineData(128)]
    [InlineData(140)]
    [InlineData(160)]
    public void ARegularPulseGivesItsTempo(int bpm)
    {
        int? found = Detect(bpm, 40);
        Assert.NotNull(found);
        Assert.InRange(found.Value, bpm - 1, bpm + 1);
    }

    [Fact]
    public void ASlightlyIrregularPulseStaysWithinTwoBpm()
    {
        int? found = Detect(110, 60, swing: 0.012);
        Assert.NotNull(found);
        Assert.InRange(found.Value, 108, 112);
    }

    [Fact]
    public void ATooShortOrSilentTrackHasNoTempo()
    {
        Assert.Null(Detect(120, 4));
        var detector = new BpmDetector();
        for (int i = 0; i < BpmDetector.SampleRate * 20; i++)
            detector.Add(0);
        Assert.Null(detector.Estimate());
    }

    [Fact]
    public void ANoiseWithoutPulseHasNoTempo()
    {
        var detector = new BpmDetector();
        var random = new Random(3);
        for (int i = 0; i < BpmDetector.SampleRate * 20; i++)
            detector.Add((float)(random.NextDouble() * 0.2 - 0.1));
        Assert.Null(detector.Estimate());
    }

    [Theory]
    [InlineData(null, null, null, BpmSource.None, null)]
    [InlineData(null, null, 118L, BpmSource.Detected, 118L)]
    [InlineData(null, 124L, 118L, BpmSource.Tag, 124L)]
    [InlineData(130L, 124L, 118L, BpmSource.Manual, 130L)]
    [InlineData(0L, 0L, 90L, BpmSource.Detected, 90L)]
    public void TheTagComesBeforeTheDetection(long? manual, long? tag, long? detected, BpmSource source, long? value)
    {
        var choice = BpmChoice.Resolve(manual, tag, detected);
        Assert.Equal(source, choice.Source);
        Assert.Equal(value, choice.Value);
    }

    [Theory]
    [InlineData("FR-Z03-14-00012", "FRZ031400012")]
    [InlineData("frz031400012", "FRZ031400012")]
    [InlineData("ISRC FR-Z03-14-00012", "FRZ031400012")]
    [InlineData("GBAYE0601498", "GBAYE0601498")]
    [InlineData("FRZ03140001", null)]
    [InlineData("1RZ031400012", null)]
    [InlineData("FRZ03140001A", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AnIsrcIsNormalizedOrRefused(string? text, string? expected)
    {
        Assert.Equal(expected, Isrc.Normalize(text));
        if (expected is not null)
            Assert.Equal(expected, Isrc.Normalize(Isrc.Format(expected)));
    }
}
