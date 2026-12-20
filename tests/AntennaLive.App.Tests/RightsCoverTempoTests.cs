using System.Windows.Media;
using System.Windows.Media.Imaging;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Métadonnées de droits, pochettes et tempo (MED-22, MED-21, MED-20).</summary>
public sealed class RightsCoverTempoTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");
    private static string Fixture(string extension) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence." + extension);

    private async Task<MediaRepository> OpenAsync()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        return new MediaRepository(database);
    }

    private static byte[] Png(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (30, 120, 220, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private string TaggedCopy(string name, Action<TagLib.File> tag)
    {
        var path = Path.Combine(directory.FullName, name);
        File.Copy(Fixture("mp3"), path);
        using var file = TagLib.File.Create(path);
        tag(file);
        file.Save();
        return path;
    }

    [Fact]
    public async Task ImportReadsIsrcAndLabelFromTheFile()
    {
        var path = TaggedCopy("droits.mp3", file =>
        {
            file.Tag.ISRC = "FR-Z03-14-00012";
            file.Tag.Publisher = "Label Studio";
            file.Tag.Composers = ["Éloïse"];
        });
        var media = await OpenAsync();
        await new MediaImporter(media).ImportAsync([path], null, null, default);

        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal("FRZ031400012", track.Isrc);
        Assert.Equal("Label Studio", track.Label);
        Assert.Equal("Éloïse", track.Composer);
    }

    [Fact]
    public void AnInvalidIsrcInTheFileIsIgnored()
    {
        var path = TaggedCopy("faux.mp3", file => file.Tag.ISRC = "pas un code");
        Assert.Null(EmbeddedMetadata.Read(path, default).Isrc);
    }

    [Fact]
    public async Task RightsAreSavedAndEmptyFieldsRemoveTheValue()
    {
        var media = await OpenAsync();
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null) { Composer = "X" }], default);
        long id = Assert.Single(await media.ListAsync(default)).Id;

        Assert.True(await media.SaveRightsAsync(id, "FRZ031400012", " Label ", "Y", default));
        var saved = Assert.Single(await media.ListAsync(default));
        Assert.Equal(("FRZ031400012", "Label", "Y"), (saved.Isrc, saved.Label, saved.Composer));

        await media.SaveRightsAsync(id, "", null, "  ", default);
        var cleared = Assert.Single(await media.ListAsync(default));
        Assert.Equal((null, null, null), (cleared.Isrc, cleared.Label, cleared.Composer));
        Assert.False(await media.SaveRightsAsync(id + 1, null, null, null, default));
    }

    [Fact]
    public async Task AnalysisFillsOnlyEmptyRightsAndReplacesTheCover()
    {
        var media = await OpenAsync();
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null)], default);
        long id = Assert.Single(await media.ListAsync(default)).Id;
        await media.SaveRightsAsync(id, "FRZ031400012", null, null, default);

        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, new AudioAnalysis(-20, 10, 0, 0, [1], null, 124),
            new EmbeddedMedia("GBAYE0601498", "Label", [1, 2, 3]), default);

        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal("FRZ031400012", track.Isrc);
        Assert.Equal("Label", track.Label);
        Assert.Equal(124, track.BpmDetected);
        Assert.Equal([1, 2, 3], await media.CoverAsync(id, default));

        await media.ReanalyzeAllAsync(default);
        pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, null, new EmbeddedMedia(null, null, null), default);
        Assert.Null(await media.CoverAsync(id, default));
    }

    [Fact]
    public async Task TheTagComesFirstThenTheForcedValueCanOverrideIt()
    {
        var media = await OpenAsync();
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null) { Bpm = 128 }], default);
        long id = Assert.Single(await media.ListAsync(default)).Id;
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)),
            new AudioAnalysis(-20, 10, 0, 0, [1], null, 90), default);

        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(new BpmChoice(128, BpmSource.Tag), track.BpmValue);

        await media.SaveBpmAsync(id, 91, default);
        Assert.Equal(new BpmChoice(91, BpmSource.Manual), Assert.Single(await media.ListAsync(default)).BpmValue);

        await media.SaveBpmAsync(id, null, default);
        Assert.Equal(new BpmChoice(128, BpmSource.Tag), Assert.Single(await media.ListAsync(default)).BpmValue);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => media.SaveBpmAsync(id, 0, default));
    }

    [Fact]
    public void ADetectedTempoIsMarkedInTheList()
    {
        var detected = new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null) { BpmDetected = 118 };
        Assert.Equal("~118", new MediaRow(detected, new CategoryChoice(null, "", "")).BpmDisplay);
        Assert.Equal("128", new MediaRow(detected with { Bpm = 128 }, new CategoryChoice(null, "", "")).BpmDisplay);
        Assert.Equal("", new MediaRow(detected with { BpmDetected = null }, new CategoryChoice(null, "", "")).BpmDisplay);
    }

    [Fact]
    public async Task TheCoverIsDeletedWithItsMedia()
    {
        var media = await OpenAsync();
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null)], default);
        long id = Assert.Single(await media.ListAsync(default)).Id;
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)),
            null, new EmbeddedMedia(null, null, [9]), default);

        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        connection.Execute("PRAGMA foreign_keys=ON");
        connection.Execute("DELETE FROM media WHERE id = @id", new { id });
        Assert.Equal(0, connection.ExecuteScalar<int>("SELECT COUNT(*) FROM media_cover"));
    }

    [Fact]
    public async Task ACoverIsFoundInTheTagsOrNextToTheFile()
    {
        var png = Png(400, 300);
        var tagged = TaggedCopy("pochette.mp3", file => file.Tag.Pictures =
            [new TagLib.Picture(new TagLib.ByteVector(png)) { Type = TagLib.PictureType.FrontCover, MimeType = "image/png" }]);
        Assert.Equal(png, EmbeddedMetadata.Read(tagged, default).Cover);

        var folder = Directory.CreateDirectory(Path.Combine(directory.FullName, "album")).FullName;
        var plain = Path.Combine(folder, "plain.mp3");
        File.Copy(Fixture("mp3"), plain);
        Assert.Null(EmbeddedMetadata.Read(plain, default).Cover);
        File.WriteAllBytes(Path.Combine(folder, "folder.jpg"), [7, 7, 7]);
        Assert.Equal([7, 7, 7], EmbeddedMetadata.Read(plain, default).Cover);
        await Task.CompletedTask;
    }

    [Fact]
    public void AThumbnailIsAJpegOfAtMost256Pixels()
    {
        var thumbnail = MediaDecorations.Thumbnail(Png(1200, 600));
        Assert.NotNull(thumbnail);
        Assert.Equal([0xFF, 0xD8], thumbnail[..2]);
        using var stream = new MemoryStream(thumbnail);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((256, 128), (frame.PixelWidth, frame.PixelHeight));

        Assert.Null(MediaDecorations.Thumbnail([1, 2, 3, 4]));
        var small = MediaDecorations.Thumbnail(Png(64, 64));
        using var smallStream = new MemoryStream(small!);
        Assert.Equal(64, BitmapDecoder.Create(smallStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0].PixelWidth);
    }

    [Theory]
    [InlineData("FR-Z03-14-00012", "Label", "", "", "FRZ031400012", null)]
    [InlineData("", "", "", "128", null, 128L)]
    [InlineData("", "", "", " 90 ", null, 90L)]
    public void TheRightsFormReadsItsFields(string isrc, string label, string composer, string bpm, string? code, long? tempo)
    {
        var value = MediaRightsDialog.Parse(isrc, label, composer, bpm, out var error);
        Assert.Null(error);
        Assert.Equal(code, value!.Isrc);
        Assert.Equal(tempo, value.Bpm);
    }

    [Theory]
    [InlineData("FR-Z03-14", "", "")]
    [InlineData("", "0", "")]
    [InlineData("", "1000", "")]
    [InlineData("", "12,5", "")]
    [InlineData("", "abc", "")]
    public void TheRightsFormRefusesInvalidValues(string isrc, string bpm, string composer)
    {
        Assert.Null(MediaRightsDialog.Parse(isrc, "", composer, bpm, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}
