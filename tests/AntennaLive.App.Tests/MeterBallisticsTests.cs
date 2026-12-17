using AntennaLive.Audio;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Balistique des vumètres (AUD-08), avec une horloge avancée à la main.</summary>
public sealed class MeterBallisticsTests
{
    private readonly ManualTime time = new();
    private readonly LevelMeter meter = new();
    private readonly MeterBallistics ballistics;

    public MeterBallisticsTests()
    {
        ballistics = new(meter, time);
        ballistics.Update();
    }

    [Fact]
    public void RisesAtOnceThenFallsTwentyDecibelsPerSecond()
    {
        meter.Add([1, .5f]);
        var top = ballistics.Update();
        Assert.Equal(1, top.Left, 6);
        Assert.Equal(MeterBallistics.Scale(20 * Math.Log10(.5)), top.Right, 6);

        time.Advance(.5);
        Assert.Equal(MeterBallistics.Scale(-10), ballistics.Update().Left, 6);
        time.Advance(10);
        Assert.Equal(0, ballistics.Update().Left);
    }

    [Fact]
    public void TheFallDoesNotDependOnTheRefreshRate()
    {
        meter.Add([1, 1]);
        ballistics.Update();
        for (int i = 0; i < 10; i++)
        {
            time.Advance(.1);
            ballistics.Update();
        }
        Assert.Equal(MeterBallistics.Scale(-20), ballistics.Update().Left, 6);
    }

    [Fact]
    public void SaturationStaysLitLongEnoughToBeSeen()
    {
        meter.Add([1, 1]);
        Assert.False(ballistics.Update().Clipped); // Pleine échelle exacte : pas de dépassement.
        meter.Add([.2f, 1.01f]);
        var reading = ballistics.Update();
        Assert.True(reading.Clipped);
        Assert.Equal(1, reading.Right);
        time.Advance(1.4);
        Assert.True(ballistics.Update().Clipped);
        time.Advance(.1);
        Assert.False(ballistics.Update().Clipped);
    }

    [Fact]
    public void ThePeakHeldWhileTheViewWasClosedIsDropped()
    {
        var held = new LevelMeter();
        held.Add([1.5f, 1.5f]);
        var opened = new MeterBallistics(held, time);
        Assert.Equal(default, opened.Update());
        Assert.Equal(default, opened.Update());
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-24, .5)]
    [InlineData(-48, 0)]
    [InlineData(-90, 0)]
    public void ScaleIsLinearInDecibels(double decibels, double expected) =>
        Assert.Equal(expected, MeterBallistics.Scale(decibels), 6);
}
