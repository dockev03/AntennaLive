using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Library;
using AntennaLive.Tools.AzuraCast;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Synchronisation de la médiathèque AzuraCast (AZC-03, ADR-39) : un test par règle, horloge à la main, simulateur en
/// mémoire, aucun réseau.
/// </summary>
public sealed class AzuraCastLibraryTests : IAsyncLifetime
{
    private static readonly TimeSpan S = TimeSpan.FromSeconds(1);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioAir air = new();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 21, 5, 59, 0, TimeSpan.Zero)); // Un lundi.
    private readonly AzuraCastSimulator client = new();
    private StudioDatabase database = null!;
    private MediaRepository media = null!;
    private AzuraCastMediaRepository remote = null!;
    private IntegrationPreferences integrations = null!;
    private AzuraCastLibraryPreferences library = null!;

    private string Folder => Path.Combine(directory.FullName, "azuracast");

    public async Task InitializeAsync()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        media = new MediaRepository(database);
        remote = new AzuraCastMediaRepository(database);
        var settings = new SettingRepository(database);
        integrations = new IntegrationPreferences(settings, new SecretProtector());
        Assert.True(await integrations.SaveAsync(true, false, "", "",
            new AzuraCastInput("https://192.168.1.20", "radio", "cle-media", 15, 3, 45, 20), default));
        library = new AzuraCastLibraryPreferences(settings);
        Assert.True(await library.SaveAsync(new AzuraCastLibrarySettings(Folder), default));
        client.Media = [Item(1, "Musique/A - Un.wav", 35, cued: true), Item(2, "Musique/B - Deux.wav", 40)];
        client.FileContent = item => SimulatedStation.SilentWave(item.Length!.Value.TotalSeconds);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
        return Task.CompletedTask;
    }

    private static AzuraCastMediaItem Item(long id, string path, double seconds, bool cued = false) =>
        new(id, "u" + id, path, "Titre " + id, "Artiste " + id, "Album", "Pop", TimeSpan.FromSeconds(seconds),
            cued ? new AzuraCastCues(1.5 * S, 33 * S, 3 * S, 30 * S) : default);

    private AzuraCastLibrarySync Sync(IAzuraCastClient? other = null) => new(integrations, library, other ?? client, remote, media,
        new MediaImporter(media), air, time, NullLogger<AzuraCastLibrarySync>.Instance);

    private async Task<MediaItem> AddLocalAsync(string relative, double seconds, PlaybackMarkers markers = default)
    {
        string path = Path.GetFullPath(Path.Combine(Folder, relative)); // Windows : « / » en « \ », comme à l'import.
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, SimulatedStation.SilentWave(seconds));
        await new MediaImporter(media).ImportAsync([path], null, null, default);
        var item = Assert.Single(await media.FindPathsAsync([path], default));
        if (markers != default)
            Assert.True(await media.SaveMarkersAsync(item, markers, default));
        return Assert.Single(await media.FindPathsAsync([path], default));
    }

    // --- Règles sans réseau ---

    [Fact]
    public void LocalPathKeepsSubfoldersAndRefusesToLeaveTheFolder()
    {
        string root = Path.Combine(directory.FullName, "racine");
        Assert.Equal(Path.Combine(root, "Musique", "A - Un.mp3"), AzuraCastLibraryRules.LocalPath(root, "Musique/A - Un.mp3"));
        Assert.Equal(Path.Combine(root, "x.flac"), AzuraCastLibraryRules.LocalPath(root + Path.DirectorySeparatorChar, "x.flac"));
        foreach (string bad in new[] { "../x.mp3", "Musique/../../x.mp3", "C:/x.mp3", "/x.mp3", "a//b.mp3", "a/b.exe", "a/b", "a/b?.mp3",
                     "a./b.mp3", "" })
            Assert.Null(AzuraCastLibraryRules.LocalPath(root, bad));
        Assert.Null(AzuraCastLibraryRules.LocalPath("", "x.mp3"));
    }

    [Fact]
    public void CuesFillOnlyEmptyMarkersAndTheLocalEntryWins()
    {
        var remoteCues = new AzuraCastCues(1.5 * S, 33 * S, 3 * S, 30 * S);
        Assert.Equal(new PlaybackMarkers(CueIn: 1.5 * S, Segue: 30 * S, FadeOut: 30 * S, CueOut: 33 * S),
            AzuraCastLibraryRules.MergeCues(default, remoteCues, 35 * S, 35 * S));

        var local = new PlaybackMarkers(CueIn: 2 * S, IntroEnd: 10 * S);
        Assert.Equal(new PlaybackMarkers(CueIn: 2 * S, IntroEnd: 10 * S, Segue: 30 * S, FadeOut: 30 * S, CueOut: 33 * S),
            AzuraCastLibraryRules.MergeCues(local, remoteCues, 35 * S, null));
    }

    [Fact]
    public void FadeOutCountsBackFromTheEndOfTheFileWithoutCueOut()
    {
        Assert.Equal(new PlaybackMarkers(FadeOut: 32 * S),
            AzuraCastLibraryRules.MergeCues(default, new AzuraCastCues(FadeOutFromEnd: 3 * S), 35 * S, null));
    }

    [Fact]
    public void ACueThatWouldBreakTheMarkersIsSkipped()
    {
        // Cue out local à 20 s : l'enchaînement d'AzuraCast à 30 s tomberait hors de la plage lue.
        var local = new PlaybackMarkers(CueOut: 20 * S);
        Assert.Equal(new PlaybackMarkers(CueIn: 1.5 * S, FadeOut: 17 * S, CueOut: 20 * S),
            AzuraCastLibraryRules.MergeCues(local, new AzuraCastCues(1.5 * S, 33 * S, 3 * S, 30 * S), 35 * S, 35 * S));
        Assert.Equal(default, AzuraCastLibraryRules.MergeCues(default, new AzuraCastCues(CueIn: 40 * S), 35 * S, null));
    }

    [Theory]
    [InlineData(36.0, true)]
    [InlineData(36.2, false)]
    public void CuesNeedTheSameEditWithinOneSecond(double remoteSeconds, bool applied)
    {
        var merged = AzuraCastLibraryRules.MergeCues(default, new AzuraCastCues(CueIn: 1.5 * S), 35 * S, remoteSeconds * S);
        Assert.Equal(applied, merged.CueIn is not null);
    }

    [Fact]
    public void TimesAreParsedSortedAndBounded()
    {
        Assert.Equal([new TimeOnly(6, 0), new TimeOnly(18, 30)], AzuraCastLibrarySettings.ParseTimes("18:30, 6:00")!);
        Assert.Equal([], AzuraCastLibrarySettings.ParseTimes(" ")!);
        Assert.Null(AzuraCastLibrarySettings.ParseTimes("25:00"));
        Assert.Null(AzuraCastLibrarySettings.ParseTimes("06:00 06:00"));
        Assert.Null(AzuraCastLibrarySettings.ParseTimes(string.Join(",", Enumerable.Range(0, 9).Select(h => $"{h:00}:00"))));
        Assert.False(new AzuraCastLibrarySettings("", true, [DayOfWeek.Monday], []).IsValid);
        Assert.False(new AzuraCastLibrarySettings("relatif", false).IsValid);
        Assert.True(new AzuraCastLibrarySettings(Folder, true, [DayOfWeek.Monday], [new TimeOnly(6, 0)]).IsValid);
    }

    [Fact]
    public async Task SettingsSurviveARestartAndUnreadableOnesAreReported()
    {
        var settings = new AzuraCastLibrarySettings(Folder, true, [DayOfWeek.Sunday, DayOfWeek.Monday], [new TimeOnly(18, 30), new TimeOnly(6, 0)]);
        Assert.True(await library.SaveAsync(settings, default));
        var reloaded = new AzuraCastLibraryPreferences(new SettingRepository(database));
        await reloaded.LoadAsync(default);
        Assert.Equal([DayOfWeek.Sunday, DayOfWeek.Monday], reloaded.Current.DaysOrEmpty);
        Assert.Equal([new TimeOnly(6, 0), new TimeOnly(18, 30)], reloaded.Current.TimesOrEmpty);

        await new SettingRepository(database).SetAsync(AzuraCastLibraryPreferences.Key, """{"Folder":"relatif"}""", default);
        var broken = new AzuraCastLibraryPreferences(new SettingRepository(database));
        await broken.LoadAsync(default);
        Assert.True(broken.LoadFailed);
        Assert.Equal("", broken.Current.Folder);
    }

    [Fact]
    public void ASlotIsDueOnceOnItsDaysOnly()
    {
        var settings = new AzuraCastLibrarySettings(Folder, true, [DayOfWeek.Monday], [new TimeOnly(6, 0)]);
        var monday = new DateTimeOffset(2026, 12, 21, 5, 59, 0, TimeSpan.Zero);
        Assert.False(LibrarySchedule.SlotPassed(settings, monday, monday.AddSeconds(59), TimeZoneInfo.Utc));
        Assert.True(LibrarySchedule.SlotPassed(settings, monday, monday.AddMinutes(1), TimeZoneInfo.Utc));
        Assert.False(LibrarySchedule.SlotPassed(settings, monday.AddMinutes(1), monday.AddMinutes(2), TimeZoneInfo.Utc));
        Assert.False(LibrarySchedule.SlotPassed(settings, monday.AddDays(1), monday.AddDays(1).AddMinutes(2), TimeZoneInfo.Utc));
        Assert.False(LibrarySchedule.SlotPassed(settings with { Scheduled = false }, monday, monday.AddMinutes(1), TimeZoneInfo.Utc));
    }

    [Fact]
    public void AMissingLocalHourRunsAnHourLater()
    {
        var paris = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
        var settings = new AzuraCastLibrarySettings(Folder, true, [DayOfWeek.Sunday], [new TimeOnly(2, 30)]);
        var before = new DateTimeOffset(2027, 3, 28, 0, 0, 0, TimeSpan.Zero); // 01:00 à Paris, passage à l'heure d'été à 02:00.
        Assert.False(LibrarySchedule.SlotPassed(settings, before, new DateTimeOffset(2027, 3, 28, 1, 29, 0, TimeSpan.Zero), paris));
        Assert.True(LibrarySchedule.SlotPassed(settings, before, new DateTimeOffset(2027, 3, 28, 1, 30, 0, TimeSpan.Zero), paris));
    }

    [Fact]
    public void OnAirChangesOnlyOnTransitions()
    {
        int changes = 0;
        air.Changed += () => changes++;
        air.SetLive(true);
        air.SetDecksPlaying(true);
        air.SetLive(false);
        Assert.True(air.IsOnAir);
        air.SetDecksPlaying(false);
        Assert.False(air.IsOnAir);
        Assert.Equal(2, changes);
    }

    // --- Copie locale ---

    [Fact]
    public async Task SnapshotKeepsLinksAndMarksMissingTitlesRemovedWithoutDeletingThem()
    {
        var local = await AddLocalAsync("x.wav", 10);
        var rows = new[] { AzuraCastLibraryRules.ToRow(Item(1, "a.wav", 10), "radio"), AzuraCastLibraryRules.ToRow(Item(2, "b.wav", 10), "radio") };
        Assert.Equal(new AzuraCastSnapshotResult(2, 0, 0), await remote.ReplaceSnapshotAsync("radio", rows, time.GetUtcNow(), default));
        long first = (await remote.ListAsync("radio", default)).Single(row => row.UniqueId == "u1").Id;
        Assert.True(await remote.LinkAsync(first, local.Id, default));

        time.Advance(60);
        Assert.Equal(new AzuraCastSnapshotResult(0, 1, 1), await remote.ReplaceSnapshotAsync("radio", [rows[0]], time.GetUtcNow(), default));
        var stored = await remote.ListAsync("radio", default);
        Assert.Equal(local.Id, stored.Single(row => row.UniqueId == "u1").MediaId);
        Assert.True(stored.Single(row => row.UniqueId == "u2").Removed);
        Assert.Empty(await remote.ListAsync("autre", default));

        Assert.Equal(1, await remote.PurgeRemovedAsync("radio", default));
        Assert.Single(await remote.ListAsync("radio", default));
        Assert.Single(await media.ListAsync(default));
    }

    [Fact]
    public async Task ALocalTitleServesOneAzuraCastTitleAndItsDeletionDetaches()
    {
        var local = await AddLocalAsync("x.wav", 10);
        await remote.ReplaceSnapshotAsync("radio", [AzuraCastLibraryRules.ToRow(Item(1, "a.wav", 10), "radio"),
            AzuraCastLibraryRules.ToRow(Item(2, "b.wav", 10), "radio")], time.GetUtcNow(), default);
        var rows = await remote.ListAsync("radio", default);
        await remote.LinkAsync(rows[0].Id, local.Id, default);
        await remote.LinkAsync(rows[1].Id, local.Id, default);
        rows = await remote.ListAsync("radio", default);
        Assert.Equal([null, local.Id], rows.Select(row => row.MediaId));

        using (var connection = new SqliteConnection($"Data Source={Path.Combine(directory.FullName, "studio.db")};Foreign Keys=True;Pooling=False"))
            connection.Execute("DELETE FROM media");
        Assert.All(await remote.ListAsync("radio", default), row => Assert.Null(row.MediaId));
    }

    [Fact]
    public async Task UpgradingFromVersionThirteenKeepsTheLibrary()
    {
        string path = Path.Combine(directory.FullName, "ancienne.db");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            var assembly = typeof(StudioDatabase).Assembly;
            foreach (var script in assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("AntennaLive.Data.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(13))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
                connection.Execute(reader.ReadToEnd());
            }
            connection.Execute("""
                PRAGMA user_version=13;
                INSERT INTO media(path, path_key, title, duration_ticks, cue_in_ticks) VALUES ('a.wav', 'A.WAV', 'Gardé', 100, 5);
                """);
        }
        var upgraded = new StudioDatabase(path);
        await upgraded.InitializeAsync(default);
        var item = Assert.Single(await new MediaRepository(upgraded).ListAsync(default));
        Assert.Equal(("Gardé", TimeSpan.FromTicks(5)), (item.Title, item.Markers.CueIn));
        Assert.Empty(await new AzuraCastMediaRepository(upgraded).ListAsync("radio", default));
    }

    // --- Service ---

    [Fact]
    public async Task SyncReadsEveryPageLinksTheSameLocalPathAndFillsOnlyEmptyMarkers()
    {
        client.MediaPageSize = 1;
        var local = await AddLocalAsync(Path.Combine("Musique", "A - Un.wav"), 35, new PlaybackMarkers(CueIn: 2 * S));
        using var sync = Sync();

        Assert.Equal(LibrarySyncStatus.Done, await sync.SyncAsync(default));

        Assert.Equal(2, client.MediaRequests);
        Assert.Equal("cle-media", client.LastApiKey);
        Assert.Equal(new LibrarySyncReport(2, 0, 1, 1, 0, 1), sync.Snapshot.Report);
        var item = Assert.Single(await media.FindAsync([local.Id], default));
        Assert.Equal(("Titre 1", "Artiste 1", "Album", "Pop"), (item.Title, item.Artist, item.Album, item.Genre));
        Assert.Equal(new PlaybackMarkers(CueIn: 2 * S, Segue: 30 * S, FadeOut: 30 * S, CueOut: 33 * S), item.Markers);
        Assert.Equal(local.Id, (await remote.ListAsync("radio", default)).Single(row => row.UniqueId == "u1").MediaId);
    }

    [Fact]
    public async Task ATitleRemovedFromAzuraCastIsMarkedAndTheLocalTitleStays()
    {
        var local = await AddLocalAsync(Path.Combine("Musique", "B - Deux.wav"), 40);
        using var sync = Sync();
        await sync.SyncAsync(default);
        client.Media = [client.Media[0]];
        time.Advance(60);

        Assert.Equal(LibrarySyncStatus.Done, await sync.SyncAsync(default));

        Assert.Equal(1, sync.Snapshot.Report!.Removed);
        var row = (await remote.ListAsync("radio", default)).Single(row => row.UniqueId == "u2");
        Assert.True(row.Removed);
        Assert.Equal(local.Id, row.MediaId);
        Assert.Single(await media.FindAsync([local.Id], default));
    }

    [Fact]
    public async Task NothingStartsOnAirWhetherTheAntennaIsTakenOrADeckPlays()
    {
        using var sync = Sync();
        air.SetLive(true);
        Assert.Equal(LibrarySyncStatus.OnAir, await sync.SyncAsync(default));
        Assert.Equal(LibrarySyncStatus.OnAir, (await sync.ImportAsync([1], default)).Status);
        air.SetLive(false);
        air.SetDecksPlaying(true);
        Assert.Equal(LibrarySyncStatus.OnAir, await sync.SyncAsync(default));
        Assert.Equal(0, client.MediaRequests);
        Assert.Equal(0, client.Downloads);
    }

    [Fact]
    public async Task TakingTheAntennaStopsARunningSyncWithoutTouchingTheCopy()
    {
        var gated = new GatedClient(client);
        using var sync = Sync(gated);
        var running = sync.SyncAsync(default);
        await gated.Entered.Task;

        air.SetLive(true);

        Assert.Equal(LibrarySyncStatus.OnAir, await running);
        Assert.Empty(await remote.ListAsync("radio", default));
        Assert.Equal(LibrarySyncStatus.OnAir, sync.Snapshot.Status);
    }

    [Fact]
    public async Task OneOperationAtATime()
    {
        var gated = new GatedClient(client);
        using var sync = Sync(gated);
        var running = sync.SyncAsync(default);
        await gated.Entered.Task;
        Assert.Equal(LibrarySyncStatus.Busy, await sync.SyncAsync(default));
        gated.Release.SetResult();
        Assert.Equal(LibrarySyncStatus.Done, await running);
    }

    [Fact]
    public async Task APlannedSlotRunsOnceAndOneMissedOnAirRunsAfter()
    {
        Assert.True(await library.SaveAsync(new AzuraCastLibrarySettings(Folder, true, [DayOfWeek.Monday], [new TimeOnly(6, 0)]), default));
        using var sync = Sync();
        await sync.TickAsync(default);
        Assert.Equal(0, client.MediaRequests);

        time.Advance(60);
        await sync.TickAsync(default);
        Assert.Equal(1, client.MediaRequests);
        time.Advance(30);
        await sync.TickAsync(default);
        Assert.Equal(1, client.MediaRequests);

        air.SetLive(true);
        time.Advance(TimeSpan.FromDays(7).TotalSeconds);
        await sync.TickAsync(default);
        Assert.True(sync.Snapshot.Pending);
        Assert.Equal(1, client.MediaRequests);

        air.SetLive(false);
        time.Advance(30);
        await sync.TickAsync(default);
        Assert.Equal(2, client.MediaRequests);
        Assert.False(sync.Snapshot.Pending);
    }

    [Theory]
    [InlineData(AzuraCastFetchStatus.Unauthorized, (int)LibrarySyncStatus.Unauthorized)]
    [InlineData(AzuraCastFetchStatus.NotFound, (int)LibrarySyncStatus.StationNotFound)]
    [InlineData(AzuraCastFetchStatus.ServerError, (int)LibrarySyncStatus.Unreachable)]
    [InlineData(AzuraCastFetchStatus.InvalidResponse, (int)LibrarySyncStatus.Failed)]
    public async Task AnOutageKeepsThePreviousCopy(AzuraCastFetchStatus failure, int expectedStatus)
    {
        var expected = (LibrarySyncStatus)expectedStatus;
        using var sync = Sync();
        await sync.SyncAsync(default);
        client.MediaFailure = failure;
        client.Media = [];

        Assert.Equal(expected, await sync.SyncAsync(default));
        Assert.Equal(2, (await remote.ListAsync("radio", default)).Count(row => !row.Removed));
    }

    [Fact]
    public async Task WithoutAzuraCastNothingIsRequested()
    {
        Assert.True(await integrations.SaveAsync(false, false, "", "", default));
        using var sync = Sync();
        Assert.Equal(LibrarySyncStatus.NotConfigured, await sync.SyncAsync(default));
        Assert.Equal(0, client.MediaRequests);
    }

    [Fact]
    public async Task ImportDownloadsAMissingFileIntoItsSubfolderThenAppliesTagsAndCues()
    {
        using var sync = Sync();
        await sync.SyncAsync(default);
        long id = (await remote.ListAsync("radio", default)).Single(row => row.UniqueId == "u1").Id;

        var report = await sync.ImportAsync([id], default);

        Assert.Equal(new LibraryImportReport(LibrarySyncStatus.Done, 1, 1, 0), report);
        string path = Path.Combine(Folder, "Musique", "A - Un.wav");
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
        var item = Assert.Single(await media.FindPathsAsync([path], default));
        Assert.Equal("Titre 1", item.Title);
        Assert.Equal(new PlaybackMarkers(CueIn: 1.5 * S, Segue: 30 * S, FadeOut: 30 * S, CueOut: 33 * S), item.Markers);
        Assert.Equal(item.Id, (await remote.GetAsync(id, default))!.MediaId);

        Assert.Equal(new LibraryImportReport(LibrarySyncStatus.Done, 1, 0, 0), await sync.ImportAsync([id], default));
        Assert.Equal(1, client.Downloads);
    }

    [Fact]
    public async Task AFailedDownloadLeavesNoFile()
    {
        using var sync = Sync();
        await sync.SyncAsync(default);
        long id = (await remote.ListAsync("radio", default)).Single(row => row.UniqueId == "u2").Id;
        client.MediaFailure = AzuraCastFetchStatus.ServerError;

        Assert.Equal(new LibraryImportReport(LibrarySyncStatus.Done, 0, 0, 1), await sync.ImportAsync([id], default));
        Assert.Empty(Directory.GetFiles(Folder, "*", SearchOption.AllDirectories));
        Assert.Empty(await media.ListAsync(default));
    }

    [Fact]
    public async Task ARemotePathLeavingTheFolderIsNeverWritten()
    {
        client.Media = [Item(9, "../../evade.wav", 10)];
        using var sync = Sync();
        await sync.SyncAsync(default);
        long id = Assert.Single(await remote.ListAsync("radio", default)).Id;

        Assert.Equal(new LibraryImportReport(LibrarySyncStatus.Done, 0, 0, 1), await sync.ImportAsync([id], default));
        Assert.Equal(0, client.Downloads);
        Assert.False(File.Exists(Path.Combine(directory.FullName, "evade.wav")));
    }

    [Fact]
    public async Task ImportNeedsAFolder()
    {
        Assert.True(await library.SaveAsync(new AzuraCastLibrarySettings(), default));
        using var sync = Sync();
        Assert.Equal(LibrarySyncStatus.NoFolder, (await sync.ImportAsync([1], default)).Status);
    }

    [Fact]
    public async Task AttachMergeAndDetachLinkWithoutDuplicates()
    {
        using var sync = Sync();
        await sync.SyncAsync(default);
        var rows = await remote.ListAsync("radio", default);
        long first = rows.Single(row => row.UniqueId == "u1").Id, second = rows.Single(row => row.UniqueId == "u2").Id;

        string elsewhere = Path.Combine(directory.FullName, "ailleurs.wav");
        await File.WriteAllBytesAsync(elsewhere, SimulatedStation.SilentWave(35));
        Assert.Equal(LibrarySyncStatus.Done, await sync.AttachFileAsync(first, elsewhere, default));
        var attached = Assert.Single(await media.ListAsync(default));
        Assert.Equal(33 * S, attached.Markers.CueOut);

        var existing = await AddLocalAsync("autre.wav", 40);
        Assert.Equal(LibrarySyncStatus.Done, await sync.MergeAsync(second, existing.Id, default));
        Assert.Equal(2, (await media.ListAsync(default)).Count);
        Assert.Equal("Titre 2", Assert.Single(await media.FindAsync([existing.Id], default)).Title);

        Assert.Equal(LibrarySyncStatus.Done, await sync.DetachAsync(second, default));
        Assert.Null((await remote.GetAsync(second, default))!.MediaId);
        Assert.Equal(LibrarySyncStatus.Failed, await sync.MergeAsync(second, 999, default));
    }

    [Fact]
    public void ViewStatesFollowTheLinkTheRemovalAndTheLocalFile()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Path.Combine(Folder, "la.wav"), [1]);
        AzuraCastMediaRow Row(string path, long? mediaId = null, bool removed = false) =>
            AzuraCastLibraryRules.ToRow(Item(1, path, 10), "radio") with { MediaId = mediaId, Removed = removed };

        Assert.Equal(AzuraCastTrackState.Removed, AzuraCastLibraryViewModel.StateOf(Row("la.wav", 3, true), Folder));
        Assert.Equal(AzuraCastTrackState.Linked, AzuraCastLibraryViewModel.StateOf(Row("absent.wav", 3), Folder));
        Assert.Equal(AzuraCastTrackState.Found, AzuraCastLibraryViewModel.StateOf(Row("la.wav"), Folder));
        Assert.Equal(AzuraCastTrackState.Missing, AzuraCastLibraryViewModel.StateOf(Row("absent.wav"), Folder));
        Assert.Equal(AzuraCastTrackState.Missing, AzuraCastLibraryViewModel.StateOf(Row("la.wav"), ""));
        Assert.Equal(AzuraCastTrackState.Invalid, AzuraCastLibraryViewModel.StateOf(Row("../la.wav"), Folder));
    }

    // --- Envoi vers AzuraCast (AZC-10) ---

    private async Task<MediaItem> AddOwnAsync(string name, double seconds)
    {
        string path = Path.Combine(directory.FullName, "studio", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, SimulatedStation.SilentWave(seconds));
        await new MediaImporter(media).ImportAsync([path], null, null, default);
        var item = Assert.Single(await media.FindPathsAsync([path], default));
        Assert.True(await media.UpdateTagsAsync(item.Id, "Été indien", "Zoé & Cie", "Retour", "Pop", default));
        return Assert.Single(await media.FindAsync([item.Id], default));
    }

    private void UploadsKeepTheirLength() =>
        client.UploadedLength = bytes => TimeSpan.FromSeconds((bytes.Length - 44) / 8000d);

    [Theory]
    [InlineData("Zoé & Cie", "Été indien", "zoe_cie_-_ete_indien.mp3")]
    [InlineData(null, "L'œuvre (live)", "l_oeuvre_live.mp3")]
    [InlineData("", "日本", "titre_7.mp3")]
    public void TheSentNameIsOneAzuraCastKeeps(string? artist, string title, string expected) =>
        Assert.Equal(expected, AzuraCastUploadRules.FileName(artist, title, "C:/son.MP3", 7));

    [Fact]
    public void TheUploadFolderAllowsOnlyPlainNames()
    {
        Assert.True(AzuraCastUploadRules.IsFolder("antennalive/Nouveautes_2026"));
        foreach (string bad in new[] { "", "a b", "../a", "a//b", "été", "a/.", "/a" })
            Assert.False(AzuraCastUploadRules.IsFolder(bad));
        Assert.Equal("antennalive", new AzuraCastLibrarySettings().UploadFolderOrDefault);
        Assert.False(new AzuraCastLibrarySettings(UploadFolder: "a b").IsValid);
    }

    [Fact]
    public async Task ASentTrackIsCheckedRetaggedAndLinkedThenNeverSentAgain()
    {
        UploadsKeepTheirLength();
        var item = await AddOwnAsync("mon titre.wav", 30);
        using var sync = Sync();

        var report = await sync.SendAsync([item.Id], null, default);

        Assert.Equal(LibrarySyncStatus.Done, report.Status);
        Assert.Equal(AzuraCastSendState.Sent, report.Results[item.Id]);
        var upload = Assert.Single(client.Uploads);
        Assert.Equal("antennalive/zoe_cie_-_ete_indien.wav", upload.Path);
        Assert.Equal(await File.ReadAllBytesAsync(item.Path), upload.Content);
        Assert.Equal(new AzuraCastTags("Été indien", "Zoé & Cie", "Retour", "Pop"), Assert.Single(client.Tagged).Tags);
        var row = (await remote.ListAsync("radio", default)).Single(entry => entry.Path == upload.Path);
        Assert.Equal((item.Id, "Été indien"), (row.MediaId, row.Title));

        await sync.SyncAsync(default);
        Assert.Equal("Été indien", Assert.Single(await media.FindAsync([item.Id], default)).Title);
        Assert.Equal(AzuraCastSendState.AlreadyThere, (await sync.SendAsync([item.Id], null, default)).Results[item.Id]);
        Assert.Single(client.Uploads);
    }

    [Fact]
    public async Task AnExistingPathIsNeverOverwritten()
    {
        var item = await AddOwnAsync("a.wav", 30);
        client.Media = [Item(5, "antennalive/zoe_cie_-_ete_indien.wav", 90)];
        using var sync = Sync();

        Assert.Equal(AzuraCastSendState.Conflict, (await sync.SendAsync([item.Id], null, default)).Results[item.Id]);
        Assert.Empty(client.Uploads);
        Assert.Empty(client.Tagged);

        client.Media = [Item(5, "antennalive/zoe_cie_-_ete_indien.wav", 30)];
        Assert.Equal(AzuraCastSendState.Linked, (await sync.SendAsync([item.Id], null, default)).Results[item.Id]);
        Assert.Empty(client.Uploads);
    }

    [Fact]
    public async Task AFileOfTheMirrorFolderIsLinkedNotSent()
    {
        var item = await AddLocalAsync("Musique/B - Deux.wav", 40);
        using var sync = Sync();

        Assert.Equal(AzuraCastSendState.Linked, (await sync.SendAsync([item.Id], null, default)).Results[item.Id]);
        Assert.Empty(client.Uploads);
    }

    [Fact]
    public async Task FailuresAreReportedPerTrackAndAServerOutageStopsTheBatch()
    {
        var first = await AddOwnAsync("a.wav", 20);
        var second = await AddLocalAsync("ailleurs/x.wav", 25);
        using var sync = Sync();

        client.UploadFailure = AzuraCastUploadStatus.ServerError;
        var report = await sync.SendAsync([first.Id, second.Id], null, default);
        Assert.Equal(LibrarySyncStatus.Unreachable, report.Status);
        Assert.Equal((AzuraCastSendState.Failed, AzuraCastSendState.NotSent), (report.Results[first.Id], report.Results[second.Id]));

        client.UploadFailure = AzuraCastUploadStatus.Rejected;
        report = await sync.SendAsync([first.Id, second.Id], null, default);
        Assert.Equal(LibrarySyncStatus.Done, report.Status);
        Assert.All(report.Results.Values, state => Assert.Equal(AzuraCastSendState.Rejected, state));

        client.UploadFailure = AzuraCastUploadStatus.Ok;
        client.TagsFailure = AzuraCastFetchStatus.ServerError;
        Assert.Equal(AzuraCastSendState.TagsFailed, (await sync.SendAsync([first.Id], null, default)).Results[first.Id]);
        Assert.Null((await remote.ListAsync("radio", default)).Single(row => row.Path.StartsWith("antennalive/")).MediaId);
    }

    [Fact]
    public async Task ADurationThatDiffersIsNotConfirmed()
    {
        client.UploadedLength = _ => TimeSpan.FromSeconds(3);
        var item = await AddOwnAsync("a.wav", 20);
        using var sync = Sync();

        Assert.Equal(AzuraCastSendState.Unverified, (await sync.SendAsync([item.Id], null, default)).Results[item.Id]);
        Assert.Empty(client.Tagged);
    }

    [Fact]
    public async Task NothingIsSentOnAirAndAStartingTrackStopsTheBatch()
    {
        var item = await AddOwnAsync("a.wav", 20);
        air.SetLive(true);
        using (var sync = Sync())
        {
            Assert.Equal(LibrarySyncStatus.OnAir, (await sync.SendAsync([item.Id], null, default)).Status);
            Assert.Equal(0, client.MediaRequests);
        }
        air.SetLive(false);

        var gated = new GatedClient(client);
        using var waiting = Sync(gated);
        var sending = waiting.SendAsync([item.Id], null, default);
        await gated.Entered.Task;
        air.SetLive(true);
        var report = await sending;
        Assert.Equal((LibrarySyncStatus.OnAir, AzuraCastSendState.NotSent), (report.Status, report.Results[item.Id]));
        Assert.Empty(client.Uploads);
    }

    /// <summary>Client qui retient la lecture de la liste jusqu'à son annulation ou sa libération.</summary>
    private sealed class GatedClient(AzuraCastSimulator inner) : IAzuraCastClient
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AzuraCastMediaPage> GetMediaPageAsync(Uri endpoint, string station, string? apiKey, int page,
            CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return await inner.GetMediaPageAsync(endpoint, station, apiKey, page, cancellationToken);
        }

        public Task<AzuraCastFetchStatus> DownloadMediaAsync(Uri endpoint, string station, string? apiKey, long remoteId,
            Stream destination, long maxBytes, CancellationToken cancellationToken) =>
            inner.DownloadMediaAsync(endpoint, station, apiKey, remoteId, destination, maxBytes, cancellationToken);

        public Task<AzuraCastUploadStatus> UploadChunkAsync(Uri endpoint, string station, string apiKey, AzuraCastUploadChunk chunk,
            CancellationToken cancellationToken) => inner.UploadChunkAsync(endpoint, station, apiKey, chunk, cancellationToken);

        public Task<AzuraCastFetchStatus> UpdateMediaTagsAsync(Uri endpoint, string station, string apiKey, long remoteId,
            AzuraCastTags tags, CancellationToken cancellationToken) =>
            inner.UpdateMediaTagsAsync(endpoint, station, apiKey, remoteId, tags, cancellationToken);

        public Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey, CancellationToken cancellationToken) =>
            inner.GetNowPlayingAsync(endpoint, station, apiKey, cancellationToken);

        public Task<AzuraCastSchedule> GetScheduleAsync(Uri endpoint, string station, string? apiKey, CancellationToken cancellationToken) =>
            inner.GetScheduleAsync(endpoint, station, apiKey, cancellationToken);

        public Task<AzuraCastFetchStatus> UpdateMetadataAsync(Uri endpoint, string station, string apiKey, LiveMetadata metadata,
            CancellationToken cancellationToken) => inner.UpdateMetadataAsync(endpoint, station, apiKey, metadata, cancellationToken);
    }
}
