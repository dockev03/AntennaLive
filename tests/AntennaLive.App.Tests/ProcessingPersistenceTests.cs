using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

// Traitement par catégorie (AUD-14) et case qui atténue (CW-13) : migration 028 et dépôts.
public sealed class ProcessingPersistenceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    private async Task<StudioDatabase> OpenAsync()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        return database;
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string title, long? categoryId)
    {
        await media.SaveBatchAsync([new(0, title + ".wav", title, "Radio", null, null, null, TimeSpan.FromSeconds(8).Ticks, categoryId)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    [Fact]
    public async Task TheDefaultCategoriesReceiveTheirProfile()
    {
        var categories = new CategoryRepository(await OpenAsync());
        var all = await categories.ListAsync(default);
        var rows = await categories.ListProcessingAsync(default);
        ProcessingProfile Of(string name) => CategoryProcessing.Resolve(rows, all.Single(c => c.Name == name).Id);

        Assert.Equal(ProcessingProfile.Music, Of("Musiques"));
        Assert.Equal(ProcessingProfile.Advert, Of("Pubs"));
        Assert.Equal(ProcessingProfile.Voice, Of("Chroniques"));
        Assert.Equal(ProcessingProfile.Voice, Of("Flashs"));
        Assert.Equal(ProcessingProfile.None, Of("Jingles"));
        Assert.Equal(ProcessingProfile.None, Of("Beds"));
    }

    [Fact]
    public async Task AMediaTakesTheProfileOfItsCategoryOrOfItsParent()
    {
        var database = await OpenAsync();
        var categories = new CategoryRepository(database);
        var media = new MediaRepository(database);
        long root = await categories.AddAsync("Talk", null, null, default);
        long child = await categories.AddAsync("Interviews", root, null, default);
        long track = await AddMediaAsync(media, "Interview", child);
        long loose = await AddMediaAsync(media, "Sans catégorie", null);

        Assert.Equal(ProcessingProfile.None, await categories.ResolveMediaProcessingAsync(track, default));
        await categories.SetProcessingAsync(root, ProcessingProfile.Voice, default);
        Assert.Equal(ProcessingProfile.Voice, await categories.ResolveMediaProcessingAsync(track, default));
        await categories.SetProcessingAsync(child, ProcessingProfile.Advert, default);
        Assert.Equal(ProcessingProfile.Advert, await categories.ResolveMediaProcessingAsync(track, default));
        await categories.SetProcessingAsync(child, null, default);
        Assert.Equal(ProcessingProfile.Voice, await categories.ResolveMediaProcessingAsync(track, default));

        Assert.Equal(ProcessingProfile.None, await categories.ResolveMediaProcessingAsync(loose, default));
        Assert.Equal(ProcessingProfile.None, await categories.ResolveMediaProcessingAsync(999, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            categories.SetProcessingAsync(root, (ProcessingProfile)9, default));
    }

    [Fact]
    public async Task APadKeepsItsDuckingOptionUntilItIsCleared()
    {
        var database = await OpenAsync();
        var wall = new CartWallRepository(database);
        var page = Assert.Single(await wall.ListPagesAsync(default));
        Assert.False(await wall.SetDucksAsync(page.Id, 0, 0, true, default));

        long id = await AddMediaAsync(new MediaRepository(database), "Jingle", null);
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        Assert.False(Assert.Single(await wall.ListButtonsAsync(page.Id, default)).Ducks);
        Assert.True(await wall.SetDucksAsync(page.Id, 0, 0, true, default));
        Assert.True(Assert.Single(await wall.ListButtonsAsync(page.Id, default)).Ducks);

        Assert.True(await wall.ClearAsync(page.Id, 0, 0, default));
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        Assert.False(Assert.Single(await wall.ListButtonsAsync(page.Id, default)).Ducks);
    }

    [Fact]
    public async Task ProcessingSettingsAreSavedLoadedAndAppliedToThePlayers()
    {
        var database = await OpenAsync();
        await using var players = new AntennaLive.Audio.StudioPlayers();
        var settings = new SettingRepository(database);
        var categories = new CategoryRepository(database);
        var preferences = new ProcessingPreferences(settings, categories, players);
        Assert.True(await preferences.LoadAsync(default));
        Assert.Same(preferences, players.ProcessingSource);

        var changed = ProcessingSettings.Default with { Voice = ProcessingParameters.DefaultVoice with { Ratio = 4 } };
        await preferences.SaveAsync(changed, new DuckSettings(-9), default);

        await using var restarted = new AntennaLive.Audio.StudioPlayers();
        var reloaded = new ProcessingPreferences(settings, categories, restarted);
        Assert.True(await reloaded.LoadAsync(default));
        Assert.Equal(changed, reloaded.Processing);
        Assert.Equal(-9, restarted.Duck.DepthDb);

        long chronicle = (await categories.ListAsync(default)).Single(c => c.Name == "Chroniques").Id;
        long track = await AddMediaAsync(new MediaRepository(database), "Chronique", chronicle);
        Assert.Equal(4, (await reloaded.ResolveAsync(track, default))?.Ratio);
        await reloaded.SaveAsync(changed with { Enabled = false }, new DuckSettings(), default);
        Assert.Null(await reloaded.ResolveAsync(track, default));

        await settings.SetAsync(ProcessingPreferences.DuckKey, """{"DepthDb":-40}""", default);
        Assert.False(await new ProcessingPreferences(settings, categories, new AntennaLive.Audio.StudioPlayers()).LoadAsync(default));
    }

    [Theory]
    [InlineData("80", "2", "3000", "-20", "3", "5", "150", true)]
    [InlineData("0", "0,5", "2500,5", "-14", "1,5", "20", "300", true)]
    [InlineData("10", "0", "3000", "-20", "3", "5", "150", false)]
    [InlineData("0", "0", "3000", "-20", "3", "5,5", "150", false)]
    [InlineData("0", "x", "3000", "-20", "3", "5", "150", false)]
    public void TheDialogReadsCommaOrPointAndRejectsOutOfRangeValues(string hp, string presence, string hz,
        string threshold, string ratio, string attack, string release, bool valid) =>
        Assert.Equal(valid, ProcessingDialog.TryRead(hp, presence, hz, threshold, ratio, attack, release) is not null);

    [Fact]
    public void TheDuckDepthIsReadWithinItsBounds()
    {
        Assert.Equal(-12.5, ProcessingDialog.TryReadDuck("-12,5")?.DepthDb);
        Assert.Null(ProcessingDialog.TryReadDuck("-2"));
        Assert.Null(ProcessingDialog.TryReadDuck("abc"));
    }

    public void Dispose() => directory.Delete(true);
}
