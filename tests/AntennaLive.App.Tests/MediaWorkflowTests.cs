using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class MediaWorkflowTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(root.FullName, "studio.db");
    private static string Wave => Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav");

    [Fact]
    public async Task ValidityMigrationPreservesMediaAndReimportPreservesDates()
    {
        var database = new StudioDatabase(DatabasePath);
        var media = new MediaRepository(database);
        await database.InitializeAsync(default);
        string file = CopyWave(root.FullName, "spot.wav");
        var importer = new MediaImporter(media);
        await importer.ImportAsync([file], null, null, default);
        var original = Assert.Single(await media.ListAsync(default));
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
            connection.Execute(PersistenceTests.DropMediaValidity + "\nPRAGMA user_version=16;");

        await database.InitializeAsync(default);
        Assert.Equal(default, Assert.Single(await media.ListAsync(default)).Validity);
        var period = new MediaValidity(new(2026, 12, 19), new(2026, 12, 20));
        await media.SaveValidityAsync(original.Id, period, default);
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await media.SaveValidityAsync(original.Id, new(period.To, period.From), default));
        await importer.ImportAsync([file], null, null, default);
        Assert.Equal(period, Assert.Single(await new MediaRepository(new StudioDatabase(DatabasePath)).ListAsync(default)).Validity);
        Assert.Equal(period, (await media.ListValidityAsync(default))[original.Id]);

        await media.SaveValidityAsync(original.Id, default, default);
        Assert.Empty(await media.ListValidityAsync(default));
    }

    [Fact]
    public async Task ExplorerResolvesFilesInOrderAndKeepsExistingMedia()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var categories = new CategoryRepository(database);
        var category = (await categories.ListAsync(default)).First();
        var media = new MediaRepository(database);
        var importer = new MediaImporter(media);
        var explorer = new ExplorerMediaDrop(media, importer);
        string first = CopyWave(root.FullName, "new.wav");
        string second = CopyWave(root.FullName, "known.wav");
        string broken = Path.Combine(root.FullName, "broken.wav");
        File.WriteAllText(broken, "broken");
        string directory = root.CreateSubdirectory("directory.wav").FullName;
        CopyWave(directory, "nested.wav");
        await importer.ImportAsync([second], category.Id, null, default);
        var known = Assert.Single(await media.ListAsync(default));
        await media.SaveValidityAsync(known.Id, new(null, new(2026, 12, 31)), default);
        var result = await explorer.ResolveAsync([first, broken, directory, second, first.ToUpperInvariant()], default);
        Assert.Equal([first, second], result.Select(item => item.Path));
        Assert.Equal(known.Id, result[1].Id);
        Assert.Equal(category.Id, result[1].CategoryId);
        Assert.Equal(new DateOnly(2026, 12, 31), result[1].Validity.To);
        Assert.Equal(2, (await media.ListAsync(default)).Count);
        Assert.Equal(0, await media.AddNewBatchAsync([known with { Title = "Concurrent" }], default));
        Assert.Equal(known.Title, Assert.Single(await media.FindAsync([known.Id], default)).Title);
    }

    [Fact]
    public async Task WatchedFoldersRecoverImportStableCopiesAndKeepMediaAfterRemoval()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var categories = new CategoryRepository(database);
        var category = (await categories.ListAsync(default)).First();
        var media = new MediaRepository(database);
        var time = new ManualTime();
        var importer = new MediaImporter(media);
        var folders = new WatchedFolderService(settings, categories, media, importer, time);
        string watched = Path.Combine(root.FullName, "Ads");
        await folders.AddAsync(watched, category.Id, default);
        var restarted = new WatchedFolderService(settings, categories, media, importer, time);
        await restarted.LoadAsync(default);
        Assert.Equal(new WatchedFolder(watched, category.Id), Assert.Single(restarted.Folders));

        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var run = Task.Run(() => restarted.RunAsync(lifetime.Token), lifetime.Token);
        try
        {
            await UntilAsync(() => restarted.States.GetValueOrDefault(watched) == WatchedFolderState.Unavailable, lifetime.Token);
            Directory.CreateDirectory(watched);
            string initial = CopyWave(watched, "initial.wav");
            time.Advance(31);
            await UntilAsync(() => restarted.Revision >= 1, lifetime.Token);
            var first = Assert.Single(await media.ListAsync(lifetime.Token));
            Assert.Equal((initial, category.Id), (first.Path, first.CategoryId));

            string copied = Path.Combine(watched, "copied.wav");
            await using (var writer = new FileStream(copied, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            {
                await writer.WriteAsync(await File.ReadAllBytesAsync(Wave, lifetime.Token), lifetime.Token);
                await writer.FlushAsync(lifetime.Token);
                await Task.Delay(TimeSpan.FromSeconds(2.2), lifetime.Token);
                Assert.Single(await media.FindPathsAsync([initial, copied], lifetime.Token));
            }
            await UntilAsync(() => restarted.Revision >= 2, lifetime.Token);

            string renamed = Path.Combine(watched, "renamed.wav");
            File.Copy(Wave, renamed + ".part");
            File.Move(renamed + ".part", renamed);
            await UntilAsync(() => restarted.Revision >= 3, lifetime.Token);
            Assert.Equal(3, (await media.ListAsync(lifetime.Token)).Count);

            await restarted.RemoveAsync(watched, lifetime.Token);
            await UntilAsync(() => !restarted.States.ContainsKey(watched), lifetime.Token);
            Assert.Equal(3, (await media.ListAsync(lifetime.Token)).Count);
            await folders.LoadAsync(lifetime.Token);
            Assert.Empty(folders.Folders);
        }
        finally
        {
            await lifetime.CancelAsync();
            try { await run; }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
    }

    private static async Task UntilAsync(Func<bool> ready, CancellationToken token)
    {
        while (!ready())
            await Task.Delay(20, token);
    }

    private static string CopyWave(string directory, string name)
    {
        string path = Path.Combine(directory, name);
        File.Copy(Wave, path);
        return path;
    }

    public void Dispose() => root.Delete(true);
}
