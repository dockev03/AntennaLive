using AntennaLive.Core;
using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Conducteurs en base (CON-16, migration 008) et heures fixes (CON-14, migration 009).</summary>
public sealed class RundownRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Started = new(2026, 12, 17, 9, 0, 3, 250, TimeSpan.FromHours(1));

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly ManualTime time = new();

    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    private async Task<(RundownRepository Rundowns, MediaRepository Media)> OpenAsync()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        return (new RundownRepository(database, time), new MediaRepository(database));
    }

    private SqliteConnection Connect()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string title)
    {
        await media.SaveBatchAsync([new(0, $"C:\\audio\\{title}.wav", title, "Radio", null, null, null,
            TimeSpan.FromSeconds(8).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    private static RundownItem Item(RundownItemKind kind, string title, long? mediaId = null, double seconds = 0,
        DateTimeOffset? started = null) => new(Guid.NewGuid(), kind, mediaId, title, null, TimeSpan.FromSeconds(seconds),
            RundownTransition.Cut, started);

    /// <summary>Écrans du portail (POR-04, migration 032) : gardés avec le conducteur, connus de tous, jamais copiés.</summary>
    [Fact]
    public async Task AdBreaksAreKeptButNeverDuplicated()
    {
        var (rundowns, _) = await OpenAsync();
        var rundown = await rundowns.AddAsync("Matinale", null, default);
        var played = new AdBreakOrigin(Guid.NewGuid(), Guid.NewGuid(), 0);
        var waiting = new AdBreakOrigin(Guid.NewGuid(), Guid.NewGuid(), 2);
        RundownItem[] items =
        [
            Item(RundownItemKind.Track, "Spot", null, 30, Started) with { AdBreak = played },
            Item(RundownItemKind.Note, "Texte"),
            Item(RundownItemKind.Track, "Spot", null, 30) with { AdBreak = waiting }
        ];
        Assert.True(await rundowns.SaveItemsAsync(rundown.Id, items, default));

        Assert.Equal(items, await rundowns.ListItemsAsync(rundown.Id, default));
        Assert.Equal([played.ItemId], await rundowns.ListStartedAdBreaksAsync(default));
        var copy = await rundowns.DuplicateAsync(rundown.Id, "Copie", null, default);
        Assert.Equal(["Texte"], (await rundowns.ListItemsAsync(copy!.Id, default)).Select(item => item.Title));
    }

    [Fact]
    public async Task ItemsKeepTheirOrderIdentifierAndContent()
    {
        var (rundowns, media) = await OpenAsync();
        long id = await AddMediaAsync(media, "Titre");
        var rundown = await rundowns.AddAsync("  Matinale ", new DateOnly(2026, 12, 18), default);
        Assert.Equal(("Matinale", new DateOnly(2026, 12, 18), 0), (rundown.Name, rundown.AirDate, rundown.Items));

        RundownItem[] items =
        [
            Item(RundownItemKind.Track, "Titre", id, 8, Started), Item(RundownItemKind.Microphone, "Lancement météo", null, 90),
            Item(RundownItemKind.Stop, ""), Item(RundownItemKind.Note, "Dire l’été"), Item(RundownItemKind.Comment, "Rappeler l'invité")
        ];
        Assert.True(await rundowns.SaveItemsAsync(rundown.Id, items, default));
        Assert.Equal(items, await rundowns.ListItemsAsync(rundown.Id, default));

        // Réordonner et retirer : les lignes restantes gardent leur identifiant.
        RundownItem[] edited = [items[3], items[0], items[1]];
        Assert.True(await rundowns.SaveItemsAsync(rundown.Id, edited, default));
        Assert.Equal(edited, await rundowns.ListItemsAsync(rundown.Id, default));
        Assert.Equal(3, (await rundowns.GetAsync(rundown.Id, default))!.Items);
    }

    [Fact]
    public async Task ARemovedMediaLeavesAReadableLine()
    {
        var (rundowns, media) = await OpenAsync();
        long id = await AddMediaAsync(media, "Titre");
        var rundown = await rundowns.AddAsync("Test", null, default);
        var item = Item(RundownItemKind.Track, "Titre", id, 8);
        await rundowns.SaveItemsAsync(rundown.Id, [item], default);
        using (var connection = Connect())
            connection.Execute("DELETE FROM media");
        Assert.Equal([item with { MediaId = null }], await rundowns.ListItemsAsync(rundown.Id, default));
        // Enregistrer encore avec l'ancien identifiant ne fait pas échouer tout le conducteur.
        Assert.True(await rundowns.SaveItemsAsync(rundown.Id, [item], default));
        Assert.Null((await rundowns.ListItemsAsync(rundown.Id, default)).Single().MediaId);
    }

    [Fact]
    public async Task ACopyIsIndependentAndEntirelyToPlay()
    {
        var (rundowns, _) = await OpenAsync();
        var source = await rundowns.AddAsync("Lundi", new DateOnly(2026, 12, 14), default);
        var played = Item(RundownItemKind.Note, "Bonjour", started: Started);
        await rundowns.SaveItemsAsync(source.Id, [played], default);

        var copy = await rundowns.DuplicateAsync(source.Id, "Mardi", new DateOnly(2026, 12, 15), default);
        Assert.Equal(("Mardi", 1), (copy!.Name, copy.Items));
        var item = (await rundowns.ListItemsAsync(copy.Id, default)).Single();
        Assert.Equal(played with { Id = item.Id, StartedAt = null }, item);
        Assert.NotEqual(played.Id, item.Id);

        await rundowns.SaveItemsAsync(copy.Id, [], default);
        Assert.Equal([played], await rundowns.ListItemsAsync(source.Id, default));
        Assert.Null(await rundowns.DuplicateAsync(999, "Rien", null, default));
    }

    [Fact]
    public async Task ListsTheMostRecentDateFirstAndUndatedLast()
    {
        var (rundowns, _) = await OpenAsync();
        await rundowns.AddAsync("Sans date", null, default);
        await rundowns.AddAsync("Ancien", new DateOnly(2026, 1, 2), default);
        await rundowns.AddAsync("Récent", new DateOnly(2026, 12, 20), default);
        Assert.Equal(["Récent", "Ancien", "Sans date"], (await rundowns.ListAsync(default)).Select(info => info.Name));
    }

    [Fact]
    public async Task RenamingDatingAndDeletingReportAMissingRundown()
    {
        var (rundowns, _) = await OpenAsync();
        var rundown = await rundowns.AddAsync("Avant", null, default);
        time.Advance(60);
        Assert.True(await rundowns.UpdateAsync(rundown.Id, "Après", new DateOnly(2026, 12, 31), default));
        var renamed = await rundowns.GetAsync(rundown.Id, default);
        Assert.Equal(("Après", new DateOnly(2026, 12, 31)), (renamed!.Name, renamed.AirDate));
        Assert.Equal(TimeSpan.FromSeconds(60), renamed.ModifiedAt - rundown.ModifiedAt);

        await rundowns.SaveItemsAsync(rundown.Id, [Item(RundownItemKind.Stop, "")], default);
        Assert.True(await rundowns.DeleteAsync(rundown.Id, default));
        Assert.Empty(await rundowns.ListItemsAsync(rundown.Id, default));
        Assert.False(await rundowns.DeleteAsync(rundown.Id, default));
        Assert.False(await rundowns.UpdateAsync(rundown.Id, "X", null, default));
        Assert.False(await rundowns.SaveItemsAsync(rundown.Id, [Item(RundownItemKind.Stop, "")], default));
    }

    [Fact]
    public async Task InvalidNamesAreRejected()
    {
        var (rundowns, _) = await OpenAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => rundowns.AddAsync("  ", null, default));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            rundowns.AddAsync(new string('x', RundownRepository.MaxNameLength + 1), null, default));
        Assert.Empty(await rundowns.ListAsync(default));
    }

    [Fact]
    public async Task AFailedSaveKeepsThePreviousLines()
    {
        var (rundowns, _) = await OpenAsync();
        var rundown = await rundowns.AddAsync("Test", null, default);
        var kept = Item(RundownItemKind.Note, "Conservée");
        await rundowns.SaveItemsAsync(rundown.Id, [kept], default);
        var twice = Item(RundownItemKind.Stop, "");
        await Assert.ThrowsAsync<SqliteException>(() => rundowns.SaveItemsAsync(rundown.Id, [twice, twice], default));
        Assert.Equal([kept], await rundowns.ListItemsAsync(rundown.Id, default));
    }

    [Fact]
    public async Task UpgradingFromVersionSevenKeepsTheLibrary()
    {
        await OpenAsync();
        using (var connection = Connect())
        {
            connection.Execute(PersistenceTests.DropEmbeddedMetadata);
            connection.Execute("""
                DROP TABLE media_tag; DROP TABLE tag;
                DROP TABLE azuracast_media;
                ALTER TABLE media DROP COLUMN peak_dbfs; ALTER TABLE media DROP COLUMN intro_loop;
                DROP TABLE as_run; DROP TABLE rundown_item; DROP TABLE rundown; PRAGMA user_version=7;
                INSERT INTO media(path, path_key, title, duration_ticks) VALUES ('a.wav', 'A.WAV', 'Gardé', 10);
                """);
        }
        var (rundowns, media) = await OpenAsync();
        Assert.Equal("Gardé", (await media.ListAsync(default)).Single().Title);
        Assert.Empty(await rundowns.ListAsync(default));
    }

    [Fact]
    public async Task FixedTimesSurviveSavingAndCopying()
    {
        var (rundowns, _) = await OpenAsync();
        var rundown = await rundowns.AddAsync("Test", null, default);
        RundownItem[] items =
        [
            Item(RundownItemKind.Track, "Flash") with { Fixed = new(new TimeOnly(18, 0), FixedTimeMode.Hard) },
            Item(RundownItemKind.Track, "Pub") with { Fixed = new(new TimeOnly(0, 0, 30), FixedTimeMode.Soft) },
            Item(RundownItemKind.Track, "Titre")
        ];
        Assert.True(await rundowns.SaveItemsAsync(rundown.Id, items, default));
        Assert.Equal(items, await rundowns.ListItemsAsync(rundown.Id, default));
        var copy = await rundowns.DuplicateAsync(rundown.Id, "Copie", null, default);
        Assert.Equal(items.Select(item => item.Fixed), (await rundowns.ListItemsAsync(copy!.Id, default)).Select(item => item.Fixed));
    }

    [Fact]
    public async Task UpgradingFromVersionEightKeepsTheLinesWithoutAFixedTime()
    {
        var (rundowns, _) = await OpenAsync();
        var rundown = await rundowns.AddAsync("Avant", null, default);
        var item = Item(RundownItemKind.Track, "Titre", seconds: 8);
        await rundowns.SaveItemsAsync(rundown.Id, [item], default);
        using (var connection = Connect())
        {
            connection.Execute(PersistenceTests.DropEmbeddedMetadata);
            connection.Execute("""
                DROP TABLE media_tag; DROP TABLE tag;
                DROP TABLE azuracast_media;
                ALTER TABLE rundown_item DROP COLUMN fixed_mode;
                ALTER TABLE rundown_item DROP COLUMN fixed_time;
                ALTER TABLE rundown_item DROP COLUMN source_path;
                ALTER TABLE media DROP COLUMN peak_dbfs;
                ALTER TABLE media DROP COLUMN intro_loop;
                DROP TABLE as_run;
                PRAGMA user_version=8;
                """);
        }
        (rundowns, _) = await OpenAsync();
        Assert.Equal([item], await rundowns.ListItemsAsync(rundown.Id, default));
        using var check = Connect();
        Assert.Throws<SqliteException>(() => check.Execute("UPDATE rundown_item SET fixed_time = '25:00:00', fixed_mode = 0"));
        Assert.Throws<SqliteException>(() => check.Execute("UPDATE rundown_item SET fixed_time = '18:00:00'"));
    }

    [Fact]
    public async Task FindReturnsOnlyTheRequestedMedia()
    {
        var (_, media) = await OpenAsync();
        long first = await AddMediaAsync(media, "Un");
        await AddMediaAsync(media, "Deux");
        Assert.Equal(["Un"], (await media.FindAsync([first, 999], default)).Select(item => item.Title));
        Assert.Empty(await media.FindAsync([], default));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}
