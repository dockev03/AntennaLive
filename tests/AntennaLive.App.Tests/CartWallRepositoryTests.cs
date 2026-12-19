using AntennaLive.Core;
using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartWallRepositoryTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    private async Task<(StudioDatabase Database, CartWallRepository Wall, MediaRepository Media)> OpenAsync()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        return (database, new CartWallRepository(database), new MediaRepository(database));
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string path, string title, long? categoryId = null)
    {
        await media.SaveBatchAsync([new(0, path, title, "Radio", null, null, null, TimeSpan.FromSeconds(8).Ticks, categoryId)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    [Fact]
    public async Task MigrationCreatesOneDefaultPageWithTheDefaultGrid()
    {
        var (_, wall, _) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        Assert.Equal("Jingles", page.Name);
        Assert.Equal(CartGridLayout.DefaultColumns, page.Columns);
        Assert.Equal(CartGridLayout.DefaultRows, page.Rows);
    }

    [Fact]
    public async Task PagesAreAddedRenamedResizedAndDeletedInOrder()
    {
        var (_, wall, _) = await OpenAsync();
        var beds = await wall.AddPageAsync("  Beds  ", default);
        var effects = await wall.AddPageAsync("Effets", default);
        Assert.Equal("Beds", beds.Name);
        Assert.Equal(new[] { "Jingles", "Beds", "Effets" }, (await wall.ListPagesAsync(default)).Select(p => p.Name).ToArray());

        Assert.True(await wall.RenamePageAsync(beds.Id, "Ambiances", default));
        Assert.True(await wall.ResizePageAsync(effects.Id, 4, 3, default));
        var pages = await wall.ListPagesAsync(default);
        Assert.Equal("Ambiances", pages[1].Name);
        Assert.Equal((4, 3), (pages[2].Columns, pages[2].Rows));

        Assert.True(await wall.DeletePageAsync(beds.Id, default));
        Assert.Equal(new[] { "Jingles", "Effets" }, (await wall.ListPagesAsync(default)).Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task InvalidNamesAndGridsAreRejectedAndTheLastPageStays()
    {
        var (_, wall, _) = await OpenAsync();
        var only = Assert.Single(await wall.ListPagesAsync(default));
        await Assert.ThrowsAsync<ArgumentException>(() => wall.AddPageAsync("   ", default));
        await Assert.ThrowsAsync<ArgumentException>(() => wall.AddPageAsync(new string('x', CartWallRepository.MaxNameLength + 1), default));
        await Assert.ThrowsAsync<ArgumentException>(() => wall.RenamePageAsync(only.Id, "", default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.ResizePageAsync(only.Id, 0, 4, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.ResizePageAsync(only.Id, 6, 9, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => wall.DeletePageAsync(only.Id, default));
        Assert.Single(await wall.ListPagesAsync(default));
    }

    [Fact]
    public async Task AssignmentsReplaceAndCarryTitleDurationAndCategoryColor()
    {
        var (database, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        var jingles = (await new CategoryRepository(database).ListAsync(default)).Single(c => c.Name == "Jingles");
        long first = await AddMediaAsync(media, "a.wav", "Premier", jingles.Id);
        long second = await AddMediaAsync(media, "b.wav", "Second");

        await wall.AssignAsync(page.Id, 1, 2, first, default);
        var slot = Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        Assert.Equal((1, 2, first, "Premier"), (slot.Row, slot.Column, slot.MediaId, slot.Title));
        Assert.Equal(TimeSpan.FromSeconds(8), slot.Duration);
        Assert.Equal(jingles.Color, slot.CategoryColor);

        await wall.AssignAsync(page.Id, 1, 2, second, default);
        slot = Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        Assert.Equal("Second", slot.Title);
    }

    [Fact]
    public async Task AssignmentRejectsCellsOutsideTheGridAndUnknownMedia()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        long id = await AddMediaAsync(media, "a.wav", "Premier");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.AssignAsync(page.Id, 4, 0, id, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.AssignAsync(page.Id, 0, 6, id, default));
        await Assert.ThrowsAsync<ArgumentException>(() => wall.AssignAsync(999, 0, 0, id, default));
        await Assert.ThrowsAsync<SqliteException>(() => wall.AssignAsync(page.Id, 0, 0, 999, default));
        Assert.Empty(await wall.ListButtonsAsync(page.Id, default));
    }

    [Fact]
    public async Task ShrinkingTheGridKeepsHiddenAssignments()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        await wall.AssignAsync(page.Id, 3, 5, await AddMediaAsync(media, "a.wav", "Premier"), default);

        await wall.ResizePageAsync(page.Id, 2, 2, default);
        Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            wall.AssignAsync(page.Id, 3, 5, 1, default));

        await wall.ResizePageAsync(page.Id, 6, 4, default);
        var slot = Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        Assert.Equal((3, 5), (slot.Row, slot.Column));
    }

    [Fact]
    public async Task DeletingAPageOrAMediaClearsItsButtons()
    {
        var (_, wall, media) = await OpenAsync();
        var home = Assert.Single(await wall.ListPagesAsync(default));
        var other = await wall.AddPageAsync("Autre", default);
        long id = await AddMediaAsync(media, "a.wav", "Premier");
        await wall.AssignAsync(home.Id, 0, 0, id, default);
        await wall.AssignAsync(other.Id, 0, 0, id, default);

        await wall.DeletePageAsync(other.Id, default);
        Assert.Single(await wall.ListButtonsAsync(home.Id, default));

        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true,
            Pooling = false
        }.ToString()))
        {
            connection.Open();
            connection.Execute("DELETE FROM media WHERE id = @id", new { id });
        }
        Assert.Empty(await wall.ListButtonsAsync(home.Id, default));
    }

    [Fact]
    public async Task ButtonsDefaultToOneShotAndTheModeIsStoredPerCell()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        long id = await AddMediaAsync(media, "a.wav", "Premier");
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        await wall.AssignAsync(page.Id, 0, 1, id, default);
        Assert.All(await wall.ListButtonsAsync(page.Id, default), slot => Assert.Equal(CartButtonMode.OneShot, slot.Mode));

        Assert.True(await wall.SetModeAsync(page.Id, 0, 1, CartButtonMode.Loop, default));
        var slots = await wall.ListButtonsAsync(page.Id, default);
        Assert.Equal(CartButtonMode.OneShot, slots[0].Mode);
        Assert.Equal(CartButtonMode.Loop, slots[1].Mode);
    }

    [Fact]
    public async Task ReassigningACellKeepsItsMode()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        long first = await AddMediaAsync(media, "a.wav", "Premier");
        long second = await AddMediaAsync(media, "b.wav", "Second");
        await wall.AssignAsync(page.Id, 0, 0, first, default);
        await wall.SetModeAsync(page.Id, 0, 0, CartButtonMode.Toggle, default);

        await wall.AssignAsync(page.Id, 0, 0, second, default);
        var slot = Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        Assert.Equal(("Second", CartButtonMode.Toggle), (slot.Title, slot.Mode));
    }

    [Fact]
    public async Task ModeRejectsUnknownValuesAndEmptyCells()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        Assert.False(await wall.SetModeAsync(page.Id, 0, 0, CartButtonMode.Loop, default));
        await wall.AssignAsync(page.Id, 0, 0, await AddMediaAsync(media, "a.wav", "Premier"), default);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            wall.SetModeAsync(page.Id, 0, 0, (CartButtonMode)9, default));
    }

    [Fact]
    public async Task ClearingRemovesTheAssignmentAndItsMode()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        long id = await AddMediaAsync(media, "a.wav", "Premier");
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        await wall.SetModeAsync(page.Id, 0, 0, CartButtonMode.Loop, default);

        Assert.True(await wall.ClearAsync(page.Id, 0, 0, default));
        Assert.False(await wall.ClearAsync(page.Id, 0, 0, default));
        Assert.Empty(await wall.ListButtonsAsync(page.Id, default));
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        Assert.Equal(CartButtonMode.OneShot, Assert.Single(await wall.ListButtonsAsync(page.Id, default)).Mode);
    }

    [Fact]
    public async Task CellsStartOnLaneAWithoutAGroupAndKeepLaneAndGroupWhenTheSoundChanges()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        long first = await AddMediaAsync(media, "a.wav", "Premier");
        long second = await AddMediaAsync(media, "b.wav", "Second");
        await wall.AssignAsync(page.Id, 0, 0, first, default);
        await wall.AssignAsync(page.Id, 0, 1, first, default);
        Assert.All(await wall.ListButtonsAsync(page.Id, default),
            slot => Assert.Equal((CartLane.A, CartExclusiveGroup.None), (slot.Lane, slot.ExclusiveGroup)));

        Assert.True(await wall.SetLaneAsync(page.Id, 0, 1, CartLane.D, default));
        Assert.True(await wall.SetExclusiveGroupAsync(page.Id, 0, 1, CartExclusiveGroup.Max, default));
        await wall.AssignAsync(page.Id, 0, 1, second, default);
        var slots = await wall.ListButtonsAsync(page.Id, default);
        Assert.Equal((CartLane.A, 0), (slots[0].Lane, slots[0].ExclusiveGroup));
        Assert.Equal(("Second", CartLane.D, 8), (slots[1].Title, slots[1].Lane, slots[1].ExclusiveGroup));
    }

    [Fact]
    public async Task LaneAndGroupRejectUnknownValuesAndEmptyCellsAndAreClearedWithTheCell()
    {
        var (_, wall, media) = await OpenAsync();
        var page = Assert.Single(await wall.ListPagesAsync(default));
        Assert.False(await wall.SetLaneAsync(page.Id, 0, 0, CartLane.B, default));
        Assert.False(await wall.SetExclusiveGroupAsync(page.Id, 0, 0, 1, default));
        long id = await AddMediaAsync(media, "a.wav", "Premier");
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.SetLaneAsync(page.Id, 0, 0, (CartLane)4, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.SetExclusiveGroupAsync(page.Id, 0, 0, 9, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => wall.SetExclusiveGroupAsync(page.Id, 0, 0, -1, default));

        await wall.SetLaneAsync(page.Id, 0, 0, CartLane.C, default);
        await wall.SetExclusiveGroupAsync(page.Id, 0, 0, 2, default);
        await wall.ClearAsync(page.Id, 0, 0, default);
        await wall.AssignAsync(page.Id, 0, 0, id, default);
        var slot = Assert.Single(await wall.ListButtonsAsync(page.Id, default));
        Assert.Equal((CartLane.A, 0), (slot.Lane, slot.ExclusiveGroup));
    }

    [Fact]
    public async Task UpgradingFromVersionEighteenKeepsTheCellsOnLaneAWithoutAGroup()
    {
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            var assembly = typeof(StudioDatabase).Assembly;
            foreach (var script in assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("AntennaLive.Data.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(18))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
                connection.Execute(reader.ReadToEnd());
            }
            connection.Execute("""
                PRAGMA user_version=18;
                INSERT INTO media(path, path_key, title, duration_ticks) VALUES ('a.wav', 'A.WAV', 'Gardé', 10);
                INSERT INTO cart_button(page_id, grid_row, grid_column, media_id, button_mode) VALUES (1, 2, 3, 1, 1);
                """);
        }
        var (_, wall, _) = await OpenAsync();
        var slot = Assert.Single(await wall.ListButtonsAsync(1, default));
        Assert.Equal(("Gardé", CartButtonMode.Loop, CartLane.A, 0), (slot.Title, slot.Mode, slot.Lane, slot.ExclusiveGroup));
    }

    public void Dispose() => directory.Delete(true);
}
