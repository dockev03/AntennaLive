using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    [Fact]
    public async Task SettingsSurviveRestartAndRejectInvalidJson()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        const string key = "L'été";
        Assert.Null(await settings.GetAsync(key, default));
        await settings.SetAsync(key, "1", default);
        await settings.SetAsync(key, "[2]", default);
        await Assert.ThrowsAsync<SqliteException>(() => settings.SetAsync(key, "invalid", default));
        var restarted = new StudioDatabase(DatabasePath);
        await restarted.InitializeAsync(default);
        Assert.Equal("[2]", await new SettingRepository(restarted).GetAsync(key, default));
        using var connection = Open();
        Assert.Equal(1, connection.ExecuteScalar<int>("PRAGMA user_version"));
    }

    [Fact]
    public async Task CategoriesRespectParentReferences()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var categories = new CategoryRepository(database);
        var parent = await categories.AddAsync("Music", null, null, default);
        Assert.Equal(new Category(parent, null, "Music", null), await categories.GetAsync(parent, default));
        var child = await categories.AddAsync("Rock", parent, "#123456", default);
        Assert.Equal(new Category(child, parent, "Rock", "#123456"), await categories.GetAsync(child, default));
        await Assert.ThrowsAsync<SqliteException>(() => categories.AddAsync("Orphan", 999, null, default));
    }

    [Fact]
    public async Task WalReaderAndBackupSeeOnlyCommittedData()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        await settings.SetAsync("volume", "1", default);
        using var writer = Open();
        Assert.Equal("wal", writer.ExecuteScalar<string>("PRAGMA journal_mode"));
        using var transaction = writer.BeginTransaction();
        writer.Execute("UPDATE setting SET value = '2'", transaction: transaction);
        Assert.Equal("1", await settings.GetAsync("volume", default));
        var copy = Path.Combine(directory.FullName, "backup.db");
        await database.BackupAsync(copy, default);
        transaction.Commit();
        Assert.Equal("2", await settings.GetAsync("volume", default));
        await Assert.ThrowsAsync<IOException>(() => database.BackupAsync(copy, default));
        Assert.Equal("1", await new SettingRepository(new StudioDatabase(copy)).GetAsync("volume", default));
    }

    [Fact]
    public async Task FailedMigrationRollsBackSchemaAndVersion()
    {
        using var connection = Open();
        connection.Execute("CREATE TABLE category(id INTEGER)");
        await Assert.ThrowsAsync<SqliteException>(() => new StudioDatabase(DatabasePath).InitializeAsync(default));
        Assert.Equal(0, connection.ExecuteScalar<int>("PRAGMA user_version"));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT count(*) FROM sqlite_schema WHERE name='setting'"));
    }

    [Fact]
    public async Task NewerSchemaIsRejected()
    {
        using var connection = Open();
        connection.Execute("PRAGMA user_version=999");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new StudioDatabase(DatabasePath).InitializeAsync(default));
        Assert.Equal(999, connection.ExecuteScalar<int>("PRAGMA user_version"));
    }

    public void Dispose() => directory.Delete(true);
}
