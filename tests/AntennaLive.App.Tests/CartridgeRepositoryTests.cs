using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartridgeRepositoryTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<(CartridgeRepository Cartridges, MediaRepository Media, StudioDatabase Database)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        return (new CartridgeRepository(database), new MediaRepository(database), database);
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string title)
    {
        await media.SaveBatchAsync([new(0, $"C:\\audio\\{title}.wav", title, "Radio", null, null, null,
            TimeSpan.FromSeconds(8).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    [Fact]
    public async Task AFreshDatabaseHasNoAssignedCartridge()
    {
        var (cartridges, _, _) = await OpenAsync();
        Assert.Empty(await cartridges.ListAsync(default));
    }

    [Fact]
    public async Task AssignReplacesTheSoundAndClearEmptiesTheCartridge()
    {
        var (cartridges, media, _) = await OpenAsync();
        long first = await AddMediaAsync(media, "Interview");
        long second = await AddMediaAsync(media, "Chronique");

        await cartridges.AssignAsync(2, first, default);
        await cartridges.AssignAsync(2, second, default);
        await cartridges.AssignAsync(5, first, default);

        var slots = await cartridges.ListAsync(default);
        Assert.Equal([2, 5], slots.Select(s => s.Slot));
        Assert.Equal("Chronique", slots[0].Title);
        Assert.Equal(TimeSpan.FromSeconds(8), slots[0].Duration);

        Assert.True(await cartridges.ClearAsync(2, default));
        Assert.False(await cartridges.ClearAsync(2, default));
        Assert.Equal([5], (await cartridges.ListAsync(default)).Select(s => s.Slot));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public async Task SlotsOutsideOneToEightAreRejected(int slot)
    {
        var (cartridges, media, _) = await OpenAsync();
        long id = await AddMediaAsync(media, "Interview");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => cartridges.AssignAsync(slot, id, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => cartridges.ClearAsync(slot, default));
    }

    [Fact]
    public async Task DeletingTheMediaEmptiesTheCartridgeWithoutError()
    {
        var (cartridges, media, _) = await OpenAsync();
        long id = await AddMediaAsync(media, "Interview");
        await cartridges.AssignAsync(1, id, default);

        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "studio.db"),
            ForeignKeys = true,
            Pooling = false
        }.ToString()))
        {
            connection.Open();
            Dapper.SqlMapper.Execute(connection, "DELETE FROM media WHERE id = @id", new { id });
        }

        Assert.Empty(await cartridges.ListAsync(default));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}
