using AntennaLive.Core;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>AUD-18 : choix du point de calage, du tempo de départ et raisons du repli sur le fondu classique.</summary>
public sealed class BeatMixPlanTests
{
    private static readonly BeatMixSettings Settings = BeatMixSettings.Default;

    private static BeatMixTrack Track(double bpm, double anchor, double length, double cueIn = 0, bool reliable = true,
        bool introLoop = false) =>
        new(new BeatGrid(bpm, S(anchor)), reliable, S(cueIn), S(length), introLoop);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static BeatMixPlan Plan(BeatMixTrack a, double position, double classicStart, BeatMixTrack b,
        double crossfade = 3, double speed = 1, BeatMixSettings? settings = null) =>
        BeatMix.Plan(settings ?? Settings, a, S(position), speed, S(classicStart), b, S(crossfade));

    [Fact]
    public void TheFirstDownbeatOfTheNextFallsOnAPhraseOf16Bars()
    {
        // 120 BPM : une mesure = 2 s, une phrase de 16 mesures = 32 s. B a son premier temps de mesure 0,5 s après son cue in.
        var plan = Plan(Track(120, 0, 100), 10, 97, Track(120, 0.5, 60));
        Assert.True(plan.Matched);
        Assert.Equal(BeatMixAlignment.Phrase16, plan.Alignment);
        Assert.Equal(96, plan.Point.TotalSeconds, 6);
        Assert.Equal(95.5, plan.Start.TotalSeconds, 6);
        Assert.Equal(1, plan.Speed, 9);
        Assert.Equal(3, plan.Fade.TotalSeconds, 6);
    }

    [Fact]
    public void WithoutAPhraseOf16BarsInReachAPhraseOf8BarsWins()
    {
        var plan = Plan(Track(120, 0, 90), 10, 87, Track(120, 0.5, 60));
        Assert.Equal(BeatMixAlignment.Phrase8, plan.Alignment);
        Assert.Equal(80, plan.Point.TotalSeconds, 6);
    }

    [Fact]
    public void ThenTheLatestDownbeatThenTheLatestBeat()
    {
        var bar = Plan(Track(120, 0, 92), 85, 89, Track(120, 0.5, 60));
        Assert.Equal(BeatMixAlignment.Bar, bar.Alignment);
        Assert.Equal(88, bar.Point.TotalSeconds, 6);

        var beat = Plan(Track(120, 0, 92), 88.3, 89, Track(120, 0.5, 60));
        Assert.Equal(BeatMixAlignment.Beat, beat.Alignment);
        Assert.Equal(89.5, beat.Point.TotalSeconds, 6); // Départ à 89 s, le point de mix classique.
    }

    [Fact]
    public void TheMixPointMovesAtMost15SecondsEarlierAndNeverLater()
    {
        // La phrase de 16 mesures à 64 s est 33 s avant le point de mix classique : hors de portée.
        var plan = Plan(Track(120, 0, 100), 10, 97, Track(120, 0, 60), crossfade: 3);
        Assert.InRange(plan.Start.TotalSeconds, 97 - 15, 97);
        Assert.Equal(96, plan.Point.TotalSeconds, 6);
        Assert.True(Plan(Track(120, 0.3, 100), 96.9, 97, Track(120, 0, 60)).Outcome is BeatMixOutcome.NoBeat);
    }

    [Fact]
    public void CueInAndPhrasesAreCountedInFileTime()
    {
        // A commence à 1 s du fichier : la phrase à 96 s du fichier tombe à 95 s du titre lu.
        var plan = Plan(Track(120, 0, 99, cueIn: 1), 10, 96, Track(120, 3.25, 60, cueIn: 3));
        Assert.Equal(BeatMixAlignment.Phrase16, plan.Alignment);
        Assert.Equal(95, plan.Point.TotalSeconds, 6);
        Assert.Equal(94.75, plan.Start.TotalSeconds, 6); // Premier temps de mesure de B 0,25 s après son cue in.
    }

    [Theory]
    [InlineData(126, 120, 1, 1.05)]
    [InlineData(174, 87, 1, 1)] // Tempo double.
    [InlineData(87, 176, 1, 0.98863636)] // Tempo moitié.
    [InlineData(120, 120, 1.02, 1.02)] // Le varispeed du lecteur en cours compte.
    public void TheNextStartsAtTheRealTempoOfTheCurrentTrack(double bpmA, double bpmB, double speedA, double expected)
    {
        var plan = Plan(Track(bpmA, 0, 100), 10, 97, Track(bpmB, 0, 60), speed: speedA);
        Assert.True(plan.Matched);
        Assert.Equal(expected, plan.Speed, 6);
    }

    [Fact]
    public void ATempoGapAboveTheToleranceFallsBackToTheClassicFade()
    {
        Assert.Equal(BeatMixOutcome.TempoGap, Plan(Track(128, 0, 100), 10, 97, Track(120, 0, 60)).Outcome);
        var strict = new BeatMixSettings(true, 0.02, 0.005);
        Assert.Equal(BeatMixOutcome.TempoGap, Plan(Track(126, 0, 100), 10, 97, Track(120, 0, 60), settings: strict).Outcome);
        Assert.True(Plan(Track(122, 0, 100), 10, 97, Track(120, 0, 60), settings: strict).Matched);
    }

    [Fact]
    public void EveryMissingConditionNamesItsFallback()
    {
        var a = Track(120, 0, 100);
        var b = Track(120, 0, 60);
        Assert.Equal(BeatMixOutcome.Disabled,
            Plan(a, 10, 97, b, settings: new BeatMixSettings(false, 0.06, 0.005)).Outcome);
        Assert.Equal(BeatMixOutcome.NoGrid, Plan(a, 10, 97, b with { Grid = null }).Outcome);
        Assert.Equal(BeatMixOutcome.NoGrid, Plan(a with { Grid = null }, 10, 97, b).Outcome);
        Assert.Equal(BeatMixOutcome.Unreliable, Plan(a, 10, 97, Track(120, 0, 60, reliable: false)).Outcome);
        Assert.Equal(BeatMixOutcome.IntroLoop, Plan(a, 10, 97, Track(120, 0, 60, introLoop: true)).Outcome);
        Assert.Equal(BeatMixOutcome.TooShort, Plan(a, 10, 97, Track(120, 0, 2), crossfade: 3).Outcome);
    }

    [Fact]
    public void ALongIntroBeforeTheFirstDownbeatLengthensTheFade()
    {
        // Premier temps de mesure 1,9 s après le cue in, fondu demandé 0,5 s : le fondu couvre l'intro et un temps.
        var plan = Plan(Track(120, 0, 100), 10, 99.5, Track(120, 1.9, 60), crossfade: 0.5);
        Assert.True(plan.Matched);
        Assert.Equal(2.4, plan.Fade.TotalSeconds, 6);
        Assert.True(plan.Start + plan.Fade <= S(100));
    }

    [Fact]
    public void TheChoiceStaysTheSameUntilTheStart()
    {
        var a = Track(120, 0, 100);
        var b = Track(120, 0.5, 60);
        var early = Plan(a, 10, 97, b);
        var atStart = Plan(a, early.Start.TotalSeconds, 97, b);
        Assert.Equal(early, atStart);
    }

    [Fact]
    public void ADefaultPlanIsNeverAMatch() => Assert.False(default(BeatMixPlan).Matched);

    [Fact]
    public void SettingsRefuseValuesOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatMixSettings(true, 0.09, 0.005));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatMixSettings(true, 0.06, 0.0005));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BeatMixSettings(true, 0.06, 0.03));
    }
}
