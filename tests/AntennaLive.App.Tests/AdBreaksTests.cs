using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Règles des écrans publicitaires du conducteur (POR-04, ADR-85).</summary>
public sealed class AdBreaksTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 7, 0, 0, TimeSpan.Zero);
    private static readonly Guid Break = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private sealed record Entry(double Minutes, Guid? Block = null, FixedTime? Fixed = null) : IRundownEntry
    {
        public RundownItemKind Kind => RundownItemKind.Track;
        public RundownTransition Transition => RundownTransition.Cut;
        public TimeSpan Duration => TimeSpan.FromMinutes(Minutes);
        public TimeSpan? Segue => null;
        public TimeSpan? Crossfade => null;
    }

    private static FixedTime At(int minute, FixedTimeMode mode) => new(new TimeOnly(7, minute), mode);

    private static RundownForecastInput Input(Entry[] entries, Entry? current = null, DateTimeOffset? now = null)
    {
        var at = now ?? Now;
        return new(entries, 0, current is null ? null : new(current, TimeSpan.Zero, true), at, RundownMode.Assisted, true,
            TimeSpan.Zero, RundownFixedTimes.Points(entries, 0, null, at, Now.AddHours(-1), TimeZoneInfo.Utc), true);
    }

    private static string[] Show(RundownForecastInput input) =>
        [.. input.Schedule().Upcoming.Select(item => item.Skipped ? "saut" : item.At.ToString("HH:mm"))];

    [Fact]
    public void ABreakIsOpenFromOneHourBeforeUntilItsWindowEnds()
    {
        var due = Now.AddHours(2);
        var end = due.AddMinutes(15);
        Assert.False(AdBreaks.IsOpen(due, end, due.AddHours(-1).AddSeconds(-1)));
        Assert.True(AdBreaks.IsOpen(due, end, due.AddHours(-1)));
        Assert.True(AdBreaks.IsOpen(due, end, end.AddSeconds(-1)));
        Assert.False(AdBreaks.IsOpen(due, end, end));
    }

    [Fact]
    public void TheHourIsLocalAndBelongsToTheRundownDay()
    {
        var paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
        var due = new DateTimeOffset(2026, 12, 17, 23, 5, 0, 400, TimeSpan.Zero); // 0 h 05 le 18 à Paris.
        var now = due.AddMinutes(-30);
        Assert.Equal(new FixedTime(new TimeOnly(0, 5), FixedTimeMode.Soft), AdBreaks.FixedAt(due, false, new(2026, 12, 17), now, paris));
        Assert.Equal(new FixedTime(new TimeOnly(0, 5), FixedTimeMode.Hard), AdBreaks.FixedAt(due, true, null, now, paris));
        Assert.Null(AdBreaks.FixedAt(due, false, new(2026, 12, 20), now, paris));
    }

    [Fact]
    public void ABreakGoesBeforeTheFirstLineExpectedAtItsHour()
    {
        var input = Input([new(4), new(4), new(4), new(4)]);
        Assert.Equal(2, AdBreaks.Place(input, Now.AddMinutes(8)));
        Assert.Equal(3, AdBreaks.Place(input, Now.AddMinutes(9)));
        Assert.Equal(4, AdBreaks.Place(input, Now.AddMinutes(40)));
        Assert.Equal(0, AdBreaks.Place(input, Now.AddMinutes(-2)));
    }

    [Fact]
    public void ABreakRespectsFixedHoursAndOtherBreaks()
    {
        // Le flash de 7 h 10 borne un écran de 7 h 05, même si le contenu est trop court.
        Assert.Equal(1, AdBreaks.Place(Input([new(1), new(1, null, At(10, FixedTimeMode.Hard)), new(5)]), Now.AddMinutes(5)));
        // Un écran de la même heure passe après celui déjà posé, jamais au milieu.
        var other = Input([new(4), new(1, Other, At(4, FixedTimeMode.Soft)), new(1, Other), new(4)]);
        Assert.Equal(3, AdBreaks.Place(other, Now.AddMinutes(4)));
        Assert.Equal(3, AdBreaks.Outside(other.Entries, 2));
        Assert.Equal(1, AdBreaks.Outside(other.Entries, 1));
    }

    [Fact]
    public void ABreakReachedTooEarlyLetsTheOtherLinesPass()
    {
        Assert.Equal(3, AdBreaks.MoveLater(Input([new(4), new(4), new(4)]), 1, Now.AddMinutes(30)));
        Assert.Null(AdBreaks.MoveLater(Input([new(4), new(4), new(4)]), 1, Now.AddMinutes(9))); // Cinq minutes d'avance : il reste.
        Assert.Null(AdBreaks.MoveLater(Input([new(4)]), 1, Now.AddMinutes(30))); // Rien d'autre à passer.
    }

    [Fact]
    public void ASoftBreakIsExpectedAtMostFiveMinutesEarly()
    {
        Assert.Equal(["07:00", "07:15", "07:16"],
            Show(Input([new(1), new(1, Break, At(20, FixedTimeMode.Soft)), new(1, Break)])));
        Assert.Equal(["07:00", "07:01"], Show(Input([new(1), new(1, null, At(20, FixedTimeMode.Soft))])));
    }

    [Fact]
    public void AHardHourWaitsForTheEndOfAStartedBreak()
    {
        Entry[] entries = [new(2, Break), new(2, Break), new(3), new(1, null, At(3, FixedTimeMode.Hard))];
        Assert.Equal(["07:02", "07:04", "saut", "07:06"], Show(Input(entries, new(2, Break))));
        // Même règle quand l'heure tombe pendant le dernier son.
        Assert.Equal(["07:05"], Show(Input([new(1, null, At(3, FixedTimeMode.Hard))], new(5, Break))));
        // Un écran pas encore commencé à cette heure est sauté comme le reste.
        Assert.Equal(["07:00", "saut", "saut", "07:03"], Show(Input(
            [new(4), new(2, Break), new(2, Break), new(1, null, At(3, FixedTimeMode.Hard))])));
    }
}
