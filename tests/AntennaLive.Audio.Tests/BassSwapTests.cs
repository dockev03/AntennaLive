using System.Text.Json;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Échange des basses d'un enchaînement calé (AUD-18, livré en 23h) : filtre, bascule et réglage.</summary>
public sealed class BassSwapTests
{
    private const int Rate = Player.SampleRate;

    [Theory]
    [InlineData(40)]
    [InlineData(150)]
    [InlineData(200)]
    [InlineData(300)]
    [InlineData(1000)]
    [InlineData(8000)]
    public void GravesAndHighsTogetherKeepAFlatLevel(double frequency)
    {
        var swap = new BassSwap();
        swap.Configure(incoming: true, 200, 0, 0, long.MaxValue / 2); // Basses rendues dès le début, filtre gardé.
        Assert.InRange(LevelDb(swap, frequency), -0.1, 0.1);
    }

    [Fact]
    public void TheIncomingTrackHasNoBassBeforeTheSwapThenGetsItBack()
    {
        var swap = new BassSwap();
        swap.Configure(incoming: true, 200, Rate, Rate / 10, 4 * Rate);
        var bass = Tone(50, 2 * Rate);
        swap.Process(bass);
        Assert.InRange(Db(bass, Rate / 2, Rate), double.NegativeInfinity, -24);
        Assert.InRange(Db(bass, Rate + Rate / 2, 2 * Rate), -0.5, 0.5);

        var treble = Tone(2000, Rate);
        var other = new BassSwap();
        other.Configure(incoming: true, 200, Rate, 0, 4 * Rate);
        other.Process(treble);
        Assert.InRange(Db(treble, Rate / 2, Rate), -0.5, 0.5);
    }

    [Fact]
    public void TheOutgoingTrackLosesItsBassAtTheSwap()
    {
        var swap = new BassSwap();
        swap.Configure(incoming: false, 200, Rate, 0, 4 * Rate);
        var bass = Tone(50, 2 * Rate);
        swap.Process(bass);
        Assert.InRange(Db(bass, Rate / 2, Rate), -0.5, 0.5);
        Assert.InRange(Db(bass, Rate + Rate / 2, 2 * Rate), double.NegativeInfinity, -24);
        Assert.True(swap.Active);
    }

    [Fact]
    public void AfterTheFadeTheIncomingTrackIsTheExactFileAgain()
    {
        var swap = new BassSwap();
        swap.Configure(incoming: true, 200, 0, 0, Rate / 2);
        swap.Process(Tone(50, Rate / 2 + BassSwap.Blend));
        Assert.False(swap.Active);
    }

    [Fact]
    public void TheSwapStartsOnTheDownbeatClosestToTheMiddleOfTheFade()
    {
        // Mesure de 2 s, premier temps de mesure à 0,5 s, fondu de 8 s : milieu à 4 s, mesures à 0,5 / 2,5 / 4,5 / 6,5 s.
        var plan = new BeatMixPlan(BeatMixOutcome.Matched, Fade: TimeSpan.FromSeconds(8),
            Preroll: TimeSpan.FromSeconds(0.5), Bar: TimeSpan.FromSeconds(2));
        var swap = BeatMix.BassSwap(BeatMixSettings.Default, plan);
        Assert.NotNull(swap);
        Assert.Equal(4.5, swap.Value.Start.TotalSeconds, 6);
        Assert.Equal(0.5, swap.Value.Length.TotalSeconds, 6); // Un temps.
    }

    [Fact]
    public void AShortFadeSwapsOnTheFirstDownbeatAndShortensTheSwap()
    {
        var plan = new BeatMixPlan(BeatMixOutcome.Matched, Fade: TimeSpan.FromSeconds(1.2),
            Preroll: TimeSpan.FromSeconds(0.5), Bar: TimeSpan.FromSeconds(2));
        var settings = new BeatMixSettings(true, 0.06, 0.005, bassSwapBeats: 4);
        var swap = BeatMix.BassSwap(settings, plan);
        Assert.NotNull(swap);
        Assert.Equal(0.5, swap.Value.Start.TotalSeconds, 6);
        Assert.Equal(0.7, swap.Value.Length.TotalSeconds, 6);
    }

    [Fact]
    public void NoSwapWithoutAMatchedStartOrWhenItIsOff()
    {
        var plan = new BeatMixPlan(BeatMixOutcome.Matched, Fade: TimeSpan.FromSeconds(8),
            Preroll: TimeSpan.FromSeconds(0.5), Bar: TimeSpan.FromSeconds(2));
        Assert.Null(BeatMix.BassSwap(new BeatMixSettings(true, 0.06, 0.005, bassSwap: false), plan));
        Assert.Null(BeatMix.BassSwap(BeatMixSettings.Default, plan with { Outcome = BeatMixOutcome.TempoGap }));
    }

    [Theory]
    [InlineData(79, 1)]
    [InlineData(301, 1)]
    [InlineData(200, -1)]
    [InlineData(200, 5)]
    public void OutOfRangeSwapSettingsAreRefused(double cutoff, int beats) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatMixSettings(true, 0.06, 0.005, true, cutoff, beats));

    [Fact]
    public void ASettingSavedBefore23hReadsWithTheDefaultSwap()
    {
        var read = JsonSerializer.Deserialize<BeatMixSettings>("""{"Enabled":true,"Tolerance":0.04,"ReturnRate":0.01}""");
        Assert.NotNull(read);
        Assert.True(read.BassSwap);
        Assert.Equal(200, read.BassCutoff);
        Assert.Equal(1, read.BassSwapBeats);
        var saved = new BeatMixSettings(true, 0.04, 0.01, false, 120, 0);
        Assert.Equal(saved, JsonSerializer.Deserialize<BeatMixSettings>(JsonSerializer.Serialize(saved)));
    }

    // Niveau de sortie d'un sinus après une seconde d'établissement, en dB par rapport à l'entrée.
    private static double LevelDb(BassSwap swap, double frequency)
    {
        var samples = Tone(frequency, 2 * Rate);
        swap.Process(samples);
        return Db(samples, Rate, 2 * Rate);
    }

    private static float[] Tone(double frequency, int frames)
    {
        var samples = new float[2 * frames];
        for (int i = 0; i < frames; i++)
            samples[2 * i] = samples[2 * i + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / Rate));
        return samples;
    }

    // Valeur efficace de la voie gauche entre deux trames, rapportée à celle d'un sinus d'amplitude 0,5.
    private static double Db(float[] stereo, int from, int to)
    {
        double sum = 0;
        for (int i = from; i < to; i++)
            sum += stereo[2 * i] * stereo[2 * i];
        double rms = Math.Sqrt(sum / (to - from));
        return 20 * Math.Log10(rms / (0.5 / Math.Sqrt(2)));
    }
}
