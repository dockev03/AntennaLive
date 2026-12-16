using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class MediaAnalysisTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task ReimportInvalidatesAnInFlightAnalysisAndFailedEntriesCanBeRetried()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var item = new MediaItem(0, "title.wav", "Titre", null, null, null, null, 1, null);
        await media.SaveBatchAsync([item], default);
        var old = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveBatchAsync([item with { Title = "Titre modifié" }], default);
        await media.SaveAnalysisAsync(old, new AudioAnalysis(-22, 100, 1, 2, [42]), default);
        var current = Assert.Single(await media.PendingAnalysisAsync(default));
        Assert.Equal(old.Id, current.Id);
        Assert.True(current.Revision > old.Revision);
        await media.SaveAnalysisAsync(current, null, default);
        Assert.Empty(await media.PendingAnalysisAsync(default));
        await media.SaveBatchAsync([item], default);
        Assert.Single(await media.PendingAnalysisAsync(default));
    }

    [Fact]
    public async Task WorkerResumesPendingRowsAndContinuesAfterMissingFile()
    {
        var path = Path.Combine(directory.FullName, "studio.db");
        var database = new StudioDatabase(path);
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([
            new MediaItem(0, Path.Combine(directory.FullName, "missing.wav"), "Absent", null, null, null, null, 1, null),
            new MediaItem(0, Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"),
                "Silence", null, null, null, null, 1, null)
        ], default);
        using var worker = new MediaAnalysisWorker(new MediaRepository(new StudioDatabase(path)),
            TimeProvider.System, NullLogger<MediaAnalysisWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(timeout.Token);
        try
        {
            while ((await media.PendingAnalysisAsync(timeout.Token)).Count > 0)
                await Task.Delay(20, timeout.Token);
        }
        finally { await worker.StopAsync(CancellationToken.None); }

        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        Assert.Equal(1, connection.ExecuteScalar<int>("SELECT analysis_failed FROM media WHERE title='Absent'"));
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT analysis_failed FROM media WHERE title='Silence'"));
        Assert.True(connection.ExecuteScalar<int>("SELECT length(waveform) FROM media WHERE title='Silence'") > 0);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("m4a")]
    [InlineData("aac")]
    [InlineData("ogg")]
    [InlineData("flac")]
    public async Task DecodesImportedFormats(string extension)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"silence.{extension}");
        Assert.NotEmpty((await AudioAnalyzer.AnalyzeAsync(path, default)).Waveform);
    }

    public void Dispose() => directory.Delete(true);
}
