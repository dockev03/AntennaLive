using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class StudioChronoTests
{
    [Fact]
    public void StopwatchCountsOnlyWhileRunning()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);

        time.Advance(5);
        Assert.Equal(TimeSpan.Zero, chrono.Elapsed);

        chrono.Start();
        time.Advance(3);
        chrono.Pause();
        time.Advance(10);
        Assert.Equal(TimeSpan.FromSeconds(3), chrono.Elapsed);

        chrono.Start();
        time.Advance(2);
        Assert.Equal(TimeSpan.FromSeconds(5), chrono.Elapsed);
    }

    [Fact]
    public void ResetStopsAndZeroes()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);
        chrono.Start();
        time.Advance(4);

        chrono.Reset();

        Assert.False(chrono.IsRunning);
        Assert.Equal(TimeSpan.Zero, chrono.Elapsed);
    }

    [Fact]
    public void StartingTwiceDoesNotRestartTheCount()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);
        chrono.Start();
        time.Advance(2);
        chrono.Start();
        time.Advance(2);
        Assert.Equal(TimeSpan.FromSeconds(4), chrono.Elapsed);
    }

    [Fact]
    public void TimerCountsDownThenOverruns()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);
        chrono.UseTimer(TimeSpan.FromMinutes(1));
        chrono.Start();

        time.Advance(49);
        Assert.Equal(ChronoPhase.Normal, chrono.Phase);
        time.Advance(1);
        Assert.Equal(TimeSpan.FromSeconds(10), chrono.Remaining);
        Assert.Equal(ChronoPhase.Warning, chrono.Phase);
        time.Advance(10);
        Assert.Equal(ChronoPhase.Overrun, chrono.Phase);
        time.Advance(5);
        Assert.Equal(TimeSpan.FromSeconds(-5), chrono.Remaining);
        Assert.Equal(ChronoPhase.Overrun, chrono.Phase);
    }

    [Fact]
    public void StopwatchHasNoAlertPhase()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);
        chrono.Start();
        time.Advance(7200);
        Assert.Equal(ChronoPhase.Normal, chrono.Phase);
        Assert.Equal(TimeSpan.Zero, chrono.Remaining);
    }

    [Fact]
    public void SwitchingModeResetsTheCount()
    {
        var time = new ManualTime();
        var chrono = new StudioChrono(time);
        chrono.Start();
        time.Advance(30);

        chrono.UseTimer(TimeSpan.FromMinutes(5));
        Assert.False(chrono.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(5), chrono.Remaining);

        chrono.UseStopwatch();
        Assert.Equal(ChronoMode.Stopwatch, chrono.Mode);
        Assert.Equal(TimeSpan.Zero, chrono.Elapsed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(3 * 3600 + 1)]
    public void TimerRefusesAnOutOfRangeDuration(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new StudioChrono(new ManualTime()).UseTimer(TimeSpan.FromSeconds(seconds)));
}
