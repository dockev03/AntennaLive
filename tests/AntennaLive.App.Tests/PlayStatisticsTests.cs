using System.Text;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class PlayStatisticsTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 8, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void RankingsMergeSpellingsAndCountTheFrenchShare()
    {
        var report = PlayStatistics.Compute(
        [
            new("Été indien", "Joe Dassin", true),
            new("ETE INDIEN", "joe dassin", true),
            new("Hello", "Adele", false),
            new("Siffler", "Joe Dassin", true),
            new("Sans artiste", null, false)
        ]);

        Assert.Equal((5, 3), (report.Total, report.French));
        Assert.Equal(60, report.FrenchPercent, 3);
        Assert.Equal(new PlayRank(1, "ETE INDIEN", "joe dassin", 2), report.Titles[0]);
        Assert.Equal(4, report.Titles.Count);
        Assert.Equal(new[] { new PlayRank(1, "Joe Dassin", null, 3), new PlayRank(2, "Adele", null, 1) }, report.Artists);
    }

    [Fact]
    public void AnEmptyPeriodHasNoShareAndTheTopIsLimited()
    {
        Assert.Equal(0, PlayStatistics.Compute([]).FrenchPercent);
        var report = PlayStatistics.Compute([new("A", "x", false), new("B", "y", false)], top: 1);
        Assert.Equal("A", Assert.Single(report.Titles).Name);
        Assert.Single(report.Artists);
    }

    [Theory]
    [InlineData("fre", true)]
    [InlineData("FRA", true)]
    [InlineData("fr", true)]
    [InlineData("eng/fre", true)]
    [InlineData("Français", true)]
    [InlineData("eng", false)]
    [InlineData("frr", false)]
    [InlineData("", false)]
    public void TlanValuesAreRecognised(string value, bool french) =>
        Assert.Equal(french, FrenchTrack.IsFrenchLanguage([value]));

    [Fact]
    public async Task StatisticsReadTheCurrentRootCategoryAndFrenchTag()
    {
        var (database, media) = await StudioAsync();
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(folder.FullName, "studio.db")};Pooling=False"))
        {
            connection.Open();
            connection.Execute("""
                INSERT INTO category(name, color, parent_id)
                SELECT 'Variété', '#52E1BE', id FROM category WHERE name = 'Musiques' AND parent_id IS NULL;
                UPDATE media SET category_id = last_insert_rowid();
                """);
        }
        var asRun = new AsRunRepository(database);
        long id = (await media.ListAsync(default))[0].Id;
        await asRun.AppendAsync(
        [
            Play("avant", Start.AddTicks(-1), id), Play("un", Start, id), Play("sans média", Start.AddMinutes(1), null),
            Play("après", Start.AddDays(1), id)
        ], default);
        var music = (await asRun.RootCategoriesAsync(default)).Single(category => category.Name == "Musiques");

        var before = Assert.Single(await asRun.ReadStatisticsAsync(Start, Start.AddDays(1), default));
        Assert.Equal(("un", (long?)music.Id, false), (before.Title, before.CategoryId, before.French));

        Assert.Equal(1, await media.SetTagAsync([id, 999], FrenchTrack.Tag, true, default));
        Assert.True(Assert.Single(await asRun.ReadStatisticsAsync(Start, Start.AddDays(1), default)).French);
    }

    [Fact]
    public async Task MarkingASelectionKeepsTheOtherTags()
    {
        var (_, media) = await StudioAsync();
        long id = (await media.ListAsync(default))[0].Id;
        await media.SaveTagsAsync(id, ["Été"], default);

        Assert.Equal(1, await media.SetTagAsync([id], "fr", true, default));
        Assert.Equal(0, await media.SetTagAsync([id], FrenchTrack.Tag, true, default));
        Assert.Equal(["fr", "Été"], (await media.ListAsync(default))[0].Tags.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(1, await media.SetTagAsync([id], FrenchTrack.Tag, false, default));
        Assert.Equal(["Été"], (await media.ListAsync(default))[0].Tags);
    }

    [Fact]
    public async Task AFrenchTlanFrameTagsTheMediaAtItsFirstAnalysisOnly()
    {
        string path = Path.Combine(folder.FullName, "titre.wav");
        WriteWave(path);
        using (var file = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true);
            TagLib.Id3v2.TextInformationFrame.Get(id3, "TLAN", true).Text = ["fre"];
            file.Save();
        }
        var embedded = EmbeddedMetadata.Read(path, default);
        Assert.True(embedded.French);

        var (_, media) = await StudioAsync(path);
        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, null, embedded, default);
        var item = (await media.ListAsync(default))[0];
        Assert.Equal([FrenchTrack.Tag], item.Tags);

        // Retrait à la main : un nouveau passage du fichier ne le remet pas.
        await media.SetTagAsync([item.Id], FrenchTrack.Tag, false, default);
        await media.SaveBatchAsync([item], default);
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)), null, embedded, default);
        Assert.Empty((await media.ListAsync(default))[0].Tags);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        folder.Delete(true);
    }

    private async Task<(StudioDatabase Database, MediaRepository Media)> StudioAsync(string? path = null)
    {
        var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new MediaItem(0, path ?? Path.Combine(folder.FullName, "a.mp3"), "Titre", "Artiste",
            null, null, null, TimeSpan.FromMinutes(3).Ticks, null)], default);
        return (database, media);
    }

    private static AsRunEntry Play(string title, DateTimeOffset at, long? mediaId) =>
        new(title, at.UtcTicks, "DeckA", mediaId, null, null, title, "Artiste");

    private static void WriteWave(string path)
    {
        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        writer.Write("RIFF"u8);
        writer.Write(36 + 8000);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(8000);
        writer.Write((short)1);
        writer.Write((short)8);
        writer.Write("data"u8);
        writer.Write(8000);
        writer.Write(new byte[8000]);
    }
}
