using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class MediaImporterTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private StudioDatabase Database => new(Path.Combine(directory.FullName, "library.db"));
    private static string Fixture(string extension) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence." + extension);

    [Theory]
    [InlineData("mp3")]
    [InlineData("flac")]
    [InlineData("ogg")]
    [InlineData("m4a")]
    public async Task ReadsTagsWithoutChangingTheSource(string extension)
    {
        var path = Fixture(extension);
        var before = File.ReadAllBytes(path);
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        Assert.Equal(new ImportResult(1, 0, 0), await new MediaImporter(media).ImportAsync([path], null, null, default));
        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal("Été", track.Title);
        Assert.Equal("Studio", track.Artist);
        Assert.Equal("Radio", track.Album);
        Assert.Equal(2026, track.Year);
        Assert.Equal("Rock", track.Genre);
        Assert.InRange(track.Duration.TotalSeconds, 1, 1.06);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task ReimportUpdatesExtendedId3TagsAndKeepsTheClassification()
    {
        var path = Path.Combine(directory.FullName, "music.mp3");
        File.Copy(Fixture("mp3"), path);
        using (var file = TagLib.File.Create(path))
        {
            file.Tag.Track = 3;
            file.Tag.TrackCount = 12;
            file.Tag.Disc = 2;
            file.Tag.DiscCount = 2;
            file.Tag.AlbumArtists = ["Studio"];
            file.Tag.Composers = ["Éloïse"];
            file.Tag.BeatsPerMinute = 128;
            file.Tag.Comment = "Montage radio";
            file.Save();
        }

        await Database.InitializeAsync(default);
        var category = (await new CategoryRepository(Database).ListAsync(default)).First();
        var media = new MediaRepository(Database);
        var importer = new MediaImporter(media);
        await importer.ImportAsync([path], category.Id, null, default);
        var initial = Assert.Single(await media.ListAsync(default));
        Assert.Equal(3, initial.TrackNumber);
        Assert.Equal(12, initial.TrackCount);
        Assert.Equal(2, initial.DiscNumber);
        Assert.Equal(2, initial.DiscCount);
        Assert.Equal("Studio", initial.AlbumArtist);
        Assert.Equal("Éloïse", initial.Composer);
        Assert.Equal(128, initial.Bpm);
        Assert.Equal("Montage radio", initial.Comment);

        using (var file = TagLib.File.Create(path))
        {
            file.Tag.Title = "Nouveau titre";
            file.Tag.Comment = null;
            file.Save();
        }

        await importer.ImportAsync([path], null, null, default);
        var updated = Assert.Single(await media.ListAsync(default));
        Assert.Equal(initial.Id, updated.Id);
        Assert.Equal(category.Id, updated.CategoryId);
        Assert.Equal("Nouveau titre", updated.Title);
        Assert.Null(updated.Comment);
    }

    [Fact]
    public async Task RawAacCountsFramesAfterId3InsteadOfExtrapolatingTheFirstBitrate()
    {
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        await new MediaImporter(media).ImportAsync([Fixture("aac")], null, null, default);
        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(TimeSpan.FromSeconds(48 * 1024d / 48000), track.Duration);
    }

    [Fact]
    public async Task RecursiveDropHandlesOverlapsBadFilesAndUntaggedAudio()
    {
        var root = directory.CreateSubdirectory("Drop");
        var nested = root.CreateSubdirectory("Nested");
        var path = Path.Combine(nested.FullName, "Matinale.WAV");
        File.Copy(Fixture("wav"), path);
        File.WriteAllText(Path.Combine(root.FullName, "ignore.txt"), "test");
        File.WriteAllText(Path.Combine(nested.FullName, "broken.mp3"), "test");
        await Database.InitializeAsync(default);
        var category = (await new CategoryRepository(Database).ListAsync(default)).First();
        var media = new MediaRepository(Database);
        var result = await new MediaImporter(media).ImportAsync(
            [root.FullName, path, Path.Combine(root.FullName, "missing.wav")], category.Id, null, default);
        Assert.Equal(new ImportResult(1, 1, 2), result);
        var track = Assert.Single(await new MediaRepository(Database).ListAsync(default));
        Assert.Equal("Matinale", track.Title);
        Assert.Equal(path, track.Path);
        Assert.Equal(TimeSpan.FromSeconds(1), track.Duration);
        Assert.Equal(category.Id, track.CategoryId);
        Assert.Null(track.Year);
        Assert.Null(track.Artist);
        Assert.Null(track.Genre);
        Assert.Null(track.Album);
    }

    [Fact]
    public async Task CancellationKeepsOnlyCommittedBatches()
    {
        var root = directory.CreateSubdirectory("Drop");
        for (int i = 0; i < 70; i++)
            File.Copy(Fixture("wav"), Path.Combine(root.FullName, $"{i}.wav"));
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        using var source = new CancellationTokenSource();
        var importer = new MediaImporter(media);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => importer.ImportAsync(
            [root.FullName], null, new CancelAfterBatch(source), source.Token));
        Assert.Equal(64, (await media.ListAsync(default)).Count);
        await importer.ImportAsync([root.FullName], null, null, default);
        Assert.Equal(70, (await media.ListAsync(default)).Count);
    }

    private sealed class CancelAfterBatch(CancellationTokenSource source) : IProgress<ImportResult>
    {
        public void Report(ImportResult value) => source.Cancel();
    }

    public void Dispose() => directory.Delete(true);
}
