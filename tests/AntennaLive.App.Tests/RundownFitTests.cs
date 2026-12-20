using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Ajustement à la prochaine heure fixe (CON-23) : un test par règle de proposition et de prévision.</summary>
public sealed class RundownFitTests
{
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");
    private static readonly DateTimeOffset Now = Local(17, 50, 0);
    private static readonly DateOnly Today = new(2026, 12, 17);

    private sealed record Entry(RundownItemKind Kind, double Seconds = 0, FixedTime? Fixed = null) : IRundownEntry
    {
        public RundownTransition Transition => RundownTransition.Auto;
        public TimeSpan Duration => TimeSpan.FromSeconds(Seconds);
        public TimeSpan? Segue => null;
        public TimeSpan? Crossfade => null;
    }

    private static Entry Track(double seconds) => new(RundownItemKind.Track, seconds);
    private static Entry Fixed(string time, FixedTimeMode mode = FixedTimeMode.Hard) =>
        new(RundownItemKind.Track, 60, new(TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture), mode));

    private static DateTimeOffset Local(int hour, int minute, int second)
    {
        var local = new DateTime(2026, 12, 17, hour, minute, second);
        return new(local, Paris.GetUtcOffset(local));
    }

    private static RundownForecastInput Input(Entry[] entries, RundownMode mode = RundownMode.Assisted, int next = 0,
        double crossfade = 0) =>
        new(entries, next, null, Now, mode, true, TimeSpan.FromSeconds(crossfade),
            RundownFixedTimes.Points(entries, next, Today, Now, null, Paris), true);

    private static RundownFitPlan? Plan(RundownForecastInput input, Func<int, bool>? removable = null, params int[] cut) =>
        RundownFit.Plan(input, removable ?? (_ => true), index => cut.Contains(index));

    // 980 s de titres avant 18:00, soit 380 s de trop à 17:50.
    private static Entry[] Overflowing(FixedTimeMode mode = FixedTimeMode.Hard) =>
        [Track(240), Track(200), Track(180), Track(150), Track(210), Fixed("18:00", mode)];

    [Fact]
    public void WithoutAFixedTimeThereIsNothingToFit()
    {
        Assert.Null(Plan(Input([Track(200), Track(300)])));
        Assert.Null(RundownFit.Forecast(Input([Track(200)])));
    }

    [Fact]
    public void ADriftWithinTheToleranceNeedsNothing()
    {
        var plan = Plan(Input([Track(300), Track(320), Fixed("18:00")]))!; // 20 s de trop

        Assert.Equal(RundownFitKind.None, plan.Kind);
        Assert.Equal(TimeSpan.FromSeconds(20), plan.Drift);
        Assert.Empty(plan.Remove);
    }

    [Theory]
    [InlineData(FixedTimeMode.Hard)]
    [InlineData(FixedTimeMode.Soft)]
    public void AnOverflowProposesTheRowsWhoseRemovalLandsOnTheHour(FixedTimeMode mode)
    {
        var plan = Plan(Input(Overflowing(mode)))!;

        Assert.Equal(RundownFitKind.Remove, plan.Kind);
        Assert.Equal(TimeSpan.FromSeconds(380), plan.Drift);
        Assert.Equal([1, 2], plan.Remove); // 200 + 180 = 380 s : pile à l'heure
        Assert.Equal(TimeSpan.Zero, plan.Result);
        Assert.Equal(3, plan.InsertAt);
    }

    [Fact]
    public void RowsMarkedToCutGoFirst()
    {
        var plan = Plan(Input(Overflowing()), null, 0, 3)!;

        Assert.Equal([0, 3], plan.Remove); // 390 s : 10 s d'avance, dans la tolérance, sans toucher aux lignes ordinaires
        Assert.Equal(TimeSpan.FromSeconds(-10), plan.Result);
    }

    [Fact]
    public void LockedOrStartedRowsAreNeverProposed()
    {
        var plan = Plan(Input(Overflowing()), index => index is not (1 or 2))!;

        Assert.DoesNotContain(1, plan.Remove);
        Assert.DoesNotContain(2, plan.Remove);
        Assert.InRange(plan.Result.TotalSeconds, -30, 30);
    }

    [Fact]
    public void RowsAlreadyPlayedStayOutOfTheProposal()
    {
        Entry[] entries = [Track(600), Track(240), Track(200), Track(180), Track(150), Track(210), Fixed("18:00")];
        var plan = Plan(Input(entries, next: 1))!;

        Assert.All(plan.Remove, index => Assert.True(index >= 1));
        Assert.Equal([2, 3], plan.Remove);
    }

    [Fact]
    public void AFixedRowIsNeverRemoved()
    {
        Entry[] entries = [Track(120), Track(300), Fixed("17:55", FixedTimeMode.Soft), Track(300), Fixed("18:10")];
        var input = Input(entries);

        // La prochaine heure est 17:55 : 120 s de trop, retirées avec la première ligne ; la ligne calée reste.
        var plan = Plan(input)!;
        Assert.Equal(Local(17, 55, 0), plan.Point.At);
        Assert.Equal([0], plan.Remove);
        Assert.Throws<ArgumentOutOfRangeException>(() => RundownFit.Forecast(input, [2]));
    }

    [Fact]
    public void WhenNothingCanBeRemovedTheOverflowIsUnreachable()
    {
        var plan = Plan(Input(Overflowing()), _ => false)!;

        Assert.Equal(RundownFitKind.Unreachable, plan.Kind);
        Assert.Empty(plan.Remove);
        Assert.Equal(plan.Drift, plan.Result);
    }

    [Fact]
    public void TheResultIsCheckedWithTheRealScheduleCrossfadesIncluded()
    {
        var input = Input(Overflowing(), crossfade: 3);
        var plan = Plan(input)!;

        Assert.Equal(RundownFit.Forecast(input, plan.Remove)!.Value.Drift, plan.Result);
        Assert.InRange(plan.Result.TotalSeconds, -30, 30);
    }

    [Fact]
    public void MissingContentGivesTheDurationToFillBeforeTheFixedRow()
    {
        var plan = Plan(Input([Track(180), Track(180), Fixed("18:00")]))!;

        Assert.Equal(RundownFitKind.Add, plan.Kind);
        Assert.Equal(TimeSpan.FromSeconds(240), plan.Missing);
        Assert.Equal(2, plan.InsertAt);
    }

    [Fact]
    public void TitlesAddedBeforeTheFixedRowAreForecast()
    {
        var input = Input([Track(180), Track(180), Fixed("18:00")]);

        Assert.Equal(TimeSpan.Zero, RundownFit.Forecast(input, added: [Track(240)])!.Value.Drift);
        Assert.Equal(TimeSpan.FromSeconds(-240), RundownFit.Forecast(input)!.Value.Drift);
    }

    [Fact]
    public void InManualModeTheHourOnlyAlertsButTheDriftIsStillFitted()
    {
        var plan = Plan(Input(Overflowing(), RundownMode.Manual))!;

        Assert.Equal(RundownFitKind.Remove, plan.Kind);
        Assert.Equal(TimeSpan.Zero, plan.Result);
    }
}
