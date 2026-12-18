using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RundownReferenceTests
{
    private sealed class Clock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
    }

    [Theory]
    [InlineData(-120, RundownAlertLevel.Red)]
    [InlineData(-119, RundownAlertLevel.Orange)]
    [InlineData(-30, RundownAlertLevel.Orange)]
    [InlineData(-29, RundownAlertLevel.None)]
    [InlineData(0, RundownAlertLevel.None)]
    [InlineData(29, RundownAlertLevel.None)]
    [InlineData(30, RundownAlertLevel.Orange)]
    [InlineData(119, RundownAlertLevel.Orange)]
    [InlineData(120, RundownAlertLevel.Red)]
    public void DriftUsesTheFrozenPlanAndSignedThresholds(int seconds, RundownAlertLevel level)
    {
        var clock = new Clock();
        var rows = new[] { Track(180), Track(60) };
        var plan = RundownSequence.Schedule(rows, 0, null, clock.Now, RundownMode.Assisted, true, TimeSpan.Zero);
        var reference = new RundownReference(rows, 0, plan);

        clock.Now += TimeSpan.FromSeconds(180 + seconds);
        var forecast = RundownSequence.Schedule(rows, 1, null, clock.Now, RundownMode.Assisted, false, TimeSpan.Zero);
        var drift = reference.Compare(rows, 1, forecast);
        Assert.Equal(TimeSpan.FromSeconds(seconds), drift);
        Assert.Equal(level, FixedTimeView.DriftAlert(drift));
    }

    [Fact]
    public void AnInsertedTrackDelaysTheNextOriginalTrackAndACutAdvancesIt()
    {
        var clock = new Clock();
        var first = Track(60);
        var second = Track(30);
        var last = Track(15);
        RundownRow[] rows = [first, second, last];
        var plan = RundownSequence.Schedule(rows, 0, null, clock.Now, RundownMode.Assisted, true, TimeSpan.Zero);
        var reference = new RundownReference(rows, 0, plan);

        RundownRow[] inserted = [first, Track(45), second, last];
        var later = RundownSequence.Schedule(inserted, 1, new(first, TimeSpan.Zero, true),
            clock.Now, RundownMode.Assisted, true, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(45), reference.Compare(inserted, 1, later));

        RundownRow[] shortened = [first, last];
        var earlier = RundownSequence.Schedule(shortened, 1, new(first, TimeSpan.Zero, true),
            clock.Now, RundownMode.Assisted, true, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(-30), reference.Compare(shortened, 1, earlier));
    }

    [Theory]
    [InlineData(RundownMode.Assisted, 80)]
    [InlineData(RundownMode.Auto, 60)]
    public void PlannedMicroTimeDependsOnTheMode(RundownMode mode, int delay)
    {
        var clock = new Clock();
        var first = Track(60);
        var mic = RundownRow.Special(RundownItemKind.Microphone, "Micro", TimeSpan.FromSeconds(20));
        RundownRow[] rows = [first, mic, Track(30)];
        var plan = RundownSequence.Schedule(rows, 1, new(first, TimeSpan.Zero, true),
            clock.Now, mode, true, TimeSpan.Zero);
        var reference = new RundownReference(rows, 1, plan);

        clock.Now += TimeSpan.FromSeconds(delay);
        var forecast = RundownSequence.Schedule(rows, 2, null, clock.Now, mode, true, TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, reference.Compare(rows, 2, forecast));
    }

    private static RundownRow Track(int seconds) => RundownRow.Restore(
        new(Guid.NewGuid(), RundownItemKind.Track, null, "Titre", null, TimeSpan.FromSeconds(seconds),
            RundownTransition.Auto, null), null);
}
