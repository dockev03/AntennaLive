using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class LibraryViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<LibraryViewModel> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "library.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var model = new LibraryViewModel(media, new CategoryRepository(database), new MediaImporter(media));
        await model.LoadAsync();
        return model;
    }

    [Fact]
    public async Task ClassificationAndColorsFollowCategoryChangesAcrossRestarts()
    {
        var model = await OpenAsync();
        Assert.False(model.HasCategory);
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        await model.ImportCommand.ExecuteAsync(new[] { folder });
        Assert.Equal(6, model.Rows.Count);
        Assert.All(model.Rows, row => Assert.Null(row.Category.Value));

        model.Target = model.Choices.Single(c => c.Label == "Musiques");
        Assert.True(model.CanAddChild);
        var music = model.Target.Value!;
        await model.SaveCategoryAsync(null, music.Id, "Pop", "#ABCDEF");
        Assert.False(model.CanAddChild);
        var pop = model.Target!.Value!;
        await model.AssignAsync(model.Rows.Select(r => r.Track.Id).ToArray());
        await model.SaveCategoryAsync(pop.Id, null, "Rock", "#112233");
        await model.DeleteAsync(music);
        Assert.Equal(LibraryText.HasChildren, model.Status);
        model.Close();

        model = await OpenAsync();
        Assert.Equal(6, model.Rows.Count);
        Assert.All(model.Rows, row =>
        {
            Assert.Equal(pop.Id, row.Category.Value!.Id);
            Assert.Equal("#112233", row.Category.Color);
            Assert.Contains("Rock", row.Category.FullName);
            Assert.Contains("Musiques", row.Category.FullName);
        });
        await model.AssignAsync([model.Rows[0].Track.Id]);
        Assert.Single(model.Rows, r => r.Category.Value is null);
        await model.DeleteAsync(pop);
        Assert.Equal(6, model.Rows.Count);
        Assert.All(model.Rows, r => Assert.Null(r.Category.Value));
        model.Close();
    }

    [Fact]
    public async Task InvalidInputLeavesTheTargetAvailableForTheNextImport()
    {
        var model = await OpenAsync();
        await model.SaveCategoryAsync(null, null, "Local", "#CAFE00");
        await model.SaveCategoryAsync(null, null, "Local", "#00CAFE");
        Assert.Equal(LibraryText.Invalid, model.Status);
        Assert.True(model.IsReady);
        await model.ImportCommand.ExecuteAsync(new[] { Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav") });
        var row = Assert.Single(model.Rows);
        Assert.Equal("Local", row.Category.Label);
        Assert.Equal("#CAFE00", row.Category.Color);
        model.Close();
    }

    [Fact]
    public async Task SearchCombinesWordsAcrossFieldsAndKeepsTheLatestQuery()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "library.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var categories = new CategoryRepository(database);
        long root = (await categories.ListAsync(default)).Single(c => c.Name == "Musiques").Id;
        long category = await categories.AddAsync("Électro", root, "#ABCDEF", default);
        await media.SaveBatchAsync([
            new MediaItem(0, "a.wav", "Élysée", "Björk", null, 1997, null, 1, category),
            new MediaItem(0, "b.wav", "Élysée", "Autre", null, 2001, null, 1, category)
        ], default);
        var model = await OpenAsync();

        model.Search = "autre";
        var first = model.SearchTask;
        model.Search = "elysee BJORK musiques electro 1997";
        await Task.WhenAll(first, model.SearchTask);
        Assert.Equal("Björk", Assert.Single(model.Rows).Track.Artist);
        model.Search = "";
        await model.SearchTask;
        Assert.Equal(2, model.Rows.Count);
        model.Close();
    }

    [Fact]
    public async Task TagsAndDecadesCombineWithSearchAndSurviveReimport()
    {
        var path = Path.Combine(directory.FullName, "library.db");
        var database = new StudioDatabase(path);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var firstTrack = new MediaItem(0, "a.wav", "Titre A", null, null, 1989, null, 1, null);
        await media.SaveBatchAsync([
            firstTrack,
            new MediaItem(0, "b.wav", "Titre B", null, null, 1990, null, 1, null),
            new MediaItem(0, "c.wav", "Titre C", null, null, 1999, null, 1, null),
            new MediaItem(0, "d.wav", "Titre D", null, null, 2000, null, 1, null),
            new MediaItem(0, "e.wav", "Titre E", null, null, null, null, 1, null)
        ], default);

        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            connection.Execute(PersistenceTests.DropEmbeddedMetadata);
            connection.Execute("DROP TABLE media_tag; DROP TABLE tag; PRAGMA user_version=14;");
        }

        var model = await OpenAsync();
        Assert.Equal(new long?[] { 1980, 1990, 1990, 2000, null }, model.Rows.Select(row => row.Track.Decade));
        Assert.Equal(["80s", "90s", "2000s"], model.DecadeChoices.Skip(1).Select(choice => choice.Label));
        Assert.All(model.Rows, row => Assert.Empty(row.Track.Tags));

        long first = model.Rows[0].Track.Id;
        long second = model.Rows[1].Track.Id;
        var updated = await model.SaveTagsAsync(first, [" FR ", "fr", "Noël", "NOËL", " "]);
        Assert.Equal(["FR", "Noël"], updated!.Track.Tags);
        await model.SaveTagsAsync(second, ["fr", "Noël"]);
        Assert.Equal(["FR", "Noël"], model.TagChoices.Skip(1).Select(choice => choice.Name));

        model.Search = "titre noel";
        await model.SearchTask;
        Assert.Equal(2, model.Rows.Count);
        model.TagFilter = model.TagChoices.Single(choice => choice.Name == "FR");
        model.DecadeFilter = model.DecadeChoices.Single(choice => choice.Year == 1990);
        await model.SearchTask;
        Assert.Equal(second, Assert.Single(model.Rows).Track.Id);

        await media.SaveBatchAsync([firstTrack with { Year = 1995 }], default);
        await model.LoadAsync();
        Assert.Equal(["FR", "Noël"], model.Rows.Single(row => row.Track.Id == first).Track.Tags);
        Assert.Equal(2, model.Rows.Count);

        await model.SaveTagsAsync(first, []);
        Assert.Equal(second, Assert.Single(model.Rows).Track.Id);
        model.Close();

        model = await OpenAsync();
        Assert.Empty(model.Rows.Single(row => row.Track.Id == first).Track.Tags);
        Assert.Equal(["FR", "Noël"], model.Rows.Single(row => row.Track.Id == second).Track.Tags);
        model.Close();
    }

    public void Dispose() => directory.Delete(true);
}
