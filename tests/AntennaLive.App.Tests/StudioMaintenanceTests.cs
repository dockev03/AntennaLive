using System.IO;
using System.IO.Compression;
using AntennaLive.App;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Supervisor;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class StudioMaintenanceTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("AntennaLive-Tests-");
    private string Root => directory.FullName;
    private string DatabasePath => Path.Combine(Root, StudioBackup.DatabaseName);

    [Fact]
    public async Task BackupCapturesCommittedWalAndRestoresDatabaseAndCharter()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var backup = new StudioBackup(Root, database);
        string archive = Path.Combine(Root, "snapshot.zip");

        using (var keepWalOpen = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            keepWalOpen.Open();
            using var command = keepWalOpen.CreateCommand();
            command.CommandText = "PRAGMA journal_mode";
            Assert.Equal("wal", command.ExecuteScalar());
            await settings.SetAsync("test", "1", default);
            Assert.True(new FileInfo(DatabasePath + "-wal").Length > 0);
            await File.WriteAllTextAsync(Path.Combine(Root, StationCharter.FileName), """{"name":"Studio","logo":"logo.png"}""");
            await File.WriteAllBytesAsync(Path.Combine(Root, "logo.png"), [1, 2, 3]);
            await backup.SaveAsync(archive, default);
            await settings.SetAsync("test", "2", default);
        }

        await File.WriteAllTextAsync(Path.Combine(Root, StationCharter.FileName), """{"name":"Autre"}""");
        await File.WriteAllBytesAsync(Path.Combine(Root, "logo.png"), [4]);
        var staged = await backup.PrepareRestoreAsync(archive, default);
        Assert.Equal("2", await settings.GetAsync("test", default));
        Assert.False(Directory.Exists(StudioRestore.PendingPath(Root)));

        backup.ScheduleRestore(staged);
        Assert.True(StudioRestore.ApplyPending(Root));
        await database.InitializeAsync(default);
        Assert.Equal("1", await settings.GetAsync("test", default));
        var charter = await StationCharter.LoadAsync(Root, "AntennaLive", default);
        Assert.Equal("Studio", charter.Identity.Name);
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(charter.Identity.LogoPath!));
        var previous = new StudioDatabase(Path.Combine(Root, ".restore-previous", "previous", StudioBackup.DatabaseName));
        Assert.Equal("2", await new SettingRepository(previous).GetAsync("test", default));
    }

    [Fact]
    public async Task InvalidArchiveNeverReachesPendingRestore()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var archivePath = Path.Combine(Root, "invalid.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("antennalive-backup-v1");
            archive.CreateEntry(StudioBackup.DatabaseName);
            archive.CreateEntry("../logo.png");
        }

        var backup = new StudioBackup(Root, database);
        await Assert.ThrowsAsync<InvalidDataException>(() => backup.PrepareRestoreAsync(archivePath, default));
        Assert.False(Directory.Exists(StudioRestore.PendingPath(Root)));
        Assert.Empty(directory.GetDirectories(".restore-stage-*"));
    }

    [Theory]
    [InlineData(false, "nouveau")]
    [InlineData(true, "ancien")]
    public void InterruptedRestoreUsesStagedFilesOrCompletesRollback(bool rollingBack, string expected)
    {
        var pending = StudioRestore.PendingPath(Root);
        var previous = Directory.CreateDirectory(Path.Combine(pending, "previous")).FullName;
        var incoming = Directory.CreateDirectory(Path.Combine(pending, StudioRestore.Incoming)).FullName;
        File.WriteAllText(Path.Combine(previous, StudioBackup.DatabaseName), "ancien");
        File.WriteAllText(Path.Combine(incoming, StudioBackup.DatabaseName), "nouveau");
        File.WriteAllText(DatabasePath, "copie interrompue");
        File.WriteAllText(DatabasePath + "-wal", "WAL périmé");
        if (rollingBack)
            Directory.CreateDirectory(Path.Combine(pending, "rollback"));

        Assert.Equal(!rollingBack, StudioRestore.ApplyPending(Root));
        Assert.Equal(expected, File.ReadAllText(DatabasePath));
        Assert.False(File.Exists(DatabasePath + "-wal"));
        Assert.False(Directory.Exists(pending));
    }

    [Fact]
    public async Task ScheduleCatchesUpOnStartupAndKeepsSevenSuccessfulDays()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        var clock = new TestClock();
        var schedule = new StudioBackupSchedule(Root, new StudioBackup(Root, database), clock, TimeProvider.System);

        await schedule.RunDueAsync(default);
        var first = Path.Combine(Root, "backups", "studio-2026-12-01.zip");
        Assert.True(File.Exists(first));
        File.SetLastWriteTimeUtc(first, DateTime.UnixEpoch);
        await schedule.RunDueAsync(default);
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(first));

        for (int day = 2; day <= 8; day++)
        {
            clock.Now = clock.Now.AddDays(1);
            await schedule.RunDueAsync(default);
        }
        Assert.False(File.Exists(first));
        Assert.Equal(7, Directory.GetFiles(Path.Combine(Root, "backups"), "*.zip").Length);
        schedule.Dispose();
    }

    [Fact]
    public void CrashRetriesAreSpacedAndTheBudgetReopensAfterFiveMinutes()
    {
        var clock = new TestTime();
        var budget = new RestartBudget(clock);
        Assert.Equal(TimeSpan.FromSeconds(5), RestartBudget.Delay);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.True(budget.CanRetry());
            clock.Timestamp += RestartBudget.Delay.Ticks;
            budget.RecordRetry();
        }
        clock.Timestamp = TimeSpan.FromMinutes(5).Ticks;
        Assert.False(budget.CanRetry());
        clock.Timestamp += RestartBudget.Delay.Ticks;
        Assert.True(budget.CanRetry());
    }

    public void Dispose() => directory.Delete(recursive: true);

    private sealed class TestClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class TestTime : TimeProvider
    {
        public long Timestamp { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Timestamp;
    }
}
