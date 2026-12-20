using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Remplacement rapide (CON-25) et titres pour combler un manque (CON-23) : un test par règle de proposition.</summary>
public sealed class PlaylistSuggesterTests
{
    private const long Music = 1, Rock = 2, Pop = 3, Jingles = 4;
    private static readonly DateTimeOffset At = new(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly Dictionary<long, long?> Parents = new() { [Music] = null, [Rock] = Music, [Pop] = Music, [Jingles] = null };
    private static readonly TimeSpan Target = TimeSpan.FromMinutes(3.5);

    private static PlaylistCandidate Media(long id, long category, string artist = "", double seconds = 210, long? work = null) =>
        new(id, category, PlaylistGenerator.TitleKey(id, work), PlaylistGenerator.ArtistKey(artist), TimeSpan.FromSeconds(seconds));

    private static PlaylistPlay Played(PlaylistCandidate media, double minutesFromAt) =>
        new(media.TitleKey, media.ArtistKey, At.AddMinutes(minutesFromAt));

    private static IReadOnlyList<PlaylistSuggestion> Suggest(IReadOnlyList<PlaylistCandidate> candidates, long category = Music,
        string? replaced = null, IReadOnlyList<PlaylistPlay>? history = null, int count = PlaylistSuggester.DefaultCount) =>
        PlaylistSuggester.Suggest(candidates, category, Parents, Target, replaced, history ?? [], PlaylistRules.Default, At, count);

    private static IReadOnlyList<PlaylistSuggestion> Fill(IReadOnlyList<PlaylistCandidate> candidates, double gapSeconds,
        double overlapSeconds = 0, IReadOnlyList<PlaylistPlay>? history = null) =>
        PlaylistSuggester.FillGap(candidates, Music, Parents, TimeSpan.FromSeconds(gapSeconds), TimeSpan.FromSeconds(overlapSeconds),
            TimeSpan.FromSeconds(30), history ?? [], PlaylistRules.Default, At);

    [Fact]
    public void TheClosestDurationComesFirst()
    {
        var far = Media(10, Rock, "A", 300);
        var near = Media(11, Rock, "B", 215);
        var shorter = Media(12, Rock, "C", 200);

        var suggestions = Suggest([far, near, shorter]);

        Assert.Equal([near, shorter, far], suggestions.Select(s => s.Candidate));
        Assert.Equal(TimeSpan.FromSeconds(5), suggestions[0].Difference);
        Assert.Equal(TimeSpan.FromSeconds(-10), suggestions[1].Difference);
    }

    [Fact]
    public void SubcategoriesAreIncludedAndOtherCategoriesAreNot()
    {
        var rock = Media(10, Rock, "A");
        var jingle = Media(11, Jingles);

        Assert.Equal([rock], Suggest([rock, jingle]).Select(s => s.Candidate));
        Assert.Empty(Suggest([rock, jingle], Pop));
    }

    [Fact]
    public void TheReplacedTitleAndItsOtherVersionsAreExcluded()
    {
        var original = Media(10, Rock, "A", work: 7);
        var radioEdit = Media(11, Rock, "A", 200, work: 7);
        var other = Media(12, Rock, "B");

        Assert.Equal([other], Suggest([original, radioEdit, other], replaced: original.TitleKey).Select(s => s.Candidate));
    }

    [Fact]
    public void ATitleNotRestedIsFlaggedAndRankedLast()
    {
        var exact = Media(10, Rock, "A", 210);
        var further = Media(11, Rock, "B", 260);

        var suggestions = Suggest([exact, further], history: [Played(exact, -60)]);

        Assert.Equal([further, exact], suggestions.Select(s => s.Candidate));
        Assert.Equal(PlaylistRelaxation.None, suggestions[0].Breaks);
        Assert.Equal(PlaylistRelaxation.TitleRest, suggestions[1].Breaks);
    }

    [Fact]
    public void AnArtistTooCloseIsFlaggedBeforeAndAfterTheLine()
    {
        var a = Media(10, Rock, "Artiste");
        var b = Media(11, Rock, "Autre", 240);
        var sameArtistLater = Media(12, Pop, "Artiste");

        // La ligne suivante du conducteur, prévue dans 20 min, compte autant qu'une diffusion passée.
        var suggestions = Suggest([a, b], history: [Played(sameArtistLater, 20)]);

        Assert.Equal([b, a], suggestions.Select(s => s.Candidate));
        Assert.Equal(PlaylistRelaxation.ArtistSeparation, suggestions[1].Breaks);
    }

    [Fact]
    public void AtEqualDurationTheLeastRecentlyPlayedWins()
    {
        var recent = Media(10, Rock, "A");
        var older = Media(11, Rock, "B");
        var never = Media(12, Rock, "C");

        var suggestions = Suggest([recent, older, never], history: [Played(recent, -400), Played(older, -900)]);

        Assert.Equal([never, older, recent], suggestions.Select(s => s.Candidate));
    }

    [Fact]
    public void WithoutATargetDurationOnlyRulesAndRotationRank()
    {
        var shortRecent = Media(10, Rock, "A", 30);
        var longNever = Media(11, Rock, "B", 400);

        var suggestions = PlaylistSuggester.Suggest([shortRecent, longNever], Music, Parents, null, null,
            [Played(shortRecent, -600)], PlaylistRules.Default, At);

        Assert.Equal([longNever, shortRecent], suggestions.Select(s => s.Candidate));
        Assert.All(suggestions, s => Assert.Equal(TimeSpan.Zero, s.Difference));
    }

    [Fact]
    public void TheNumberOfSuggestionsIsCapped()
    {
        var many = Enumerable.Range(0, 15).Select(i => Media(100 + i, Rock, $"A{i}", 200 + i)).ToList();

        Assert.Equal(PlaylistSuggester.DefaultCount, Suggest(many).Count);
        Assert.Equal(3, Suggest(many, count: 3).Count);
    }

    [Fact]
    public void ASingleTitleFillsTheGapWhenOneFits()
    {
        var shortOne = Media(10, Rock, "A", 120);
        var fits = Media(11, Rock, "B", 185);

        Assert.Equal([fits], Fill([shortOne, fits], 180).Select(s => s.Candidate));
    }

    [Fact]
    public void TwoOrThreeTitlesFillALongerGap()
    {
        var a = Media(10, Rock, "A", 200);
        var b = Media(11, Rock, "B", 220);
        var c = Media(12, Rock, "C", 240);

        var two = Fill([a, b, c], 420);
        Assert.Equal(2, two.Count);
        Assert.InRange(two.Sum(s => s.Candidate.Duration.TotalSeconds), 390, 450);

        var three = Fill([a, b, c], 660);
        Assert.Equal(3, three.Count);
        Assert.Equal(660, three.Sum(s => s.Candidate.Duration.TotalSeconds));
    }

    [Fact]
    public void TheCrossfadeOverlapShortensWhatATitleAdds()
    {
        var exact = Media(10, Rock, "A", 180);
        var longer = Media(11, Rock, "B", 190);

        // Avec 10 s de fondu, 190 s n'allongent le conducteur que de 180 s.
        Assert.Equal([longer], Fill([exact, longer], 180, overlapSeconds: 10).Select(s => s.Candidate));
    }

    [Fact]
    public void TitlesAddedTogetherNeverShareAnArtist()
    {
        var a1 = Media(10, Rock, "Même", 210);
        var a2 = Media(11, Rock, "Même", 210);
        var b = Media(12, Rock, "Autre", 200);

        var titles = Fill([a1, a2, b], 420);

        Assert.Equal(2, titles.Count);
        Assert.Contains(b, titles.Select(s => s.Candidate));
    }

    [Fact]
    public void AGapFillRespectingTheRulesIsPreferred()
    {
        var rested = Media(10, Rock, "A", 200);
        var notRested = Media(11, Rock, "B", 180);

        var titles = Fill([rested, notRested], 180, history: [Played(notRested, -30)]);

        Assert.Equal([rested], titles.Select(s => s.Candidate)); // dans la tolérance de 30 s, et sans enfreindre le repos
    }

    [Fact]
    public void NothingToFillGivesNoTitle()
    {
        Assert.Empty(Fill([Media(10, Rock, "A")], 0));
        Assert.Empty(PlaylistSuggester.FillGap([Media(10, Jingles)], Music, Parents, TimeSpan.FromMinutes(3), TimeSpan.Zero,
            TimeSpan.FromSeconds(30), [], PlaylistRules.Default, At));
    }
}
