using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Règles des heures fixes (CON-14) et de l'écart prévu (CON-15).</summary>
public sealed class RundownFixedTimeTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = Local(2026, 12, 17, 17, 50, 0);
    private static readonly DateOnly Today = new(2026, 12, 17);

    private sealed record Entry(RundownItemKind Kind, double Seconds = 0, FixedTime? Fixed = null,
        RundownTransition Transition = RundownTransition.Auto) : IRundownEntry
    {
        public TimeSpan Duration => TimeSpan.FromSeconds(Seconds);
        public TimeSpan? Segue => null;
        public TimeSpan? Crossfade => null;
    }

    private static Entry Track(double seconds) => new(RundownItemKind.Track, seconds);
    private static Entry Hard(string time, double seconds = 60) => At(time, seconds, FixedTimeMode.Hard);
    private static Entry Soft(string time, double seconds = 60) => At(time, seconds, FixedTimeMode.Soft);
    private static Entry At(string time, double seconds, FixedTimeMode mode) => new(RundownItemKind.Track, seconds, new(Time(time), mode));
    private static TimeOnly Time(string time) => TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute, int second)
    {
        var local = new DateTime(year, month, day, hour, minute, second);
        return new(local, Paris.GetUtcOffset(local));
    }

    private static DateTimeOffset Resolve(string time, DateOnly? airDate, DateTimeOffset now) =>
        RundownFixedTimes.Resolve(Time(time), airDate, now, Paris);

    private static IReadOnlyList<FixedPoint> Points(Entry[] entries, DateTimeOffset? since = null, DateTimeOffset? now = null) =>
        RundownFixedTimes.Points(entries, 0, Today, now ?? Now, since, Paris);

    private static RundownSchedule Schedule(Entry[] entries, RundownMode mode = RundownMode.Assisted, DateTimeOffset? since = null,
        DateTimeOffset? now = null, RundownPlayback? current = null) =>
        RundownSequence.Schedule(entries, 0, current, now ?? Now, mode, true, TimeSpan.Zero, Points(entries, since, now), true);

    private static string[] Show(RundownSchedule schedule) => [.. schedule.Upcoming.Select(item =>
        item.Skipped ? "saut" : TimeZoneInfo.ConvertTime(item.At, Paris).ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture))];

    [Fact]
    public void ADatedRundownKeepsItsDayAndTheFollowingNight()
    {
        Assert.Equal(Local(2026, 12, 17, 18, 0, 0), Resolve("18:00", Today, Now));
        // La veille et le lendemain : l'heure reste celle du jour prévu, rien ne se déclenche.
        Assert.Equal(Local(2026, 12, 17, 18, 0, 0), Resolve("18:00", Today, Now.AddDays(-1)));
        Assert.Equal(Local(2026, 12, 17, 18, 0, 0), Resolve("18:00", Today, Now.AddDays(1)));
        var evening = Local(2026, 12, 17, 23, 30, 0);
        Assert.Equal(Local(2026, 12, 18, 0, 0, 0), Resolve("00:00", Today, evening));
        Assert.Equal(Local(2026, 12, 18, 1, 0, 0), Resolve("01:00", Today, evening));
        Assert.Equal(Local(2026, 12, 17, 5, 0, 0), Resolve("05:00", Today, Local(2026, 12, 17, 4, 0, 0)));
    }

    [Fact]
    public void WithoutADateTheNearestOccurrenceWins()
    {
        Assert.Equal(Local(2026, 12, 17, 18, 0, 0), Resolve("18:00", null, Now));
        Assert.Equal(Local(2026, 12, 18, 0, 0, 0), Resolve("00:00", null, Local(2026, 12, 17, 23, 59, 0)));
        Assert.Equal(Local(2026, 12, 17, 23, 59, 0), Resolve("23:59", null, Local(2026, 12, 18, 0, 1, 0)));
    }

    [Fact]
    public void DaylightSavingChangesKeepTheWallClockTime()
    {
        var spring = new DateOnly(2027, 3, 28); // 2 h devient 3 h.
        Assert.Equal(TimeSpan.FromMinutes(90),
            Resolve("03:30", spring, Local(2027, 3, 28, 1, 0, 0)) - Local(2027, 3, 28, 1, 0, 0));
        var autumn = new DateOnly(2026, 10, 25); // 3 h redevient 2 h.
        Assert.Equal(TimeSpan.FromHours(3),
            Resolve("03:00", autumn, Local(2026, 10, 25, 1, 0, 0)) - Local(2026, 10, 25, 1, 0, 0));
    }

    [Fact]
    public void AnHourAlreadyPastAtTheStartIsIgnored()
    {
        Entry[] entries = [Track(60), Hard("17:49"), Soft("18:00")];
        Assert.Equal([2], Points(entries).Select(point => point.Index));
        Assert.Equal([2], Points(entries, Now.AddSeconds(-30)).Select(point => point.Index));
        Assert.Equal([1, 2], Points(entries, Now.AddMinutes(-5)).Select(point => point.Index));
    }

    [Fact]
    public void AHardTimeMissedByMoreThanTenSecondsBecomesSoft()
    {
        Entry[] entries = [Hard("17:50")];
        var since = Now.AddMinutes(-5);
        Assert.Equal(FixedTimeMode.Hard, Points(entries, since, Now.AddSeconds(10)).Single().Mode);
        Assert.Equal(FixedTimeMode.Soft, Points(entries, since, Now.AddSeconds(10.1)).Single().Mode);
        Assert.Null(RundownFixedTimes.NextHard(Points(entries, since, Now.AddSeconds(11))));
    }

    [Fact]
    public void TheNextTimeIsTheDueOneThenTheEarliest()
    {
        Entry[] entries = [Hard("18:30"), Soft("18:00"), Soft("17:49")];
        Assert.Equal(1, RundownFixedTimes.Next(Points(entries), Now)!.Value.Index);
        Assert.Equal(2, RundownFixedTimes.Next(Points(entries, Now.AddMinutes(-5)), Now)!.Value.Index);
        Assert.Equal(0, RundownFixedTimes.NextHard(Points(entries))!.Value.Index);
        Assert.True(RundownFixedTimes.OutOfOrder(Points(entries)));
        Assert.False(RundownFixedTimes.OutOfOrder(Points([Soft("18:00"), Hard("18:30")])));
        Assert.Null(RundownFixedTimes.Next([], Now));
    }

    [Fact]
    public void AHardTimeCutsTheTrackOnAirAndSkipsTheOthers()
    {
        // 17:50 + 8 min = 17:58, 4 min de plus débordent : la ligne de 18:02 saute, le flash part à l'heure pile.
        var schedule = Schedule([Track(480), Track(240), Track(120), Hard("18:00"), Track(60)]);
        Assert.Equal(["17:50:00", "17:58:00", "saut", "18:00:00", "18:01:00"], Show(schedule));
        Assert.Equal(TimeSpan.FromMinutes(4), schedule.Fixed!.Value.Drift); // Sans saut : 18:04.
        Assert.False(schedule.Upcoming[3].Provisional);
    }

    [Fact]
    public void ASoftTimeWaitsForTheEndOfTheTrackOnAir()
    {
        var schedule = Schedule([Track(480), Track(240), Track(120), Soft("18:00"), Track(60)]);
        Assert.Equal(["17:50:00", "17:58:00", "saut", "18:02:00", "18:03:00"], Show(schedule));
    }

    [Fact]
    public void ArrivingEarlyMakesAHardTimeWaitAndASoftTimeStart()
    {
        var hard = Schedule([Track(480), Hard("18:00"), Track(60)]);
        Assert.Equal(["17:50:00", "18:00:00", "18:01:00"], Show(hard));
        Assert.Equal(TimeSpan.FromMinutes(-2), hard.Fixed!.Value.Drift);
        Assert.Equal(["17:50:00", "17:58:00", "17:59:00"], Show(Schedule([Track(480), Soft("18:00"), Track(60)])));
    }

    [Fact]
    public void ManualModeNeverSkipsOrCuts()
    {
        var schedule = Schedule([Track(480), Track(240), Track(120), Hard("18:00")], RundownMode.Manual);
        Assert.Equal(["17:50:00", "17:58:00", "18:02:00", "18:04:00"], Show(schedule));
        Assert.Equal(TimeSpan.FromMinutes(4), schedule.Fixed!.Value.Drift);
    }

    [Fact]
    public void AHardTimeIsCertainEvenBehindAStop()
    {
        var schedule = Schedule([Track(60), new(RundownItemKind.Stop), Hard("18:00"), Track(60)]);
        Assert.Equal([false, false, false, false], schedule.Upcoming.Select(item => item.Provisional));
        Assert.True(Schedule([Track(60), new(RundownItemKind.Stop), Soft("18:00")]).Upcoming[2].Provisional);
    }

    [Fact]
    public void ADueSoftTimeFollowsTheTrackOnAir()
    {
        Entry[] entries = [Track(240), Soft("17:49"), Track(60)];
        var playing = new RundownPlayback(Track(100), TimeSpan.FromSeconds(70), true);
        Assert.Equal(["saut", "17:50:30", "17:51:30"], Show(Schedule(entries, since: Now.AddMinutes(-5), current: playing)));
    }

    [Fact]
    public void TwoTimesInARowAreBothRespected()
    {
        var schedule = Schedule([Track(900), Hard("18:00", 30), Track(3600), Track(60), Hard("18:30", 30)]);
        Assert.Equal(["17:50:00", "18:00:00", "18:00:30", "saut", "18:30:00"], Show(schedule));
        Assert.Equal((1, TimeSpan.FromMinutes(5)), (schedule.Fixed!.Value.Point.Index, schedule.Fixed!.Value.Drift));
    }

    [Theory]
    [InlineData("18:00", "18:00:00")]
    [InlineData(" 8:30 ", "08:30:00")]
    [InlineData("23:59:59", "23:59:59")]
    [InlineData("24:00", null)]
    [InlineData("18", null)]
    [InlineData("18:60", null)]
    [InlineData("", null)]
    public void TheDialogReadsHours(string text, string? expected)
    {
        Assert.Equal(expected is not null, FixedTimeDialog.TryParse(text, out var time));
        if (expected is not null)
            Assert.Equal(expected, RundownRow.FormatFixed(time));
    }

    [Theory]
    [InlineData(3725, 0, "1:02:05", RundownAlertLevel.None, "à l’heure", RundownAlertLevel.None)]
    [InlineData(60.4, 29, "1:01", RundownAlertLevel.None, "0:29 de trop", RundownAlertLevel.None)]
    [InlineData(61, 0, "1:01", RundownAlertLevel.None, "à l’heure", RundownAlertLevel.None)]
    [InlineData(60, 30, "1:00", RundownAlertLevel.Orange, "0:30 de trop", RundownAlertLevel.Orange)]
    [InlineData(11, 0, "0:11", RundownAlertLevel.Orange, "à l’heure", RundownAlertLevel.None)]
    [InlineData(10, 120, "0:10", RundownAlertLevel.Red, "2:00 de trop", RundownAlertLevel.Red)]
    [InlineData(300, -40, "5:00", RundownAlertLevel.None, "0:40 à combler", RundownAlertLevel.Orange)]
    [InlineData(-45, 60, "+0:45", RundownAlertLevel.Red, "en retard", RundownAlertLevel.Red)]
    public void TheCounterTellsTimeLeftAndDrift(double left, double drift, string countdown, RundownAlertLevel level,
        string gap, RundownAlertLevel gapLevel)
    {
        var view = new FixedTimeView();
        view.Show("Flash", new(Time("18:00"), FixedTimeMode.Hard), TimeSpan.FromSeconds(left), TimeSpan.FromSeconds(drift), false);
        Assert.True(view.IsVisible);
        Assert.Equal("FIXE 18:00:00 · Flash", view.Label);
        Assert.Equal((countdown, level, gap, gapLevel), (view.Countdown, view.CountdownLevel, view.Drift, view.DriftLevel));
    }

    [Fact]
    public void TheCounterStaysSilentOnDriftBeforeTheStartAndReportsABadFile()
    {
        var view = new FixedTimeView();
        var wanted = new FixedTime(Time("18:00"), FixedTimeMode.Soft);
        view.Show("Flash", wanted, TimeSpan.FromMinutes(5), null, false);
        Assert.Equal(("SOUPLE 18:00:00 · Flash", ""), (view.Label, view.Drift));
        view.Show("Flash", wanted, TimeSpan.FromMinutes(5), null, true);
        Assert.Equal(RundownAlertLevel.Red, view.DriftLevel);
        view.Clear();
        Assert.False(view.IsVisible);
    }
}
