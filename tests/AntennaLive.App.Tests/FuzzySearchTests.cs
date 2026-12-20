using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class FuzzySearchTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Theory]
    [InlineData("milene farmer", "mylene farmer")]
    [InlineData("desenchante", "desenchantee")]
    [InlineData("desenchante", "désenchantée")]
    [InlineData("mylene", "mylène")]
    [InlineData("farmre", "farmer")]
    [InlineData("filipe", "philippe")]
    public void ASmallSpellingOrSoundMistakeStillMatches(string typed, string stored)
    {
        string[] words = MediaSearch.Words(typed);
        Assert.NotEqual(SearchMatch.None, MediaSearch.Match(stored, null, "Musiques", null, words));
    }

    [Theory]
    [InlineData("zzzz", "mylene farmer")]
    [InlineData("jazz", "mylene farmer")]
    [InlineData("abc", "abd")]
    [InlineData("farmers", "palmer")]
    public void UnrelatedOrTooShortWordsDoNotMatch(string typed, string stored) =>
        Assert.Equal(SearchMatch.None, MediaSearch.Match(stored, null, "Musiques", null, MediaSearch.Words(typed)));

    [Fact]
    public void AnExactReplyIsReportedAsExactAndAMistakeAsFuzzy()
    {
        Assert.Equal(SearchMatch.Exact, MediaSearch.Match("Désenchantée", "Mylène Farmer", "Musiques", 1991, MediaSearch.Words("desenchantee")));
        Assert.Equal(SearchMatch.Fuzzy, MediaSearch.Match("Désenchantée", "Mylène Farmer", "Musiques", 1991, MediaSearch.Words("desenchante milene")));
        Assert.Equal(SearchMatch.None, MediaSearch.Match("Désenchantée", "Mylène Farmer", "Musiques", 1991, MediaSearch.Words("desenchantee 1992")));
    }

    [Fact]
    public void ToleranceGrowsWithTheLengthOfTheWord()
    {
        Assert.Equal([0, 0, 1, 1, 2], new[] { 2, 3, 4, 7, 8 }.Select(FuzzyText.MaxEdits));
        Assert.Equal(1, FuzzyText.Distance("abcd", "abdc", 2));
        Assert.Equal(3, FuzzyText.Distance("abcdef", "uvwxyz", 2));
        Assert.Equal(FuzzyText.PhoneticKey("mylene"), FuzzyText.PhoneticKey("milene"));
    }

    [Fact]
    public async Task ExactResultsComeBeforeApproximateOnesInTheLibrary()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "library.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([
            new MediaItem(0, "a.wav", "Mylène approchée", "Farmer", null, 1990, null, 1, null),
            new MediaItem(0, "b.wav", "Milène exacte", "Farmer", null, 1991, null, 1, null),
            new MediaItem(0, "c.wav", "Autre", "Autre", null, 1992, null, 1, null)
        ], default);
        var model = new LibraryViewModel(media, new CategoryRepository(database), new MediaImporter(media));
        await model.LoadAsync();

        model.Search = "milene";
        await model.SearchTask;
        Assert.Equal(["Milène exacte", "Mylène approchée"], model.Rows.Select(row => row.Track.Title));
        model.Close();
    }

    [Fact]
    public void ABpmRangeExcludesTracksWithoutTempoAsSoonAsABoundIsSet()
    {
        var any = new MediaFilterCriteria();
        var fast = new MediaFilterCriteria { BpmMin = 120 };
        var window = new MediaFilterCriteria { BpmMin = 100, BpmMax = 130 };
        Assert.True(any.BpmMatches(null));
        Assert.False(fast.BpmMatches(null));
        Assert.True(fast.BpmMatches(120));
        Assert.False(fast.BpmMatches(119));
        Assert.True(window.BpmMatches(130));
        Assert.False(window.BpmMatches(131));
    }

    [Fact]
    public void CriteriaSurviveTheirJsonAndAnUnreadableOneIsRefused()
    {
        var criteria = new MediaFilterCriteria { Search = "80s fr", Tag = "FR", Decade = 1980, MissingOnly = true, BpmMin = 120, BpmMax = 180 };
        Assert.Equal(criteria, MediaFilterCriteria.FromJson(criteria.ToJson()));
        Assert.Null(MediaFilterCriteria.FromJson("{pas du json"));
        Assert.Null(MediaFilterCriteria.FromJson(""));
    }

    [Fact]
    public async Task SavedFiltersAreCreatedReplacedByNameAndDeleted()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "filters.db"));
        await database.InitializeAsync(default);
        var filters = new MediaFilterRepository(database);

        var first = await filters.SaveAsync("  Rapides  ", new MediaFilterCriteria { BpmMin = 130 }, default);
        await filters.SaveAsync("Anciens", new MediaFilterCriteria { Decade = 1980 }, default);
        var replaced = await filters.SaveAsync("RAPIDES", new MediaFilterCriteria { BpmMin = 140 }, default);

        Assert.Equal(first.Id, replaced.Id);
        var list = await filters.ListAsync(default);
        Assert.Equal(["Anciens", "Rapides"], list.Select(filter => filter.Name));
        Assert.Equal(140, list[1].Criteria.BpmMin);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => filters.SaveAsync("   ", new MediaFilterCriteria(), default));
        Assert.True(await filters.DeleteAsync(first.Id, default));
        Assert.False(await filters.DeleteAsync(first.Id, default));
        Assert.Equal(["Anciens"], (await filters.ListAsync(default)).Select(filter => filter.Name));
    }

    [Fact]
    public async Task RecallingASavedFilterAppliesItInOneClickAndAnyManualChangeClearsIt()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "library.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([
            new MediaItem(0, "a.wav", "Vite 80s", "Artiste", null, 1985, null, 1, null),
            new MediaItem(0, "b.wav", "Lent 80s", "Artiste", null, 1986, null, 1, null),
            new MediaItem(0, "c.wav", "Vite 90s", "Artiste", null, 1995, null, 1, null)
        ], default);
        var model = new LibraryViewModel(media, new CategoryRepository(database), new MediaImporter(media),
            filters: new MediaFilterRepository(database));
        await model.LoadAsync();
        await media.SaveBpmAsync(model.Rows.Single(row => row.Track.Title == "Vite 80s").Track.Id, 150, default);
        await media.SaveBpmAsync(model.Rows.Single(row => row.Track.Title == "Lent 80s").Track.Id, 80, default);
        await media.SaveBpmAsync(model.Rows.Single(row => row.Track.Title == "Vite 90s").Track.Id, 150, default);
        await model.RefreshCatalogAsync();

        model.DecadeFilter = model.DecadeChoices.Single(choice => choice.Year == 1980);
        model.BpmMin = 120;
        await model.SearchTask;
        Assert.Equal(["Vite 80s"], model.Rows.Select(row => row.Track.Title));
        await model.SaveFilterAsync("80s rapides");
        Assert.Equal("80s rapides", model.SelectedFilter?.Name);

        model.BpmMin = null;
        model.DecadeFilter = model.DecadeChoices[0];
        await model.SearchTask;
        Assert.Null(model.SelectedFilter);
        Assert.Equal(3, model.Rows.Count);

        model.SelectedFilter = model.SavedFilters.Single();
        await model.SearchTask;
        Assert.Equal(["Vite 80s"], model.Rows.Select(row => row.Track.Title));
        Assert.Equal(120, model.BpmMin);

        await model.DeleteFilterAsync();
        Assert.Empty(model.SavedFilters);
        Assert.Null(model.SelectedFilter);
        model.Close();
    }

    public void Dispose()
    {
        try
        {
            directory.Delete(true);
        }
        catch (IOException) { }
    }
}
