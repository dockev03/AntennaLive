using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Ordre de passage et heures d'un conducteur avec lignes spéciales (CON-13).</summary>
public sealed class RundownSequenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 9, 0, 0, TimeSpan.FromHours(1));
    private static readonly TimeSpan Crossfade = TimeSpan.FromSeconds(2);

    private sealed record Entry(RundownItemKind Kind, double Seconds = 0, RundownTransition Transition = RundownTransition.Auto,
        double? SegueSeconds = null) : IRundownEntry
    {
        public TimeSpan Duration => TimeSpan.FromSeconds(Seconds);
        public TimeSpan? Segue => SegueSeconds is { } segue ? TimeSpan.FromSeconds(segue) : null;
        public TimeSpan? Crossfade => null;
    }

    private static readonly Entry Stop = new(RundownItemKind.Stop);
    private static readonly Entry Note = new(RundownItemKind.Note);
    private static readonly Entry Comment = new(RundownItemKind.Comment);
    private static Entry Mic(double seconds) => new(RundownItemKind.Microphone, seconds);
    private static Entry Track(double seconds, double? segue = null, RundownTransition transition = RundownTransition.Auto) =>
        new(RundownItemKind.Track, seconds, transition, segue);

    private static double[] Offsets(RundownSchedule schedule) =>
        [.. schedule.Upcoming.Select(item => (item.At - Now).TotalSeconds), (schedule.End.At - Now).TotalSeconds];

    private static bool[] Provisional(RundownSchedule schedule) =>
        [.. schedule.Upcoming.Select(item => item.Provisional), schedule.End.Provisional];

    private static RundownSchedule Schedule(IRundownEntry[] entries, RundownMode mode, bool armed = true, int next = 0,
        RundownPlayback? current = null) =>
        RundownSequence.Schedule(entries, next, current, Now, mode, armed, Crossfade);

    [Theory]
    [InlineData(1.0, 40)]
    [InlineData(1.08, 36.888889)]
    [InlineData(0.92, 43.652174)]
    public void TheCurrentTrackSpeedSetsTheRealTimeBeforeTheNextLine(double speed, double expected)
    {
        // 60 s de titre lus jusqu'à 18 s, fondu de 2 s réelles : il reste (42 - 2 x vitesse) s du titre avant le
        // départ du suivant, jouées à la vitesse choisie.
        Entry[] entries = [Track(60, transition: RundownTransition.Fade), Track(30)];
        var schedule = Schedule(entries, RundownMode.Auto, next: 1,
            current: new RundownPlayback(entries[0], TimeSpan.FromSeconds(18), true) { Speed = speed });
        var offsets = Offsets(schedule);
        Assert.Equal(expected, offsets[0], 5);
        Assert.Equal(expected + 30, offsets[1], 5); // Les lignes à venir gardent leur vitesse d'origine.
    }

    [Theory]
    [InlineData(RundownTransition.Fade, 33)]
    [InlineData(RundownTransition.Auto, 42)] // Seul un fondu se cale (AUD-18).
    public void ABeatMatchedStartReplacesTheClassicMixPoint(RundownTransition transition, double expected)
    {
        // Fondu classique à 58 s ; départ calé prévu par le moteur à 51 s du titre, lu jusqu'à 18 s.
        Entry[] entries = [Track(60, transition: transition), Track(30)];
        var schedule = Schedule(entries, RundownMode.Auto, next: 1,
            current: new RundownPlayback(entries[0], TimeSpan.FromSeconds(18), true)
            {
                BeatMixStart = TimeSpan.FromSeconds(51)
            });
        Assert.Equal(expected, Offsets(schedule)[0], 5);
    }

    [Fact]
    public void APlaybackWithoutSpeedIsAtTheOriginalSpeed() =>
        Assert.Equal(1, default(RundownPlayback).Speed);

    [Fact]
    public void NextTrackSkipsEverySpecialLine()
    {
        Entry[] entries = [Note, Stop, Track(10), Mic(5), Comment];
        Assert.Equal(2, RundownSequence.NextTrack(entries, 0));
        Assert.Equal(2, RundownSequence.NextTrack(entries, 2));
        Assert.Equal(5, RundownSequence.NextTrack(entries, 3));
        Assert.Equal(5, RundownSequence.NextTrack(entries, 5));
        Assert.Equal(0, RundownSequence.NextTrack([], 0));
    }

    [Theory]
    [InlineData(RundownItemKind.Stop, RundownMode.Assisted, true)]
    [InlineData(RundownItemKind.Microphone, RundownMode.Assisted, true)]
    [InlineData(RundownItemKind.Stop, RundownMode.Manual, true)]
    [InlineData(RundownItemKind.Microphone, RundownMode.Manual, true)]
    [InlineData(RundownItemKind.Stop, RundownMode.Auto, false)]
    [InlineData(RundownItemKind.Microphone, RundownMode.Auto, false)]
    [InlineData(RundownItemKind.Note, RundownMode.Assisted, false)]
    [InlineData(RundownItemKind.Comment, RundownMode.Assisted, false)]
    [InlineData(RundownItemKind.Note, RundownMode.Manual, false)]
    public void OnlyStopAndMicrophoneHoldTheSequenceOutsideAuto(RundownItemKind kind, RundownMode mode, bool holds) =>
        Assert.Equal(holds, RundownSequence.Holds([new Entry(kind)], 0, 1, mode));

    [Fact]
    public void AssistedPlaysToTheEndThenWaitsForTheMicrophone()
    {
        var schedule = Schedule([Track(10, segue: 6), Mic(60), Track(20)], RundownMode.Assisted);
        Assert.Equal([0, 10, 70, 90], Offsets(schedule));
        Assert.Equal([false, false, true, true], Provisional(schedule));
    }

    [Fact]
    public void AutoPassesStopAndMicrophoneWithoutWaiting()
    {
        var schedule = Schedule([Track(10, segue: 6), Stop, Mic(60), Track(20)], RundownMode.Auto);
        Assert.Equal([0, 6, 6, 6, 26], Offsets(schedule));
        Assert.DoesNotContain(true, Provisional(schedule));
    }

    [Fact]
    public void NotesAndCommentsChangeNoTime()
    {
        var plain = Schedule([Track(10, segue: 6), Track(20)], RundownMode.Assisted);
        var annotated = Schedule([Track(10, segue: 6), Note, Comment, Track(20)], RundownMode.Assisted);
        Assert.Equal(Offsets(plain)[1], Offsets(annotated)[3]);
        Assert.Equal(plain.End, annotated.End);
    }

    [Fact]
    public void ConsecutiveSpeechesAddUpAndCountAtTheEndOfTheRundown()
    {
        Assert.Equal([0, 10, 10, 40, 60, 65],
            Offsets(Schedule([Track(10), Stop, Mic(30), Mic(20), Track(5)], RundownMode.Assisted)));
        Assert.Equal([0, 10, 40], Offsets(Schedule([Track(10), Mic(30)], RundownMode.Assisted)));
        Assert.Equal([0, 10, 10], Offsets(Schedule([Track(10), Mic(30)], RundownMode.Auto)));
    }

    [Fact]
    public void TheCurrentTrackGivesTheRemainingTimeBeforeTheSpeech()
    {
        var playing = Track(10, segue: 6);
        IRundownEntry[] entries = [playing, Mic(60), Track(20)];
        var position = TimeSpan.FromSeconds(4);
        Assert.Equal([6, 66, 86],
            Offsets(Schedule(entries, RundownMode.Assisted, next: 1, current: new(playing, position, true))));
        Assert.Equal([2, 2, 22],
            Offsets(Schedule(entries, RundownMode.Auto, next: 1, current: new(playing, position, true))));
        // Titre terminé, en pleine prise de parole : la durée prévue se compte à partir de maintenant.
        Assert.Equal([0, 60, 80], Offsets(Schedule(entries, RundownMode.Assisted, false, 1, new(playing, null, false))));
    }

    [Fact]
    public void StopTransitionKeepsItsMeaningNextToSpecialLines()
    {
        var assisted = Schedule([Track(10, transition: RundownTransition.Stop), Note, Track(20)], RundownMode.Assisted);
        Assert.Equal([0, 10, 10, 30], Offsets(assisted));
        Assert.Equal([false, true, true, true], Provisional(assisted));
    }

    [Fact]
    public void FadeOverlapsTheNextTrackAcrossANote() =>
        Assert.Equal([0, 8, 8, 28],
            Offsets(Schedule([Track(10, transition: RundownTransition.Fade), Note, Track(20)], RundownMode.Auto)));

    [Fact]
    public void AnEmptyOrDisarmedRundownStartsNow()
    {
        Assert.Equal(new RundownEstimate(Now, false), Schedule([], RundownMode.Auto).End);
        Assert.Equal([true, true], Provisional(Schedule([Track(10)], RundownMode.Manual, armed: false)));
    }
}
