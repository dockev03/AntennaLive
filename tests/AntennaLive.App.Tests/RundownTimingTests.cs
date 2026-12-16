using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RundownTimingTests
{
    [Theory]
    [InlineData(12.1, true, (int)RundownAlertLevel.None)]
    [InlineData(12, true, (int)RundownAlertLevel.Orange)]
    [InlineData(4.1, true, (int)RundownAlertLevel.Orange)]
    [InlineData(4, true, (int)RundownAlertLevel.Red)]
    [InlineData(1, false, (int)RundownAlertLevel.None)]
    public void CountdownUsesConfiguredThresholdsWhilePlaying(double seconds, bool playing, int expected) =>
        Assert.Equal((RundownAlertLevel)expected, new RundownAlertThresholds(12, 4).Level(TimeSpan.FromSeconds(seconds), playing));

    [Theory]
    [InlineData(10, 3, true)]
    [InlineData(3, 10, false)]
    [InlineData(3, 3, false)]
    [InlineData(10, 0, false)]
    public void CountdownRequiresPositiveOrderedThresholds(int orange, int red, bool valid) =>
        Assert.Equal(valid, new RundownAlertThresholds(orange, red).IsValid);

    [Theory]
    [InlineData(RundownMode.Manual, RundownTransition.Auto, false)]
    [InlineData(RundownMode.Manual, RundownTransition.Fade, false)]
    [InlineData(RundownMode.Manual, RundownTransition.Cut, false)]
    [InlineData(RundownMode.Manual, RundownTransition.Stop, false)]
    [InlineData(RundownMode.Assisted, RundownTransition.Auto, true)]
    [InlineData(RundownMode.Assisted, RundownTransition.Fade, true)]
    [InlineData(RundownMode.Assisted, RundownTransition.Cut, true)]
    [InlineData(RundownMode.Assisted, RundownTransition.Stop, false)]
    [InlineData(RundownMode.Auto, RundownTransition.Stop, true)]
    public void AutomaticContinuationFollowsModeAndRow(RundownMode mode, RundownTransition transition, bool expected) =>
        Assert.Equal(expected, RundownTiming.CanAdvance(mode, transition));

    [Theory]
    [InlineData(RundownMode.Manual, false)]
    [InlineData(RundownMode.Assisted, false)]
    [InlineData(RundownMode.Auto, true)]
    public void OnlyAutoStartsAnIdleRundown(RundownMode mode, bool expected) =>
        Assert.Equal(expected, RundownTiming.CanStartFromIdle(mode));

    [Theory]
    [InlineData(RundownTransition.Auto, 6, 6)]
    [InlineData(RundownTransition.Auto, null, 10)]
    [InlineData(RundownTransition.Auto, 10, 10)]
    [InlineData(RundownTransition.Cut, 6, 6)]
    [InlineData(RundownTransition.Cut, null, 10)]
    [InlineData(RundownTransition.Stop, 6, 10)]
    [InlineData(RundownTransition.Fade, 6, 8)]
    public void EstimationSharesTheTransitionOffset(RundownTransition transition, int? segue, int expected)
    {
        var offset = RundownTiming.NextOffset(transition, Seconds(10), segue is int value ? Seconds(value) : null,
            Seconds(3), Seconds(2));
        Assert.Equal(Seconds(expected), offset);
    }

    [Fact]
    public void EstimateUsesRenderedPositionAndSlidesWhilePaused()
    {
        var now = new DateTimeOffset(2026, 12, 16, 11, 0, 0, TimeSpan.FromHours(1));
        Assert.Equal(now.AddSeconds(4), RundownTiming.EstimateNext(now, Seconds(10), Seconds(6)));
        Assert.Equal(now.AddSeconds(4), RundownTiming.EstimateNext(now.AddSeconds(2), Seconds(10), Seconds(8)));
        Assert.Equal(now.AddSeconds(6), RundownTiming.EstimateNext(now.AddSeconds(2), Seconds(10), Seconds(6)));
    }

    [Fact]
    public void EstimateNeverMovesIntoThePastWhenTheSegueHasPassed()
    {
        var now = new DateTimeOffset(2026, 12, 16, 23, 59, 59, TimeSpan.FromHours(1));
        Assert.Equal(now, RundownTiming.EstimateNext(now, Seconds(8), Seconds(9)));
        Assert.Equal(17, RundownTiming.EstimateNext(now, Seconds(10), Seconds(8)).Day);
    }

    private static TimeSpan Seconds(int seconds) => TimeSpan.FromSeconds(seconds);
}
