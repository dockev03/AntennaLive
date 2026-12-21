using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class SequenceTimingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 11, 0, 0, TimeSpan.Zero);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void SequenceCountsDownFromPlannedDuration()
    {
        var state = SequenceTiming.Sequence(S(200), S(50));
        Assert.Equal(S(150), state.Remaining);
        Assert.Equal(S(50), state.Elapsed);
        Assert.Equal(TimingLevel.None, state.Level);
    }

    [Fact]
    public void SequenceCountsInRealTimeAtTheDeckSpeed()
    {
        // 216 s prévues jouées à +8 % durent 200 s ; à 54 s du titre, 50 s réelles sont passées et il en reste 150.
        var state = SequenceTiming.Sequence(S(216), S(54), 1.08);
        Assert.Equal(150, state.Remaining!.Value.TotalSeconds, 6);
        Assert.Equal(50, state.Elapsed.TotalSeconds, 6);
    }

    [Theory]
    [InlineData(16, TimingLevel.None)]
    [InlineData(15, TimingLevel.Soon)]
    [InlineData(1, TimingLevel.Soon)]
    [InlineData(0, TimingLevel.Soon)]
    [InlineData(-1, TimingLevel.Now)]
    public void SequenceTurnsOrangeAtFifteenSecondsAndRedOnOverrun(double remaining, TimingLevel expected) =>
        Assert.Equal(expected, SequenceTiming.Sequence(S(100), S(100 - remaining)).Level);

    [Fact]
    public void SequenceWithoutPlannedDurationOnlyKeepsElapsedTime()
    {
        var state = SequenceTiming.Sequence(TimeSpan.Zero, S(42));
        Assert.Null(state.Remaining);
        Assert.Equal(S(42), state.Elapsed);
        Assert.Equal(TimingLevel.None, state.Level);
    }

    [Fact]
    public void SequenceIgnoresNegativePosition() =>
        Assert.Equal(S(100), SequenceTiming.Sequence(S(100), S(-3)).Remaining);

    [Fact]
    public void BacktimeSplitsTimeToFillFromTimeToCut()
    {
        var fill = SequenceTiming.Backtime(Now.AddMinutes(30), Now, Now.AddMinutes(25), S(120));
        Assert.Equal(TimeSpan.FromMinutes(5), fill.Balance);
        Assert.Equal(TimingLevel.None, fill.BalanceLevel);
        Assert.False(fill.CutSuffices);

        var cut = SequenceTiming.Backtime(Now.AddMinutes(30), Now, Now.AddMinutes(33), S(240));
        Assert.Equal(TimeSpan.FromMinutes(-3), cut.Balance);
        Assert.Equal(TimingLevel.Soon, cut.BalanceLevel);
        Assert.True(cut.CutSuffices);
    }

    [Fact]
    public void CuttingDoesNotSufficeWhenMarkedLinesAreTooShort()
    {
        Assert.False(SequenceTiming.Backtime(Now.AddMinutes(30), Now, Now.AddMinutes(33), S(120)).CutSuffices);
        Assert.False(SequenceTiming.Backtime(Now.AddMinutes(30), Now, Now.AddMinutes(33), TimeSpan.Zero).CutSuffices);
    }

    [Theory]
    [InlineData(6, TimingLevel.None)]
    [InlineData(5, TimingLevel.Soon)]
    [InlineData(1.01, TimingLevel.Soon)]
    [InlineData(1, TimingLevel.Now)]
    [InlineData(-2, TimingLevel.Now)]
    public void EndTurnsOrangeAtFiveMinutesAndRedAtOne(double minutesLeft, TimingLevel expected) =>
        Assert.Equal(expected, SequenceTiming.Backtime(Now.AddMinutes(minutesLeft), Now, Now, TimeSpan.Zero).EndLevel);

    [Fact]
    public void ExcessBecomesRedNearTheEnd()
    {
        Assert.Equal(TimingLevel.Soon, SequenceTiming.Backtime(Now.AddMinutes(20), Now, Now.AddMinutes(22), TimeSpan.Zero).BalanceLevel);
        Assert.Equal(TimingLevel.Now, SequenceTiming.Backtime(Now.AddMinutes(4), Now, Now.AddMinutes(6), TimeSpan.Zero).BalanceLevel);
    }

    [Fact]
    public void PassedEndKeepsNegativeRemaining() =>
        Assert.Equal(TimeSpan.FromMinutes(-2), SequenceTiming.Backtime(Now.AddMinutes(-2), Now, Now, TimeSpan.Zero).Remaining);
}
