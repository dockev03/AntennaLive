using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Mode répétition (CON-26, ADR-66) : horloge décalée, compte rendu et coupe-circuits un par un.</summary>
public sealed class RehearsalTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 8, 0, 0, TimeSpan.FromHours(1));
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    private sealed class Inner(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => Start;
    }

    [Fact]
    public void TheClockShowsTheWantedTimeThenFollowsTheRealOneAndResets()
    {
        var inner = new Inner(new(2026, 12, 18, 14, 0, 0, TimeSpan.FromHours(1)));
        var clock = new RehearsalClock(inner);
        Assert.False(clock.IsShifted);
        Assert.Equal(inner.Now, clock.Now);

        clock.ShiftTo(new(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1)));
        Assert.True(clock.IsShifted);
        Assert.Equal(new(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1)), clock.Now);
        inner.Now = inner.Now.AddSeconds(5); // Le temps continue de s'écouler.
        Assert.Equal(new(2026, 12, 18, 10, 0, 5, TimeSpan.FromHours(1)), clock.Now);
        Assert.Equal(clock.Now.ToUniversalTime(), clock.UtcNow);

        clock.Reset();
        Assert.False(clock.IsShifted);
        Assert.Equal(inner.Now, clock.Now);
    }

    [Fact]
    public void TheBannerClockFollowsTheShiftedHour()
    {
        var time = new ManualTime();
        var clock = new RehearsalClock(new Inner(time.GetUtcNow()));
        var shifted = new ShiftedTimeProvider(time, clock);
        Assert.Equal(time.GetUtcNow(), shifted.GetUtcNow());
        clock.ShiftTo(time.GetUtcNow().AddHours(-6));
        Assert.Equal(time.GetUtcNow().AddHours(-6), shifted.GetUtcNow());
        Assert.Equal("03:59:58", StudioClock.Format(shifted));
        Assert.Equal(time.GetTimestamp(), shifted.GetTimestamp());
    }

    [Fact]
    public void TheStartHourAcceptsHoursMinutesAndSeconds()
    {
        Assert.True(RehearsalStartDialog.TryParse("9:30", out var morning));
        Assert.Equal(new TimeOnly(9, 30), morning);
        Assert.True(RehearsalStartDialog.TryParse(" 09:30:15 ", out var precise));
        Assert.Equal(new TimeOnly(9, 30, 15), precise);
        foreach (string invalid in new[] { "", "abc", "25:00", "10", "10:61" })
            Assert.False(RehearsalStartDialog.TryParse(invalid, out _), invalid);
    }

    [Fact]
    public void TheReportMeasuresDriftFixedTimesAndWhatWasNotPlayed()
    {
        DateTimeOffset At(int h, int m, int s) => new(2026, 12, 18, h, m, s, TimeSpan.Zero);
        var report = RehearsalReport.Build(
        [
            new("A", At(10, 0, 0), null, null),
            new("B", At(10, 3, 10), At(10, 3, 0), null),
            new("C", At(10, 29, 58), At(10, 30, 0), new FixedTime(new TimeOnly(10, 30), FixedTimeMode.Hard)),
            new("D", null, At(10, 33, 0), null, Skipped: true),
            new("E", null, null, null)
        ], At(10, 40, 0), TimeZoneInfo.Utc);

        Assert.Equal((3, 1, 1), (report.Played, report.Skipped, report.NotReached));
        Assert.Equal(TimeSpan.FromMinutes(40), report.Elapsed);
        Assert.Null(report.Lines[0].Drift);
        Assert.Equal(TimeSpan.FromSeconds(10), report.Lines[1].Drift);
        Assert.Equal(TimeSpan.FromSeconds(-2), report.Lines[2].Drift);
        Assert.Equal(TimeSpan.FromSeconds(-2), report.Lines[2].FixedDrift);
        Assert.Null(report.Lines[1].FixedDrift);
        Assert.True(report.Lines[3].Skipped);

        var empty = RehearsalReport.Build([new("A", null, null, null)], At(10, 0, 0), TimeZoneInfo.Utc);
        Assert.Null(empty.Elapsed);
        Assert.Equal((0, 0, 1), (empty.Played, empty.Skipped, empty.NotReached));
    }

    [Fact]
    public void TheReportTextNamesDriftsWithTheSameSecondResolutionAsTheBanner()
    {
        Assert.Equal(RehearsalText.ReportOnTime, RehearsalReportText.Drift(TimeSpan.FromMilliseconds(900)));
        Assert.Equal(string.Format(RehearsalText.ReportLate, RundownRow.FormatDuration(TimeSpan.FromSeconds(75))),
            RehearsalReportText.Drift(TimeSpan.FromSeconds(75)));
        Assert.Equal(string.Format(RehearsalText.ReportAhead, RundownRow.FormatDuration(TimeSpan.FromSeconds(3))),
            RehearsalReportText.Drift(TimeSpan.FromSeconds(-3)));

        var text = RehearsalReportText.Format(RehearsalReport.Build(
        [
            new("Premier", Start, null, null),
            new("Sauté", null, null, null, Skipped: true),
            new("Perdu", null, null, null)
        ], Start.AddMinutes(5), TimeZoneInfo.Utc));
        Assert.Contains("Premier", text);
        Assert.Contains(string.Format(RehearsalText.ReportSkipped, "Sauté"), text);
        Assert.Contains(string.Format(RehearsalText.ReportNotReached, "Perdu"), text);
        Assert.Contains(RundownRow.FormatDuration(TimeSpan.FromMinutes(5)), text);
    }

    [Fact]
    public void ARehearsalStartIsMarkedByTheRenderAndAStartAfterwardIsNot()
    {
        var starts = new PlaybackStarts();
        Assert.False(starts.Rehearsal);
        var display = new PlaybackDisplay("Titre");
        starts.Record(new(PlayerId.DeckA, display, Start, null));
        starts.Rehearsal = true;
        starts.Record(new(PlayerId.DeckB, display, Start, null));
        starts.Rehearsal = false;
        starts.Record(new(PlayerId.DeckA, display, Start, null));

        Assert.True(starts.TryRead(out var live));
        Assert.True(starts.TryRead(out var rehearsal));
        Assert.True(starts.TryRead(out var afterwards));
        Assert.False(starts.TryRead(out _));
        Assert.Equal([false, true, false], [live.Rehearsal, rehearsal.Rehearsal, afterwards.Rehearsal]);
    }

    [Fact]
    public async Task NothingEntersTheBroadcastJournalWhileRehearsingAndLoggingResumesAfterwards()
    {
        var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var journal = new AsRunRepository(database);
        await using var studio = new StudioPlayers(clock: new FixedClock());
        using var service = new AsRunService(studio, journal, NullLogger<AsRunService>.Instance);
        await service.StartAsync(default);
        string wave = Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav");

        studio.Starts.Rehearsal = true;
        await studio[PlayerId.DeckA].PlayReplacingAsync(wave, TimeSpan.Zero,
            new PlaybackDisplay("Répétition") { MediaId = 5 }, false, default);
        studio.Read(new byte[studio.WaveFormat.BlockAlign]);
        studio.Starts.Rehearsal = false;
        await studio[PlayerId.DeckB].PlayReplacingAsync(wave, TimeSpan.Zero,
            new PlaybackDisplay("Direct") { MediaId = 6 }, false, default);
        studio.Read(new byte[studio.WaveFormat.BlockAlign]);
        await service.StopAsync(default);

        var entry = Assert.Single(await journal.ReadAsync(Start, Start.AddMinutes(1), default));
        Assert.Equal("Direct", entry.Title);
        Assert.Equal(new AsRunSummary(0, null), await journal.SummarizeAsync(5, default));
        Assert.Equal(0, studio.Starts.Dropped);
    }

    [Fact]
    public async Task OnAirDeskReceivesNothingWhileSuspendedThenTheWholeCurrentState()
    {
        var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(new SettingRepository(database), new SecretProtector());
        Assert.True(await preferences.SaveAsync(false, true, "https://192.168.1.12", "test-token", default));
        var desk = new OnAirDeskSimulator();
        using var sync = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, desk);
        var before = new StudioState(null, null, null);
        var track = new StudioTrack("En cours", "Artiste", TimeSpan.FromSeconds(30), DateTimeOffset.UnixEpoch, null, null);
        sync.Publish(before);
        await sync.SynchronizeAsync(default);
        Assert.Equal(1, desk.Sends);

        sync.Suspended = true;
        int probes = desk.Probes;
        sync.Publish(new StudioState(track, null, true));
        for (int i = 0; i < 3; i++)
            await sync.SynchronizeAsync(default);
        Assert.Equal((1, probes), (desk.Sends, desk.Probes));
        Assert.Equal(before, desk.Latest);

        sync.Suspended = false;
        await sync.SynchronizeAsync(default);
        Assert.Equal(2, desk.Sends);
        Assert.Equal(new StudioState(track, null, true), desk.Latest);
    }

    [Fact]
    public void TakingTheAirIsRefusedWithAMessageButReleasingIsNot()
    {
        var panel = new AzuraCastPanel();
        string? shown = null;
        panel.TakeRefusal = () => "refus";
        panel.ShowRefusal = message => shown = message;
        panel.ToggleAirCommand.Execute(null);
        Assert.False(panel.LiveExpected);
        Assert.Equal("refus", shown);

        panel.TakeRefusal = () => null;
        panel.ToggleAirCommand.Execute(null);
        Assert.True(panel.LiveExpected);
        panel.TakeRefusal = () => "refus";
        panel.ToggleAirCommand.Execute(null); // Rendre l'antenne reste toujours possible.
        Assert.False(panel.LiveExpected);
    }

    [Fact]
    public void TheBannerStripStartsHiddenAndFollowsTheState()
    {
        var time = new ManualTime();
        using var panic = new PanicService(null!, null, () => TimeSpan.Zero, time);
        var banner = new StudioBannerModel(new StudioClock(time), null, panic, new PanicHold(time));
        bool ended = false;
        banner.Rehearsal.EndRequested = () => ended = true;
        Assert.False(banner.Rehearsal.IsActive);
        banner.Rehearsal.EndCommand.Execute(null);
        Assert.True(ended);
    }

    public void Dispose() => folder.Delete(recursive: true);
}
