using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Import / export CSV et playlists depuis la médiathèque (MED-24, MED-28).</summary>
public sealed class TransferViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<(LibraryViewModel Model, MediaRepository Media)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "library.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var categories = new CategoryRepository(database);
        var importer = new MediaImporter(media);
        var model = new LibraryViewModel(media, categories, importer, csv: new MediaCsvService(media, categories),
            playlists: new PlaylistLoader(new ExplorerMediaDrop(media, importer)));
        await model.LoadAsync();
        return (model, media);
    }

    private string Touch(string name)
    {
        string path = Path.Combine(directory.FullName, name);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    private static MediaItem Item(string title, string path) =>
        new(0, path, title, "Artiste", null, null, null, TimeSpan.FromSeconds(60).Ticks, null);

    [Fact]
    public async Task ExportEditAndImportTheCsvUpdatesTheLibraryAndTheRows()
    {
        var (model, media) = await OpenAsync();
        await media.SaveBatchAsync([Item("Un", Touch("un.mp3")), Item("Deux", Touch("deux.mp3"))], default);
        await model.RefreshCatalogAsync();
        string file = Path.Combine(directory.FullName, "export.csv");

        await model.ExportCsvAsync(file, []);
        Assert.Equal(string.Format(TransferText.CsvExported, 2), model.Status);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Deux\"", "\"Deux revu\"").Replace("\"Un\";\"Artiste\"", "\"Un\";\"Autre\""));

        var plan = await model.PreviewCsvAsync(file);
        Assert.NotNull(plan);
        Assert.Equal(2, plan.Updates.Count);
        Assert.Empty(plan.Issues);
        await model.ApplyCsvAsync(plan);

        Assert.Equal(string.Format(TransferText.CsvApplied, 2), model.Status);
        Assert.Equal(["Artiste", "Autre"], model.Rows.OrderBy(row => row.Track.Title).Select(row => row.Track.Artist));
        Assert.Contains(model.Rows, row => row.Track.Title == "Deux revu");
        model.Close();
    }

    [Fact]
    public async Task AnUnreadableCsvLeavesTheLibraryAloneAndSaysSo()
    {
        var (model, _) = await OpenAsync();
        string file = Path.Combine(directory.FullName, "bad.csv");
        File.WriteAllText(file, "path;title\r\n/a.mp3;\"ouvert");

        Assert.Null(await model.PreviewCsvAsync(file));
        Assert.Equal(TransferText.CsvUnreadable, model.Status);
        Assert.Null(await model.PreviewCsvAsync(Path.Combine(directory.FullName, "absent.csv")));
        model.Close();
    }

    [Fact]
    public async Task APlaylistGivesRundownRowsInOrderWithRepeatsAndReportsTheMissingFiles()
    {
        var (model, media) = await OpenAsync();
        string one = Touch("un.mp3"), two = Touch("deux.mp3");
        await media.SaveBatchAsync([Item("Un", one), Item("Deux", two)], default);
        string playlist = Path.Combine(directory.FullName, "ordre.m3u");
        File.WriteAllText(playlist, "deux.mp3\nun.mp3\ndeux.mp3\nabsent.mp3\n");

        var result = await model.ResolvePlaylistAsync(playlist);

        Assert.NotNull(result);
        Assert.Equal(["Deux", "Un", "Deux"], result.Rows.Select(row => row.Track.Title));
        Assert.Equal(PlaylistFinding.Missing, Assert.Single(result.Issues).Finding);
        model.Close();
    }

    [Fact]
    public async Task APlaylistListsOnlyTheUsableAudioFilesForABulkImport()
    {
        var (model, media) = await OpenAsync();
        string playlist = Path.Combine(directory.FullName, "vrac.pls");
        File.WriteAllText(playlist, $"[playlist]\nFile1={Touch("un.mp3")}\nFile2=http://radio.example/live\nFile3=absent.mp3\n");

        var listed = await model.ListPlaylistFilesAsync(playlist);

        Assert.NotNull(listed);
        Assert.Single(listed.Files);
        Assert.Equal(new[] { PlaylistFinding.Remote, PlaylistFinding.Missing }.Order(), listed.Issues.Select(issue => issue.Finding).Order());
        Assert.Empty(await media.ListAsync(default));
        model.Close();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }
}
