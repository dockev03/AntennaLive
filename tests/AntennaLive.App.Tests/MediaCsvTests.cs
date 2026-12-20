using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Import et export CSV de la médiathèque (MED-24).</summary>
public sealed class MediaCsvTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static MediaItem Track(long id, string title, string? artist = "Artiste", string path = "") =>
        new(id, path.Length > 0 ? path : $"/music/{id}.mp3", title, artist, "Album", 1985, "Pop", TimeSpan.FromSeconds(200).Ticks, 1)
        {
            Bpm = 120,
            Isrc = "FRZ039800212",
            Tags = ["slow", "été"]
        };

    private static readonly Category[] Categories =
    [
        new(1, null, "Musiques", null), new(2, 1, "Francophones", null), new(3, null, "Jingles", null),
        new(4, null, "Francophones", null), new(5, 3, "Mix", null), new(6, 1, "Mix", null)
    ];

    private static MediaCsvTable Table(string text) => MediaCsv.Parse(text);

    [Fact]
    public void ExportThenParseKeepsEveryValueIncludingQuotesAndLineBreaks()
    {
        var item = Track(7, "Titre \"entre guillemets\"; avec\nretour", "Artiste, Jr");
        string csv = MediaCsv.Write([item], id => id == 1 ? "Musiques" : null);

        Assert.StartsWith(string.Join(';', MediaCsv.Columns), csv);
        var line = Assert.Single(Table(csv).Lines);
        Assert.Equal("7", line.Cell("id"));
        Assert.Equal(item.Title, line.Cell("title"));
        Assert.Equal(item.Artist, line.Cell("artist"));
        Assert.Equal("Musiques", line.Cell("category"));
        Assert.Equal("slow|été", line.Cell("tags"));
        Assert.Equal("120", line.Cell("bpm"));
        Assert.Equal("FR-Z03-98-00212", line.Cell("isrc"));
        Assert.Equal("200.0", line.Cell("duration_s"));
    }

    [Theory]
    [InlineData("=SUM(A1)")]
    [InlineData("+33 1 23")]
    [InlineData("-Z-")]
    [InlineData("@cmd")]
    public void ExportNeutralizesFormulasAndImportRestoresTheText(string title)
    {
        string csv = MediaCsv.Write([Track(1, title)], _ => null);

        Assert.Contains("\"'" + title + "\"", csv);
        Assert.Equal(title, Assert.Single(Table(csv).Lines).Cell("title"));
    }

    [Fact]
    public void ParseAcceptsCommaDelimiterBomAndBlankLines()
    {
        var table = Table("\uFEFFPath, Title\r\n\r\n\"/a,b.mp3\",\"Un, deux\"\r\n/c.mp3,Trois\r\n");

        Assert.Equal(["path", "title"], table.Header);
        Assert.Equal(2, table.Lines.Count);
        Assert.Equal("/a,b.mp3", table.Lines[0].Cell("path"));
        Assert.Equal("Un, deux", table.Lines[0].Cell("title"));
        Assert.Equal(4, table.Lines[1].Number);
    }

    [Fact]
    public void ParseRejectsAnUnterminatedQuote() =>
        Assert.Throws<FormatException>(() => Table("path;title\r\n/a.mp3;\"ouvert"));

    [Fact]
    public void PlanMatchesByPathIgnoringCaseAndSkipsUnchangedValues()
    {
        var items = new[] { Track(1, "Un"), Track(2, "Deux") };
        var plan = MediaCsvPlanner.Plan(Table(
            "path;title;artist;year;bpm;isrc;tags\r\n/MUSIC/1.mp3;Un;Artiste;1985;120;FR-Z03-98-00212;été|slow\r\n/music/2.mp3;Deux bis;;;;;\r\n"),
            items, Categories);

        Assert.Equal(1, plan.Unchanged);
        var update = Assert.Single(plan.Updates);
        Assert.Equal(2, update.Id);
        Assert.Equal("Deux bis", update.Title);
        Assert.Null(update.Artist);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void PlanUsesTheIdOnlyWhenThePathCellIsEmpty()
    {
        var items = new[] { Track(1, "Un") };
        var plan = MediaCsvPlanner.Plan(Table(
            "id;path;title\r\n1;;Par id\r\n1;/ailleurs/autre.mp3;Mauvais chemin\r\n"), items, Categories);

        Assert.Equal("Par id", Assert.Single(plan.Updates).Title);
        var issue = Assert.Single(plan.Issues);
        Assert.Equal((3, MediaCsvFinding.UnknownMedia), (issue.Row, issue.Finding));
        Assert.Equal(1, plan.Ignored);
    }

    [Fact]
    public void PlanReportsMissingKeysDuplicateRowsAndFilesWithoutKeyColumn()
    {
        var items = new[] { Track(1, "Un") };
        var plan = MediaCsvPlanner.Plan(Table("path;title\r\n;Sans clé\r\n/music/1.mp3;Premier\r\n/music/1.mp3;Second\r\n"),
            items, Categories);

        Assert.Equal("Premier", Assert.Single(plan.Updates).Title);
        Assert.Equal([MediaCsvFinding.MissingKey, MediaCsvFinding.DuplicateRow], plan.Issues.Select(i => i.Finding));

        var none = MediaCsvPlanner.Plan(Table("title\r\nUn\r\n"), items, Categories);
        Assert.Equal(MediaCsvFinding.NoKeyColumn, Assert.Single(none.Issues).Finding);
        Assert.Empty(none.Updates);
    }

    [Fact]
    public void PlanSkipsOnlyTheInvalidFieldAndKeepsTheRestOfTheRow()
    {
        var plan = MediaCsvPlanner.Plan(Table(
            "path;title;year;bpm;isrc;category\r\n/music/1.mp3;Nouveau;19x5;1000;pas-un-isrc;Inconnue\r\n"),
            [Track(1, "Un")], Categories);

        var update = Assert.Single(plan.Updates);
        Assert.Equal("Nouveau", update.Title);
        Assert.Null(update.Year);
        Assert.Null(update.Bpm);
        Assert.Null(update.Isrc);
        Assert.Null(update.CategoryId);
        Assert.Equal([MediaCsvFinding.InvalidYear, MediaCsvFinding.InvalidBpm, MediaCsvFinding.InvalidIsrc,
            MediaCsvFinding.UnknownCategory], plan.Issues.Select(i => i.Finding));
        Assert.All(plan.Issues, issue => Assert.True(issue.IsWarning));
    }

    [Fact]
    public void CategoriesAreMatchedByFullPathThenByUniqueName()
    {
        Assert.Equal(2, Assert.Single(MediaCsvPlanner.MatchCategory("musiques > francophones", Categories)).Id);
        Assert.Equal(3, Assert.Single(MediaCsvPlanner.MatchCategory("JINGLES", Categories)).Id);
        Assert.Equal(4, Assert.Single(MediaCsvPlanner.MatchCategory("Francophones", Categories)).Id);
        Assert.Equal(2, MediaCsvPlanner.MatchCategory("Mix", Categories).Count);
        Assert.Equal("Musiques > Francophones", MediaCsvPlanner.PathOf(2, Categories));
    }

    [Fact]
    public void PlanSetsTheTagsOnlyWhenTheySetDiffers()
    {
        var plan = MediaCsvPlanner.Plan(Table("path;tags\r\n/music/1.mp3;Noël| slow |noël\r\n"), [Track(1, "Un")], Categories);

        Assert.Equal(["Noël", "slow"], Assert.Single(plan.Updates).Tags);
    }

    [Fact]
    public async Task ApplyUpdatesAllFieldsAndTagsInOneTransactionAndIgnoresDeletedMedia()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var categories = new CategoryRepository(database);
        long jingles = await categories.AddAsync("Zèbres", null, "#112233", default);
        await media.SaveBatchAsync([Track(0, "Un") with { CategoryId = null }], default);
        long id = (await media.ListAsync(default)).Single().Id;

        var applied = await media.ApplyCsvAsync(
        [
            new MediaCsvUpdate(id)
            {
                Title = "Nouveau", Artist = "Autre", Year = 1999, CategoryId = jingles, Bpm = 140, Isrc = "FRZ039800299",
                Label = "Label", Composer = "Compositeur", Tags = ["rock"]
            },
            new MediaCsvUpdate(id + 100) { Title = "Fantôme" }
        ], default);

        Assert.Equal([id], applied);
        var item = Assert.Single(await media.ListAsync(default));
        Assert.Equal(("Nouveau", "Autre", 1999L, jingles), (item.Title, item.Artist, item.Year, item.CategoryId));
        Assert.Equal(("Album", "Pop"), (item.Album, item.Genre));
        Assert.Equal(140, item.BpmValue.Value);
        Assert.Equal(("FRZ039800299", "Label", "Compositeur"), (item.Isrc, item.Label, item.Composer));
        Assert.Equal(["rock"], item.Tags);
    }

    [Fact]
    public async Task ExportThenImportRoundTripLeavesTheLibraryUnchanged()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var categories = new CategoryRepository(database);
        long root = await categories.AddAsync("Zèbres", null, "#112233", default);
        await media.SaveBatchAsync([Track(0, "=Titre", "Artiste") with { CategoryId = root, Tags = ["a", "b"] }, Track(0, "Deux") with
        {
            Path = "/music/deux.mp3"
        }], default);
        var service = new MediaCsvService(media, categories);
        string file = Path.Combine(directory.FullName, "export.csv");

        Assert.Equal(2, await service.ExportAsync(file, [], default));
        var plan = await service.PreviewAsync(file, default);

        Assert.Empty(plan.Updates);
        Assert.Equal(2, plan.Unchanged);
        Assert.Empty(plan.Issues);
        Assert.Equal(0xEF, File.ReadAllBytes(file)[0]);
        Assert.Single(directory.GetFiles("export.csv"));
        Assert.Equal(1, await service.ExportAsync(file, [(await media.ListAsync(default))[0].Id], default));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }
}
