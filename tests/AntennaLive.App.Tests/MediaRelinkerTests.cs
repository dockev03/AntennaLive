using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class MediaRelinkerTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private StudioDatabase Database => new(Path.Combine(directory.FullName, "library.db"));

    [Fact]
    public async Task RescanAndRelinkKeepIdentityAndAssignmentsAndInvalidateOldAnalysis()
    {
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        string previousPath = CopyWave("old.wav");
        var category = (await new CategoryRepository(Database).ListAsync(default)).First();
        await new MediaImporter(media).ImportAsync([previousPath], category.Id, null, default);
        var original = Assert.Single(await media.ListAsync(default));
        var validity = new MediaValidity(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        var markers = new PlaybackMarkers(IntroEnd: TimeSpan.FromMilliseconds(200));
        await media.SaveValidityAsync(original.Id, validity, default);
        await media.SaveTagsAsync(original.Id, ["Studio"], default);
        await media.SaveMarkersAsync(original, markers, default);
        var analysis = Assert.Single(await media.PendingAnalysisAsync(default));
        var cartridges = new CartridgeRepository(Database);
        await cartridges.AssignAsync(1, original.Id, default);
        var wall = new CartWallRepository(Database);
        var page = (await wall.ListPagesAsync(default)).First();
        await wall.AssignAsync(page.Id, 0, 0, original.Id, default);

        var model = new LibraryViewModel(media, new CategoryRepository(Database), new MediaImporter(media));
        try
        {
            await model.LoadAsync();
            Assert.False(Assert.Single(model.Rows).IsFileMissing);
            string replacement = Path.Combine(directory.FullName, "moved.wav");
            File.Move(previousPath, replacement);
            await model.CheckFilesAsync();
            var missing = Assert.Single(model.Rows);
            Assert.True(missing.IsFileMissing);
            model.MissingOnly = true;
            await model.SearchTask;
            Assert.Single(model.Rows);

            await model.RelinkAsync(missing, replacement);
            Assert.Empty(model.Rows);
            var saved = Assert.Single(await media.ListAsync(default));
            Assert.Equal((original.Id, replacement, category.Id), (saved.Id, saved.Path, saved.CategoryId!.Value));
            Assert.Equal(markers, saved.Markers);
            Assert.Equal(validity, saved.Validity);
            Assert.Equal(["Studio"], saved.Tags);
            Assert.Equal(replacement, Assert.Single(await cartridges.ListAsync(default)).Path);
            Assert.Equal(replacement, Assert.Single(await wall.ListButtonsAsync(page.Id, default)).Path);

            await media.SaveAnalysisAsync(analysis, null, default);
            var pending = Assert.Single(await media.PendingAnalysisAsync(default));
            Assert.Equal(replacement, pending.Path);
            Assert.True(pending.Revision > analysis.Revision);
        }
        finally { model.Close(); }
    }

    [Fact]
    public async Task ShortAndClaimedFilesAreRefusedAndOnlyOneConcurrentRelinkWins()
    {
        await Database.InitializeAsync(default);
        var media = new MediaRepository(Database);
        string old = CopyWave("before.wav");
        string first = CopyWave("first.wav");
        string second = CopyWave("second.wav");
        string claimed = CopyWave("claimed.wav");
        string shorter = Path.Combine(directory.FullName, "short.wav");
        MediaImporterTests.WritePcm(shorter, 48000, 1, 12000);
        await new MediaImporter(media).ImportAsync([old, claimed], null, null, default);
        var original = Assert.Single(await media.FindPathsAsync([old], default));
        await media.SaveMarkersAsync(original, new(CueOut: TimeSpan.FromMilliseconds(900)), default);
        File.Delete(old);

        var relinker = new MediaRelinker(media);
        Assert.Equal(MediaRelinkResult.MarkersOutsideFile, (await relinker.RelinkAsync(original, shorter, default)).Result);
        Assert.Equal(MediaRelinkResult.PathInUse, (await relinker.RelinkAsync(original, claimed, default)).Result);
        Assert.Single(await media.FindPathsAsync([old], default));

        var results = await Task.WhenAll(relinker.RelinkAsync(original, first, default),
            relinker.RelinkAsync(original, second, default));
        Assert.Single(results, result => result.Result == MediaRelinkResult.Saved);
        Assert.Single(results, result => result.Result == MediaRelinkResult.Changed);
        Assert.Single(await media.FindPathsAsync([first, second], default));
    }

    [Fact]
    public async Task AFileThatReturnsIsAvailableAgain()
    {
        string path = CopyWave("return.wav");
        var item = new MediaItem(1, path, "Retour", null, null, null, null, TimeSpan.FromSeconds(1).Ticks, null);
        string away = path + ".away";
        File.Move(path, away);
        var states = await MediaFileAvailability.CheckAsync([item], default);
        Assert.Equal(MediaFileState.Missing, states[item.Id]);
        File.Move(away, path);
        Assert.Empty(await MediaFileAvailability.CheckAsync([item], default));
    }

    [Fact]
    public async Task UnmountedVolumeIsReportedAsInaccessible()
    {
        var roots = DriveInfo.GetDrives().Select(drive => drive.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var root = Enumerable.Range('D', 'Z' - 'D' + 1).Select(letter => $"{(char)letter}:\\").First(name => !roots.Contains(name));
        var item = new MediaItem(1, Path.Combine(root, "studio", "title.wav"), "Titre", null, null, null, null,
            TimeSpan.FromSeconds(1).Ticks, null);
        var states = await MediaFileAvailability.CheckAsync([item], default);
        Assert.Equal(MediaFileState.Inaccessible, states[item.Id]);
    }

    private string CopyWave(string name)
    {
        string path = Path.Combine(directory.FullName, name);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"), path);
        return path;
    }

    public void Dispose() => directory.Delete(true);
}
