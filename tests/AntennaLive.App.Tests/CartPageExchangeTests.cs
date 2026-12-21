using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartPageExchangeTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    public void Dispose() => directory.Delete(true);

    private static CartPageCell Cell(int row, int column, string title, string? artist = "Radio", long seconds = 8,
        string? isrc = null, string? path = null, double gain = 0, string? color = null, int group = 0, bool ducks = false,
        CartButtonMode mode = CartButtonMode.OneShot, CartLane lane = CartLane.A) =>
        new(row, column, new CartPageMedia(title, artist, TimeSpan.FromSeconds(seconds).Ticks, isrc, path), mode, lane, group, gain, color, ducks);

    private static CartMediaCandidate Candidate(long id, string title, string? artist = "Radio", long seconds = 8,
        string? isrc = null, string path = "") =>
        new(id, path.Length == 0 ? Path.GetFullPath($"media-{id}.wav") : path, title, artist, TimeSpan.FromSeconds(seconds).Ticks, isrc);

    [Fact]
    public void SerializeThenParseKeepsEverySetting()
    {
        var page = new CartPageFile("Jingles", 4, 3,
            [Cell(1, 2, "Jingle é", "Artiste", 5, "FR-ABC-24-00001", "C:\\a.wav", -6.5, CartPalette.All[1].Hex, 3, true,
                CartButtonMode.Toggle, CartLane.C)]);
        var read = CartPageExchange.Parse(CartPageExchange.Serialize(page));
        Assert.Equal("Jingles", read.Name);
        Assert.Equal((4, 3), (read.Columns, read.Rows));
        var cell = Assert.Single(read.Cells);
        Assert.Equal(page.Cells[0], cell);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("{}")]
    [InlineData("""{"format":"autre","version":1,"name":"x","columns":2,"rows":2,"cells":[]}""")]
    [InlineData("""{"format":"antennalive.cartpage","version":2,"name":"x","columns":2,"rows":2,"cells":[]}""")]
    [InlineData("""{"format":"antennalive.cartpage","version":1,"name":"x","columns":0,"rows":2,"cells":[]}""")]
    [InlineData("""{"format":"antennalive.cartpage","version":1,"name":"x","columns":2,"rows":9,"cells":[]}""")]
    [InlineData("""{"format":"antennalive.cartpage","version":1,"name":" ","columns":2,"rows":2,"cells":[]}""")]
    [InlineData("""{"format":"antennalive.cartpage","version":1,"name":"x","columns":2,"rows":2,"cells":[{"mode":"inconnu"}]}""")]
    public void AnUnreadableOrUnsupportedFileIsRefused(string json) =>
        Assert.Throws<FormatException>(() => CartPageExchange.Parse(json));

    [Fact]
    public void PathComesFirstThenIsrcThenArtistAndTitle()
    {
        var byPath = Candidate(1, "Autre", "Autre", path: Path.GetFullPath("sons/jingle.wav"));
        var byIsrc = Candidate(2, "Zzz", "Zzz", isrc: "FRABC2400001");
        var byName = Candidate(3, "Jingle Matin", "Radio Test");
        var page = new CartPageFile("P", 3, 1,
        [
            Cell(0, 0, "Jingle Matin", "Radio Test", path: Path.GetFullPath("sons/jingle.wav")),
            Cell(0, 1, "Ailleurs", null, isrc: "FR-ABC-24-00001"),
            Cell(0, 2, "jingle matin", "RADIO test")
        ]);
        var plan = CartPageExchange.Plan(page, [byPath, byIsrc, byName]);
        Assert.Empty(plan.Issues);
        Assert.Equal([1L, 2L, 3L], plan.Assignments.Select(a => a.MediaId).ToArray());
    }

    [Fact]
    public void DurationSeparatesTwoTracksWithTheSameIdentityAndNothingIsGuessedOtherwise()
    {
        var short1 = Candidate(1, "Intro", seconds: 5);
        var long1 = Candidate(2, "Intro", seconds: 30);
        var plan = CartPageExchange.Plan(new CartPageFile("P", 2, 1,
            [Cell(0, 0, "Intro", seconds: 30), Cell(0, 1, "Intro", seconds: 120)]), [short1, long1]);
        Assert.Equal(2, Assert.Single(plan.Assignments).MediaId);
        var issue = Assert.Single(plan.Issues);
        Assert.Equal(CartPageFinding.Ambiguous, issue.Finding);

        var same = CartPageExchange.Plan(new CartPageFile("P", 1, 1, [Cell(0, 0, "Intro", seconds: 5)]),
            [Candidate(1, "Intro", seconds: 5), Candidate(2, "Intro", seconds: 6)]);
        Assert.Equal(CartPageFinding.Ambiguous, Assert.Single(same.Issues).Finding);
    }

    [Fact]
    public void UnknownOutOfGridInvalidAndDuplicateCellsAreReportedNotImported()
    {
        var plan = CartPageExchange.Plan(new CartPageFile("P", 2, 2,
        [
            Cell(0, 0, "Connu"),
            Cell(0, 0, "Connu"),
            Cell(0, 1, "Inconnu"),
            Cell(5, 0, "Connu"),
            Cell(1, 0, "Connu", gain: 40),
            Cell(1, 1, "Connu", color: "#123456"),
            Cell(1, 1, "Connu", group: 9)
        ]), [Candidate(1, "Connu")]);
        Assert.Single(plan.Assignments);
        Assert.Equal(
            [CartPageFinding.DuplicateCell, CartPageFinding.NotFound, CartPageFinding.OutsideGrid,
             CartPageFinding.InvalidSettings, CartPageFinding.InvalidSettings, CartPageFinding.InvalidSettings],
            plan.Issues.Select(i => i.Finding).ToArray());
    }

    private async Task<(CartWallRepository Wall, MediaRepository Media, long Presenter)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var wall = new CartWallRepository(database);
        return (wall, new MediaRepository(database), (await wall.ListPresentersAsync(default)).First().Id);
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string title)
    {
        await media.SaveBatchAsync([new(0, Path.Combine(Path.GetTempPath(), title + ".wav"), title, "Radio", null, null, null,
            TimeSpan.FromSeconds(8).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    [Fact]
    public async Task ExportThenImportRebuildsTheSamePageUnderANewName()
    {
        var (wall, media, presenter) = await OpenAsync();
        var page = (await wall.ListPagesAsync(presenter, default)).Single();
        long id = await AddMediaAsync(media, "Jingle");
        await wall.AssignAsync(page.Id, 0, 1, id, default);
        await wall.SetModeAsync(page.Id, 0, 1, CartButtonMode.Loop, default);
        await wall.SetLaneAsync(page.Id, 0, 1, CartLane.B, default);
        await wall.SetExclusiveGroupAsync(page.Id, 0, 1, 2, default);
        await wall.SetGainAsync(page.Id, 0, 1, -3, default);
        await wall.SetColorAsync(page.Id, 0, 1, CartPalette.All[2].Hex, default);
        await wall.SetDucksAsync(page.Id, 0, 1, true, default);

        var file = CartPageExchange.Parse(CartPageExchange.Serialize((await wall.ExportPageAsync(page.Id, default))!));
        var plan = CartPageExchange.Plan(file, await wall.ListCandidatesAsync(default));
        var imported = await wall.ImportPageAsync(presenter, plan, default);

        Assert.Equal("Jingles (2)", imported.Name);
        Assert.Equal((page.Columns, page.Rows), (imported.Columns, imported.Rows));
        var slot = Assert.Single(await wall.ListButtonsAsync(imported.Id, default));
        Assert.Equal((0, 1, id), (slot.Row, slot.Column, slot.MediaId));
        Assert.Equal((CartButtonMode.Loop, CartLane.B, 2, -3d, true),
            (slot.Mode, slot.Lane, slot.ExclusiveGroup, slot.GainDb, slot.Ducks));
        Assert.Equal(CartPalette.All[2].Hex, slot.Color);
        Assert.Single(await wall.ListButtonsAsync(page.Id, default)); // la page d'origine n'a pas bougé
        var third = await wall.ImportPageAsync(presenter, plan, default);
        Assert.Equal("Jingles (3)", third.Name);
    }

    [Fact]
    public async Task ImportIsAllOrNothing()
    {
        var (wall, media, presenter) = await OpenAsync();
        long id = await AddMediaAsync(media, "Jingle");
        var layout = new CartGridLayout(2, 2);
        var bad = new CartPageImportPlan("Cassée", layout,
        [
            new(0, 0, id, CartButtonMode.OneShot, CartLane.A, 0, 0, null, false),
            new(7, 7, id, CartButtonMode.OneShot, CartLane.A, 0, 0, null, false)
        ], []);
        await Assert.ThrowsAsync<ArgumentException>(() => wall.ImportPageAsync(presenter, bad, default));
        Assert.DoesNotContain(await wall.ListPagesAsync(presenter, default), p => p.Name == "Cassée");
    }
}
