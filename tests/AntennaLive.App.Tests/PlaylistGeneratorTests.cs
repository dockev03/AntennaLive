using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Génération automatique (CON-22) : un test par règle de choix, de rotation et de séparation.</summary>
public sealed class PlaylistGeneratorTests
{
    private const long Music = 1, Rock = 2, Pop = 3, Jingles = 4;
    private static readonly DateTimeOffset Start = new(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly Dictionary<long, long?> Parents = new() { [Music] = null, [Rock] = Music, [Pop] = Music, [Jingles] = null };

    private static PlaylistCandidate Media(long id, long category, string artist = "", double minutes = 3.5, long? work = null) =>
        new(id, category, PlaylistGenerator.TitleKey(id, work), PlaylistGenerator.ArtistKey(artist), TimeSpan.FromMinutes(minutes));

    private static ClockSlot Track(long? category, double minutes = 3.5) =>
        new(ClockSlotKind.Track, "Titre", TimeSpan.FromMinutes(minutes), category);

    private static ClockTemplate Clock(params ClockSlot[] slots) => new(1, "Heure", TimeSpan.FromHours(1), slots);

    private static PlaylistPlay Played(PlaylistCandidate media, double minutesAgo) =>
        new(media.TitleKey, media.ArtistKey, Start.AddMinutes(-minutesAgo));

    private static IReadOnlyList<PlaylistPick> Generate(ClockTemplate clock, IReadOnlyList<PlaylistCandidate> candidates,
        IReadOnlyList<PlaylistPlay>? history = null, PlaylistRules? rules = null, int seed = 1) =>
        PlaylistGenerator.Generate(clock, candidates, Parents, history ?? [], rules ?? PlaylistRules.Default, Start, new Random(seed));

    [Fact]
    public void OnlyTheTargetCategoryAndItsSubcategoriesAreCandidates()
    {
        var rock = Media(10, Rock, "A");
        var jingle = Media(11, Jingles);
        var picks = Generate(Clock(Track(Music), Track(Pop)), [rock, jingle]);

        Assert.Equal(rock, picks[0].Candidate); // Rock est une sous-catégorie de Musique
        Assert.Null(picks[1].Candidate);
        Assert.Equal(PlaylistGap.NoMedia, picks[1].Gap);
    }

    [Fact]
    public void ASlotWithoutCategoryStaysToBePicked()
    {
        var pick = Assert.Single(Generate(Clock(Track(null)), [Media(10, Rock)]));
        Assert.False(pick.IsFilled);
        Assert.Equal(PlaylistGap.NoCategory, pick.Gap);
    }

    [Fact]
    public void OnlyMusicalSlotsArePickedAndTheirIndexIsTheClockPosition()
    {
        var clock = Clock(
            new(ClockSlotKind.Chronicle, "Chronique", TimeSpan.FromMinutes(4)),
            new(ClockSlotKind.Note, "Consigne", TimeSpan.Zero, Rock),
            new(ClockSlotKind.Stop, "Arrêt", TimeSpan.Zero),
            Track(Rock));
        var pick = Assert.Single(Generate(clock, [Media(10, Rock)]));
        Assert.Equal(3, pick.SlotIndex);
    }

    [Fact]
    public void TheLeastRecentlyPlayedTitleComesFirstAndNeverPlayedBeatsPlayed()
    {
        var old = Media(10, Rock, "A");
        var recent = Media(11, Rock, "B");
        var fresh = Media(12, Rock, "C");
        var rules = new PlaylistRules(TimeSpan.Zero, TimeSpan.Zero);
        var history = new[] { Played(old, 600), Played(recent, 300) };

        Assert.Equal(fresh, Generate(Clock(Track(Rock)), [old, recent, fresh], history, rules)[0].Candidate);
        Assert.Equal(old, Generate(Clock(Track(Rock)), [old, recent], history, rules)[0].Candidate);
    }

    [Fact]
    public void ATitleDoesNotComeBackBeforeItsRest()
    {
        var a = Media(10, Rock, "A");
        var b = Media(11, Rock, "B");
        var rules = new PlaylistRules(TimeSpan.FromHours(4), TimeSpan.Zero);

        // Joués il y a 3 h 59 et 1 h : aucun n'a fini son repos, la règle est levée pour le moins récent.
        var picks = Generate(Clock(Track(Rock)), [a, b], [Played(b, 239), Played(a, 60)], rules);
        Assert.Equal(b, picks[0].Candidate);
        Assert.Equal(PlaylistRelaxation.TitleRest, picks[0].Relaxation);

        var rested = Generate(Clock(Track(Rock)), [a, b], [Played(b, 240), Played(a, 60)], rules);
        Assert.Equal(b, rested[0].Candidate);
        Assert.Equal(PlaylistRelaxation.None, rested[0].Relaxation);
    }

    [Fact]
    public void VersionsOfTheSameWorkShareTheirRest()
    {
        var radioEdit = Media(10, Rock, "A", work: 7);
        var extended = Media(11, Rock, "A", work: 7);
        var other = Media(12, Rock, "B");
        var rules = new PlaylistRules(TimeSpan.FromHours(4), TimeSpan.Zero);

        var pick = Generate(Clock(Track(Rock)), [extended, other], [Played(radioEdit, 30), Played(other, 300)], rules)[0];

        Assert.Equal(other, pick.Candidate);
        Assert.Equal(PlaylistRelaxation.None, pick.Relaxation);
    }

    [Fact]
    public void AnArtistIsSeparatedOnTrackSlotsOnly()
    {
        var a1 = Media(10, Rock, "Artiste A");
        var a2 = Media(11, Rock, "artiste a");
        var b = Media(12, Rock, "Artiste B");
        var rules = new PlaylistRules(TimeSpan.Zero, TimeSpan.FromMinutes(60));
        var history = new[] { Played(a1, 30), Played(b, 120) };

        Assert.Equal(b, Generate(Clock(Track(Rock)), [a2, b], history, rules)[0].Candidate);

        // Jingle ou pub : seul le repos et la rotation comptent.
        var jingle = new ClockSlot(ClockSlotKind.Jingle, "Jingle", TimeSpan.FromSeconds(15), Rock);
        Assert.Equal(a2, Generate(Clock(jingle), [a2, b], history, rules)[0].Candidate);
    }

    [Fact]
    public void AnUnknownArtistIsNeverSeparated()
    {
        var anonymous = Media(10, Rock, "");
        var rules = new PlaylistRules(TimeSpan.Zero, TimeSpan.FromMinutes(60));
        var picks = Generate(Clock(Track(Rock), Track(Rock)), [anonymous], [], rules);
        Assert.All(picks, pick => Assert.Equal(PlaylistRelaxation.None, pick.Relaxation));
    }

    [Fact]
    public void ArtistSeparationIsLiftedBeforeTitleRest()
    {
        var a = Media(10, Rock, "A");
        var b = Media(11, Rock, "B");
        var rules = new PlaylistRules(TimeSpan.FromHours(4), TimeSpan.FromMinutes(60));

        // a : artiste trop récent mais titre reposé ; b : titre pas reposé.
        var history = new[] { Played(Media(20, Pop, "A"), 10), Played(a, 300), Played(b, 100) };
        var pick = Generate(Clock(Track(Rock)), [a, b], history, rules)[0];
        Assert.Equal(a, pick.Candidate);
        Assert.Equal(PlaylistRelaxation.ArtistSeparation, pick.Relaxation);

        var single = Generate(Clock(Track(Rock)), [b], history, rules)[0];
        Assert.Equal(b, single.Candidate);
        Assert.Equal(PlaylistRelaxation.TitleRest, single.Relaxation);
    }

    [Fact]
    public void GeneratedPicksCountForTheFollowingSlotsOnTheEstimatedTimeline()
    {
        var a = Media(10, Rock, "A", minutes: 3);
        var b = Media(11, Rock, "B", minutes: 3);
        var rules = new PlaylistRules(TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(10));
        var chronicle = new ClockSlot(ClockSlotKind.Chronicle, "Chronique", TimeSpan.FromMinutes(20));

        var picks = Generate(Clock(Track(Rock), Track(Rock), chronicle, Track(Rock)), [a, b], [], rules);

        Assert.NotEqual(picks[0].Candidate, picks[1].Candidate);
        Assert.All(picks.Take(2), pick => Assert.Equal(PlaylistRelaxation.None, pick.Relaxation));
        // 26 min après le premier titre : l'artiste est séparé, mais le titre n'a pas fini son repos de 30 min.
        Assert.Equal(PlaylistRelaxation.TitleRest, picks[2].Relaxation);
        Assert.Equal(picks[0].Candidate, picks[2].Candidate); // le moins récent des deux
    }

    [Fact]
    public void AmongNeverPlayedTitlesTheClosestLengthWins()
    {
        var shortOne = Media(10, Rock, "A", minutes: 2);
        var close = Media(11, Rock, "B", minutes: 3.6);
        var longOne = Media(12, Rock, "C", minutes: 6);
        var pick = Generate(Clock(Track(Rock, minutes: 3.5)), [shortOne, close, longOne])[0];
        Assert.Equal(close, pick.Candidate);
    }

    [Fact]
    public void TiesAreDrawnWithTheGivenRandomSoTheResultIsReproducible()
    {
        PlaylistCandidate[] candidates = [.. Enumerable.Range(0, 20).Select(i => Media(100 + i, Rock, $"Artiste {i}"))];
        var clock = Clock(Track(Rock), Track(Rock), Track(Rock));

        var first = Generate(clock, candidates, seed: 42).Select(p => p.Candidate!.MediaId);
        var again = Generate(clock, candidates, seed: 42).Select(p => p.Candidate!.MediaId);
        Assert.Equal(first, again);

        var draws = Enumerable.Range(0, 30).Select(seed => Generate(clock, candidates, seed: seed)[0].Candidate!.MediaId).Distinct();
        Assert.True(draws.Count() > 1);
    }

    [Fact]
    public void PlaysAfterTheStartAreIgnored()
    {
        var a = Media(10, Rock, "A");
        var b = Media(11, Rock, "B");
        var rules = new PlaylistRules(TimeSpan.FromHours(4), TimeSpan.Zero);
        var pick = Generate(Clock(Track(Rock)), [a, b], [Played(a, -5), Played(b, 10)], rules)[0];
        Assert.Equal(a, pick.Candidate);
    }

    [Fact]
    public void RulesAreBoundedAndTheDefaultsAreFourHoursAndOneHour()
    {
        Assert.Equal(TimeSpan.FromHours(4), PlaylistRules.Default.TitleRest);
        Assert.Equal(TimeSpan.FromMinutes(60), PlaylistRules.Default.ArtistSeparation);
        Assert.True(new PlaylistRules(TimeSpan.Zero, TimeSpan.Zero).IsValid);
        Assert.False(new PlaylistRules(TimeSpan.FromHours(73), TimeSpan.Zero).IsValid);
        Assert.False(new PlaylistRules(TimeSpan.Zero, TimeSpan.FromHours(25)).IsValid);
        Assert.False(new PlaylistRules(TimeSpan.FromMinutes(-1), TimeSpan.Zero).IsValid);
        Assert.Throws<ArgumentException>(() =>
            Generate(Clock(Track(Rock)), [], rules: new PlaylistRules(TimeSpan.FromMinutes(-1), TimeSpan.Zero)));
        Assert.Equal(TimeSpan.FromHours(4), PlaylistRules.Default.Lookback);
    }

    [Fact]
    public void ACategoryCycleDoesNotLoop()
    {
        var cyclic = new Dictionary<long, long?> { [5] = 6, [6] = 5 };
        Assert.False(PlaylistGenerator.IsWithin(5, 9, cyclic));
        Assert.True(PlaylistGenerator.IsWithin(5, 6, cyclic));
    }

    [Fact]
    public void RulesTypedInTheDialogAreWholeMinutesWithinBounds()
    {
        Assert.Equal(new PlaylistRules(TimeSpan.FromMinutes(240), TimeSpan.FromMinutes(45)), PlaylistRulesDialog.Parse(" 240 ", "45"));
        Assert.Null(PlaylistRulesDialog.Parse("4320", "1441"));
        Assert.Null(PlaylistRulesDialog.Parse("-1", "10"));
        Assert.Null(PlaylistRulesDialog.Parse("2,5", "10"));
        Assert.NotNull(PlaylistRulesDialog.Parse("4320", "1440"));
    }
}
