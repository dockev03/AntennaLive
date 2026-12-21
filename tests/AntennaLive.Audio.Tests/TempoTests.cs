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

    /// <summary>
    /// Pulsation de synthèse (AUD-17) : un claquement de bruit par temps, des contretemps plus faibles, une note grave
    /// sur le premier temps de chaque mesure, un tempo qui peut glisser de <paramref name="bpm"/> à
    /// <paramref name="endBpm"/>. Rend aussi la position exacte des temps.
    /// </summary>
    private static (BpmDetector Detector, List<double> Beats) Pulse(double bpm, double seconds, double first = 0.3,
        double offbeat = 0, bool bassOnDownbeat = false, double? endBpm = null, double swing = 0, int seed = 5)
    {
        var random = new Random(seed);
        int total = (int)(seconds * BpmDetector.SampleRate);
        var samples = new float[total];
        var beats = new List<double>();
        double end = endBpm ?? bpm;
        int index = 0;
        for (double t = first; t < seconds; index++)
        {
            beats.Add(t);
            double beat = 60 / (bpm + (end - bpm) * t / seconds);
            double jitter = swing == 0 ? 0 : (random.NextDouble() - 0.5) * swing;
            Burst(samples, t + jitter, 0.8, random);
            if (offbeat > 0)
                Burst(samples, t + beat / 2, 0.8 * offbeat, random);
            if (bassOnDownbeat && index % 4 == 0)
            {
                int start = (int)(t * BpmDetector.SampleRate);
                for (int i = 0; i < 4800 && start + i < total; i++)
                    samples[start + i] += (float)(0.9 * Math.Sin(2 * Math.PI * 55 * i / BpmDetector.SampleRate) * (1 - i / 4800.0));
            }
            t += beat;
        }

        var detector = new BpmDetector();
        foreach (float sample in samples)
            detector.Add(sample);
        return (detector, beats);
    }

    private static void Burst(float[] samples, double at, double amplitude, Random random)
    {
        int start = (int)(at * BpmDetector.SampleRate);
        for (int i = 0; i < 480 && start + i < samples.Length; i++)
            if (start + i >= 0)
                samples[start + i] += (float)((random.NextDouble() * 2 - 1) * amplitude * (1 - i / 480.0));
    }

    /// <summary>Écart maximal, en secondes, entre la grille et les vrais temps.</summary>
    private static double GridError(BeatGrid grid, List<double> beats) =>
        beats.Max(beat => Math.Abs((grid.Nearest(TimeSpan.FromSeconds(beat)) - TimeSpan.FromSeconds(beat)).TotalSeconds));

    [Theory]
    [InlineData(174)]
    [InlineData(170)]
    [InlineData(180)]
    public void APureFastPulseIsNoLongerReadAtHalfTempo(int bpm)
    {
        var (detector, _) = Pulse(bpm, 40);
        var found = detector.Analyze();
        Assert.NotNull(found);
        Assert.InRange(found.Grid.Bpm, bpm - 0.5, bpm + 0.5);
    }

    [Fact]
    public void WeakerOffbeatsKeepTheSlowTempo()
    {
        var (detector, _) = Pulse(87, 40, offbeat: 0.45);
        Assert.InRange(detector.Analyze()!.Grid.Bpm, 86.5, 87.5);
    }

    [Fact]
    public void AKnownTempoSettlesTheOctave()
    {
        var (detector, _) = Pulse(87, 40, offbeat: 0.45);
        Assert.InRange(detector.Analyze(hint: 174)!.Grid.Bpm, 173.5, 174.5);
        var (fast, _) = Pulse(174, 40);
        Assert.InRange(fast.Analyze(hint: 87)!.Grid.Bpm, 86.5, 87.5);
        Assert.InRange(fast.Analyze(hint: 120)!.Grid.Bpm, 173.5, 174.5);
    }

    [Theory]
    [InlineData(123.45, 0.3)]
    [InlineData(97.3, 0.71)]
    [InlineData(140, 1.234)]
    public void TheGridFindsADecimalTempoAndItsPhase(double bpm, double first)
    {
        var (detector, beats) = Pulse(bpm, 90, first);
        var found = detector.Analyze();
        Assert.NotNull(found);
        Assert.InRange(found.Grid.Bpm, bpm - 0.05, bpm + 0.05);
        Assert.True(GridError(found.Grid, beats) < 0.010, $"{GridError(found.Grid, beats) * 1000:0.0} ms");
        Assert.True(found.IsReliable, $"{found.Confidence}");
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(0.9)]
    [InlineData(1.6)]
    public void TheFirstBeatOfTheBarCarriesTheBass(double first)
    {
        var (detector, beats) = Pulse(120, 40, first, bassOnDownbeat: true);
        var grid = detector.Analyze()!.Grid;
        var downbeat = TimeSpan.FromSeconds(beats[0]);
        long index = (long)Math.Round((downbeat - grid.Anchor).TotalSeconds / grid.BeatSeconds);
        Assert.True(BeatGrid.IsDownbeat(index), $"anchor {grid.Anchor.TotalSeconds:0.000}");
        Assert.True(grid.Anchor < TimeSpan.FromSeconds(2.0));
    }

    [Fact]
    public void ASlightlyIrregularPulseStaysReliable()
    {
        var (detector, beats) = Pulse(110, 60, swing: 0.012);
        var found = detector.Analyze()!;
        Assert.True(found.IsReliable, $"{found.Confidence}");
        Assert.True(GridError(found.Grid, beats) < 0.020);
    }

    [Theory]
    [InlineData(120, 124)]
    [InlineData(100, 97)]
    public void ADriftingTempoMakesTheGridUnreliable(double from, double to)
    {
        var (detector, _) = Pulse(from, 90, endBpm: to);
        var found = detector.Analyze();
        Assert.NotNull(found);
        Assert.False(found.IsReliable, $"{found.Confidence}");
    }

    [Fact]
    public void TheGridComputesBeatsAndBars()
    {
        var grid = new BeatGrid(120, TimeSpan.FromSeconds(4.25));
        Assert.Equal(TimeSpan.FromSeconds(0.25), grid.Anchor);
        Assert.Equal(TimeSpan.FromSeconds(0.75), grid.BeatTime(1));
        Assert.Equal(TimeSpan.FromSeconds(-0.25), grid.BeatTime(-1));
        Assert.Equal(1, grid.IndexAt(TimeSpan.FromSeconds(0.9)));
        Assert.Equal(-1, grid.IndexAt(TimeSpan.FromSeconds(0.1)));
        Assert.True(BeatGrid.IsDownbeat(4) && BeatGrid.IsDownbeat(-4) && !BeatGrid.IsDownbeat(-1));
        Assert.Equal(1, BeatGrid.BarNumber(3));
        Assert.Equal(2, BeatGrid.BarNumber(4));
        Assert.Equal(0, BeatGrid.BarNumber(-1));
        Assert.Equal(TimeSpan.FromSeconds(1.25), grid.Nearest(TimeSpan.FromSeconds(1.4)));
    }

    [Fact]
    public void AdjustingTheGridKeepsItsFirstBeat()
    {
        var grid = new BeatGrid(87, TimeSpan.FromSeconds(0.5));
        var doubled = grid.Doubled();
        Assert.Equal(174, doubled.Bpm);
        Assert.Equal(grid.Anchor, doubled.Anchor);
        Assert.Equal(87, doubled.Halved().Bpm);
        Assert.Equal(TimeSpan.FromSeconds(0.51), grid.Shift(TimeSpan.FromMilliseconds(10)).Anchor);
        var moved = grid.WithDownbeatAt(TimeSpan.FromSeconds(30));
        Assert.InRange((moved.Nearest(TimeSpan.FromSeconds(30)) - TimeSpan.FromSeconds(30)).Duration(), TimeSpan.Zero,
            TimeSpan.FromMilliseconds(1));
        Assert.True(BeatGrid.IsDownbeat(moved.IndexAt(TimeSpan.FromSeconds(30.001))));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatGrid(0, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatGrid(double.NaN, TimeSpan.Zero));
        Assert.False(BeatGrid.IsReliable(null));
        Assert.True(BeatGrid.IsReliable(BeatGrid.ReliableConfidence));
    }

    [Fact]
    public void ChangingTheGridTempoImposesTheDisplayedBpm()
    {
        var detected = new BeatGrid(87, TimeSpan.Zero);
        Assert.Equal(174, BeatGrid.ImposedBpm(detected, detected.Doubled()));
        Assert.Null(BeatGrid.ImposedBpm(detected, detected.Shift(TimeSpan.FromMilliseconds(10))));
        Assert.Null(BeatGrid.ImposedBpm(detected, detected.WithBpm(87.3)));
        Assert.Null(BeatGrid.ImposedBpm(detected, null));
        Assert.Equal(120, BeatGrid.ImposedBpm(null, new BeatGrid(120.2, TimeSpan.Zero)));
    }

    [Fact]
    public void AStoredGridIsReadOnlyWhenComplete()
    {
        Assert.Equal(new BeatGrid(128, TimeSpan.FromSeconds(0.2)), BeatGrid.FromStored(128, TimeSpan.FromSeconds(0.2).Ticks));
        Assert.Null(BeatGrid.FromStored(null, 0));
        Assert.Null(BeatGrid.FromStored(128, null));
        Assert.Null(BeatGrid.FromStored(5, 0));
        Assert.Null(BeatGrid.FromStored(double.NaN, 0));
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
