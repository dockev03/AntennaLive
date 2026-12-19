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
        var report = await new MediaImporter(media).ImportAsync([path], null, null, default);
        Assert.Equal((1, 0, 0), (report.Saved, report.Skipped, report.Failed));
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
        string path = Fixture("aac");
        var report = await new MediaImporter(media).ImportAsync([path], null, null, default);
        Assert.Contains(new(path, ImportFinding.LowBitrate, true), report.Issues);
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
        Assert.Equal((1, 1, 2), (result.Saved, result.Skipped, result.Failed));
        Assert.Contains(result.Issues, issue => issue.Finding == ImportFinding.Missing);
        Assert.Contains(result.Issues, issue => issue.Finding == ImportFinding.Unreadable);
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
        Assert.True(importer.LatestReport?.IsCancelled);
        Assert.Equal(64, importer.LatestReport?.Saved);
        await importer.ImportAsync([root.FullName], null, null, default);
        Assert.Equal(70, (await media.ListAsync(default)).Count);
    }

    [Fact]
    public async Task ReportDistinguishesWarningsAndRejectionsAndKeepsTheRestOfTheBatch()
    {
        string low = Path.Combine(directory.FullName, "low.wav");
        string cutoff = Path.Combine(directory.FullName, "cutoff.wav");
        string multichannel = Path.Combine(directory.FullName, "multichannel.wav");
        string truncated = Path.Combine(directory.FullName, "truncated.wav");
        WritePcm(low, 24000, 1, 2400);
        WritePcm(cutoff, 32000, 2, 3200);
        WritePcm(multichannel, 48000, 4, 4800);
        File.WriteAllBytes(truncated, File.ReadAllBytes(Fixture("wav"))[..^24]);

        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        var importer = new MediaImporter(media);
        var report = await importer.ImportAsync([low, cutoff, multichannel, truncated], null, null, default);
        Assert.Same(report, importer.LatestReport);
        Assert.Equal((2, 0, 2), (report.Saved, report.Skipped, report.Failed));
        Assert.Equal(3, report.Issues.Count);
        Assert.Contains(new(low, ImportFinding.LowSampleRate, true), report.Issues);
        Assert.Contains(new(multichannel, ImportFinding.UnsupportedPlayback), report.Issues);
        Assert.Contains(new(truncated, ImportFinding.Truncated), report.Issues);
        Assert.Equal(2, (await media.ListAsync(default)).Count);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("ogg")]
    [InlineData("m4a")]
    [InlineData("aac")]
    public async Task CompressedFileCutMidFrameOrContainerIsRejected(string extension)
    {
        string source = Fixture(extension);
        int end;
        using (var tags = TagLib.File.Create(source))
            end = (int)tags.InvariantEndPosition;
        if (extension is "ogg" or "m4a")
            end = (int)new FileInfo(source).Length;
        string path = Path.Combine(directory.FullName, "truncated." + extension);
        File.WriteAllBytes(path, File.ReadAllBytes(source)[..(end - 15)]);
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        var report = await new MediaImporter(media).ImportAsync([path], null, null, default);
        Assert.Equal(1, report.Failed);
        Assert.Contains(new(path, ImportFinding.Truncated), report.Issues);
        Assert.Empty(await media.ListAsync(default));
    }

    internal static void WritePcm(string path, int rate, int channels, int frames)
    {
        using var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(rate, 16, channels));
        writer.Write(new byte[frames * channels * 2]);
    }

    private sealed class CancelAfterBatch(CancellationTokenSource source) : IProgress<ImportResult>
    {
        public void Report(ImportResult value) => source.Cancel();
    }

    public void Dispose() => directory.Delete(true);
}
