using AntennaLive.Core;
using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class PersistenceTests : IDisposable
{
    internal const string DropMediaValidity = """
        DROP TABLE portal_started;
        DROP TABLE portal_marker;
        DROP TABLE portal_seen;
        ALTER TABLE media_portal DROP COLUMN strict;
        DROP TABLE rundown_portal;
        ALTER TABLE rundown_item DROP COLUMN portal_screen_id;
        ALTER TABLE rundown_item DROP COLUMN portal_state;
        ALTER TABLE rundown_item DROP COLUMN portal_line_id;
        DROP TABLE media_portal;
        DROP TABLE portal_play;
        ALTER TABLE rundown_item DROP COLUMN ad_break_position;
        ALTER TABLE rundown_item DROP COLUMN ad_break_media_id;
        ALTER TABLE rundown_item DROP COLUMN ad_break_id;
        DROP TRIGGER cart_page_remote_device;
        DROP TABLE remote_device;
        DROP TABLE incident_note;
        ALTER TABLE media DROP COLUMN beat_manual_anchor_ticks;
        ALTER TABLE media DROP COLUMN beat_manual_bpm;
        ALTER TABLE media DROP COLUMN beat_confidence;
        ALTER TABLE media DROP COLUMN beat_anchor_ticks;
        ALTER TABLE media DROP COLUMN beat_bpm;
        ALTER TABLE cart_button DROP COLUMN ducks;
        ALTER TABLE category DROP COLUMN processing;
        DROP TABLE clock_slot;
        DROP TABLE clock_template;
        DROP TABLE media_filter;
        DROP TABLE media_not_duplicate;
        DROP INDEX media_work_id;
        ALTER TABLE media DROP COLUMN work_id;
        DROP TABLE media_work;
        DROP TABLE media_cover;
        ALTER TABLE media DROP COLUMN isrc;
        ALTER TABLE media DROP COLUMN label;
        ALTER TABLE media DROP COLUMN bpm_detected;
        ALTER TABLE media DROP COLUMN bpm_manual;
        DROP TABLE media_note;
        DROP TABLE cartridge_option;
        DROP TABLE cartridge_queue;
        ALTER TABLE cart_button DROP COLUMN color;
        ALTER TABLE cart_button DROP COLUMN gain_db;
        DROP TABLE presenter;
        ALTER TABLE cart_page DROP COLUMN presenter_id;
        ALTER TABLE cart_button DROP COLUMN exclusive_group;
        ALTER TABLE cart_button DROP COLUMN lane;
        DROP TABLE onair_desk_play;
        ALTER TABLE rundown DROP COLUMN target_end_at;
        ALTER TABLE rundown_item DROP COLUMN onair_desk_endpoint;
        ALTER TABLE rundown_item DROP COLUMN onair_desk_rundown_id;
        ALTER TABLE rundown_item DROP COLUMN onair_desk_item_id;
        ALTER TABLE media DROP COLUMN valid_to;
        ALTER TABLE media DROP COLUMN valid_from;
        """;

    internal const string DropEmbeddedMetadata = DropMediaValidity + "\n" + """
        ALTER TABLE media DROP COLUMN track_number;
        ALTER TABLE media DROP COLUMN track_count;
        ALTER TABLE media DROP COLUMN disc_number;
        ALTER TABLE media DROP COLUMN disc_count;
        ALTER TABLE media DROP COLUMN album_artist;
        ALTER TABLE media DROP COLUMN composer;
        ALTER TABLE media DROP COLUMN bpm;
        ALTER TABLE media DROP COLUMN comment;
        """;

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
        Assert.Equal(38, connection.ExecuteScalar<int>("PRAGMA user_version"));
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
    public async Task MediaMigrationPreservesExistingCategoriesAndSettings()
    {
        using (var connection = Open())
        {
            using var reader = new StreamReader(typeof(StudioDatabase).Assembly.GetManifestResourceStream(
                "AntennaLive.Data.Migrations.001_Initial.sql")!);
            connection.Execute(reader.ReadToEnd());
            connection.Execute("""
                INSERT INTO category(name, color) VALUES ('Musiques', '#FFEEDD');
                INSERT INTO setting(key, value) VALUES ('audio', '42');
                PRAGMA user_version=1;
                """);
        }
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        await database.InitializeAsync(default);
        var categories = await new CategoryRepository(database).ListAsync(default);
        Assert.Equal(8, categories.Count);
        Assert.Contains(new Category(1, null, "Musiques", "#FFEEDD"), categories);
        Assert.Equal("42", await new SettingRepository(database).GetAsync("audio", default));
        Assert.Empty(await new MediaRepository(database).ListAsync(default));
    }

    [Fact]
    public async Task CategoriesValidateDepthNamesAndColorsAndPreserveMediaOnDeletion()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var categories = new CategoryRepository(database);
        var media = new MediaRepository(database);
        long parent = await categories.AddAsync("Émissions", null, "#123456", default);
        long child = await categories.AddAsync("Live", parent, "#123456", default);
        await Assert.ThrowsAsync<ArgumentException>(() => categories.AddAsync(" émissions ", null, null, default));
        await Assert.ThrowsAsync<ArgumentException>(() => categories.AddAsync("Tomorrow", child, null, default));
        await Assert.ThrowsAsync<ArgumentException>(() => categories.UpdateAsync(child, "Test", "#123Z56", default));
        await Assert.ThrowsAsync<ArgumentException>(() => categories.UpdateAsync(child, "  ", "#123456", default));
        await categories.UpdateAsync(child, " Studio ", "#332211", default);
        Assert.Equal(new Category(child, parent, "Studio", "#332211"), await categories.GetAsync(child, default));
        await Assert.ThrowsAsync<SqliteException>(() => categories.DeleteAsync(parent, default));

        var track = new MediaItem(0, "test.wav", "Test", null, null, null, null, 1234567, null);
        await media.SaveBatchAsync([track, track with { Path = "other.wav" }], default);
        var ids = (await media.ListAsync(default)).Select(m => m.Id).ToArray();
        await media.AssignAsync(ids, child, default);
        await media.SaveBatchAsync([track with { Path = "TEST.WAV", Title = "Updated" }], default);
        var updated = await media.ListAsync(default);
        Assert.Equal(2, updated.Count);
        Assert.All(updated, m => Assert.Equal(child, m.CategoryId));
        Assert.Contains(updated, m => m.Id == ids[0] && m.Title == "Updated");
        await categories.DeleteAsync(child, default);
        var remaining = await media.ListAsync(default);
        Assert.Equal(2, remaining.Count);
        Assert.All(remaining, m => Assert.Null(m.CategoryId));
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
