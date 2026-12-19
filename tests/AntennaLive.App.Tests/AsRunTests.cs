using System.Text;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class AsRunTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private static readonly DateTimeOffset Start = new(2026, 12, 18, 8, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public async Task MigrationStartsWithAnEmptyJournalAndPreservesExistingData()
    {
        string path = Path.Combine(folder.FullName, "studio.db");
        var database = new StudioDatabase(path);
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            var assembly = typeof(StudioDatabase).Assembly;
            foreach (var script in assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("AntennaLive.Data.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(11))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
                connection.Execute(reader.ReadToEnd());
            }
            connection.Execute("""
                PRAGMA user_version=11;
                INSERT INTO setting(key, value) VALUES ('keep', '42');
                """);
        }
        await database.InitializeAsync(default);
        Assert.Equal("42", await new SettingRepository(database).GetAsync("keep", default));
        var repository = new AsRunRepository(database);
        Assert.Empty(await repository.ReadAsync(Start, Start.AddDays(1), default));
        Assert.Equal(new AsRunSummary(0, null), await repository.SummarizeAsync(7, default));
    }

    [Fact]
    public async Task RetryKeepsOneEventAndSummaryCountsDistinctPassagesAcrossSources()
    {
        var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var repository = new AsRunRepository(database);
        var before = Entry("before", Start.AddTicks(-1), "Backup", 7) with
        {
            RundownId = null,
            RundownItemId = null,
            Artist = null
        };
        var first = Entry("first", Start, "DeckA", 7);
        var replay = Entry("replay", Start.AddMinutes(1), "Cartridge2", 7);
        var wall = Entry("wall", Start.AddMinutes(1), "WallA", 8);
        var after = Entry("after", Start.AddDays(1), "DeckB", 8);
        await repository.AppendAsync([before, first, replay, wall, after], default);
        await repository.AppendAsync([first with { Title = "Changed" }, replay], default);

        Assert.Equal(new[] { first, replay, wall }, await repository.ReadAsync(Start, Start.AddDays(1), default));
        Assert.Equal(before, Assert.Single(await repository.ReadAsync(Start.AddDays(-1), Start, default)));
        Assert.Equal(new AsRunSummary(3, replay.StartedUtcTicks), await repository.SummarizeAsync(7, default));
        Assert.Equal(new AsRunSummary(2, after.StartedUtcTicks), await repository.SummarizeAsync(8, default));
    }

    [Fact]
    public async Task CsvUsesUtcAndEscapesMetadataAndSpreadsheetFormulas()
    {
        string path = Path.Combine(folder.FullName, "as-run.csv");
        var entry = Entry("first", Start, "DeckA", 7) with { Title = "été, \"direct\"\nstudio", Artist = "=2+2" };
        await AsRunCsv.SaveAsync(path, [entry], default);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        string contents = await File.ReadAllTextAsync(path);
        Assert.Equal("started_utc,source,media_id,rundown_id,rundown_item_id,title,artist\r\n" +
            "2026-12-18T07:00:00.0000000+00:00,DeckA,7,2,line,\"été, \"\"direct\"\"\nstudio\",\"'=2+2\"\r\n",
            contents);
    }

    [Fact]
    public async Task ShutdownDrainsAConfirmedBackupStartIntoTheMediaHistory()
    {
        var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var repository = new AsRunRepository(database);
        await using var studio = new StudioPlayers(clock: new FixedClock());
        using var service = new AsRunService(studio, repository, NullLogger<AsRunService>.Instance);
        await service.StartAsync(default);
        var display = new PlaybackDisplay("Secours") { MediaId = 12, IsBackup = true };
        await studio[PlayerId.DeckA].PlayReplacingAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"),
            TimeSpan.Zero, display, false, default);
        studio.Read(new byte[studio.WaveFormat.BlockAlign]);
        await service.StopAsync(default);

        var entry = Assert.Single(await repository.ReadAsync(Start, Start.AddMinutes(1), default));
        Assert.Equal("Backup", entry.Source);
        Assert.Equal("Secours", entry.Title);
        Assert.Null(entry.RundownId);
        Assert.Equal(new AsRunSummary(1, Start.UtcTicks), await repository.SummarizeAsync(12, default));
    }

    [Fact]
    public async Task PersistedFirstFrameSurvivesDisconnectRestartAndLostAcknowledgment()
    {
        string path = Path.Combine(folder.FullName, "studio.db");
        var database = new StudioDatabase(path);
        await database.InitializeAsync(default);
        var journal = new AsRunRepository(database);
        var preferences = new IntegrationPreferences(new SettingRepository(database), new SecretProtector());
        var endpoint = new Uri("https://desk.studio");
        string origin = endpoint.GetLeftPart(UriPartial.Authority);
        Assert.True(await preferences.SaveAsync(false, true, origin, "test-token", default));
        var desk = new OnAirDeskSimulator { Online = false };
        using var sync = new OnAirDeskPlaySync(journal, preferences, desk, TimeProvider.System, NullLogger<OnAirDeskPlaySync>.Instance);

        await using var studio = new StudioPlayers(clock: new FixedClock());
        using var service = new AsRunService(studio, journal, NullLogger<AsRunService>.Instance);
        await service.StartAsync(default);
        string wave = Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav");
        var media = new MediaItem(1, wave, "Jingle", null, null, null, null, TimeSpan.FromSeconds(1).Ticks, null);
        var display = new PlaybackDisplay("Jingle")
        {
            MediaId = media.Id,
            RundownItemId = Guid.NewGuid(),
            OnAirDesk = new(origin, "show", "jingle")
        };
        var audio = await studio.PrepareRundownAsync(PlayerId.DeckA, media, display, default, 2);
        studio.Read(new byte[studio.WaveFormat.BlockAlign]);
        Assert.Null(await journal.NextOnAirDeskPlayAsync(origin, default));
        studio.StartRundownNow(new(null, audio, RundownTransition.Auto, ExplicitStart: true));
        studio.Read(new byte[studio.WaveFormat.BlockAlign]);
        await service.StopAsync(default);
        await sync.SynchronizeAsync(default);
        Assert.Empty(desk.Plays);

        var restarted = new AsRunRepository(new StudioDatabase(path));
        var retained = Assert.IsType<PendingOnAirDeskPlay>(await restarted.NextOnAirDeskPlayAsync(origin, default));
        Assert.Equal(Start.UtcTicks, retained.StartedUtcTicks);
        Assert.Null(await restarted.NextOnAirDeskPlayAsync("https://elsewhere.lan", default));
        desk.Online = true;
        var play = new OnAirDeskPlay(Guid.Parse(retained.EventId), "show", "jingle", Start.ToUniversalTime());
        // The server received the event, but the client did not receive the reply.
        Assert.Equal(OnAirDeskPlayResult.Accepted, await desk.SendPlayAsync(endpoint, "test-token", play, default));
        using var resumed = new OnAirDeskPlaySync(restarted, preferences, desk, TimeProvider.System, NullLogger<OnAirDeskPlaySync>.Instance);
        await resumed.SynchronizeAsync(default);
        Assert.Equal(play, Assert.Single(desk.Plays));
        Assert.Null(await restarted.NextOnAirDeskPlayAsync(origin, default));
        Assert.Single(await restarted.ReadAsync(Start, Start.AddSeconds(1), default));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => Start;
    }

    private static AsRunEntry Entry(string id, DateTimeOffset at, string source, long mediaId) =>
        new(id, at.UtcTicks, source, mediaId, 2, "line", "Title", "Artist");

    public void Dispose() => folder.Delete(recursive: true);
}
