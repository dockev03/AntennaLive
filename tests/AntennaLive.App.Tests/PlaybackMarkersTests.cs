using AntennaLive.Core;
using AntennaLive.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class PlaybackMarkersTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private static TimeSpan At(int seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(-1, 2, 8, 10, false)]
    [InlineData(2, 2, 2, 10, false)]
    [InlineData(2, 2, 11, 10, false)]
    [InlineData(2, 1, 8, 10, false)]
    [InlineData(2, 8, 8, 10, false)]
    [InlineData(2, 2, 10, 10, true)]
    public void CueWindowIsWithinFileAndContainsMarkers(int start, int marker, int end, int length, bool valid)
    {
        Assert.Equal(valid, new PlaybackMarkers(At(start), At(marker), At(marker), At(marker), At(marker), At(end))
            .Fits(At(length)));
    }

    [Fact]
    public async Task MigrationPreservesExistingMediaWithUnsetMarkers()
    {
        var path = Path.Combine(directory.FullName, "studio.db");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            var assembly = typeof(StudioDatabase).Assembly;
            foreach (var script in assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith("AntennaLive.Data.Migrations.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).Take(3))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(script)!);
                connection.Execute(reader.ReadToEnd());
            }
            connection.Execute("""
                PRAGMA user_version=3;
                INSERT INTO media (path, path_key, title, duration_ticks) VALUES ('old.wav', 'OLD.WAV', 'Ancien', 100);
                """);
        }

        var database = new StudioDatabase(path);
        await database.InitializeAsync(default);
        var item = Assert.Single(await new MediaRepository(database).ListAsync(default));
        Assert.Equal("Ancien", item.Title);
        Assert.Equal(default, item.Markers);
    }

    [Fact]
    public async Task ReimportKeepsValidMarkersAndDropsOnlyThosePastTheShortenedFile()
    {
        var path = Path.Combine(directory.FullName, "studio.db");
        var database = new StudioDatabase(path);
        await database.InitializeAsync(default);
        var repository = new MediaRepository(database);
        await repository.SaveBatchAsync([new(0, "title.wav", "Titre", null, null, null, null, At(10).Ticks, null)], default);
        var original = Assert.Single(await repository.ListAsync(default));
        var markers = new PlaybackMarkers(null, At(2), At(6), At(4), At(7), At(8));
        Assert.True(await repository.SaveMarkersAsync(original, markers, default));
        var reopened = new MediaRepository(new StudioDatabase(path));
        Assert.Equal(markers, Assert.Single(await reopened.ListAsync(default)).Markers);

        await repository.SaveBatchAsync([original with { DurationTicks = At(6).Ticks }], default);
        var shortened = Assert.Single(await reopened.ListAsync(default));
        Assert.Equal(original.Id, shortened.Id);
        Assert.Equal(new PlaybackMarkers(IntroEnd: At(2), OutroStart: At(4)), shortened.Markers);
        Assert.False(await repository.SaveMarkersAsync(original, markers, default));
        Assert.True(await repository.SaveMarkersAsync(shortened, default, default));
        Assert.Equal(default, Assert.Single(await reopened.ListAsync(default)).Markers);
    }

    public void Dispose() => directory.Delete(true);
}
