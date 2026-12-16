using AntennaLive.Audio;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartWallViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private StudioDatabase? database;

    private async Task<CartWallViewModel> OpenAsync(bool online = true)
    {
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var model = new CartWallViewModel(new CartWallRepository(database), players, () => online);
        await model.LoadAsync();
        return model;
    }

    private async Task<long> AddMediaAsync(string title)
    {
        var media = new MediaRepository(database!);
        await media.SaveBatchAsync([new(0, title + ".wav", title, null, null, null, null, TimeSpan.FromSeconds(5).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    [Fact]
    public async Task OpeningShowsTheDefaultPageAsASixByFourGrid()
    {
        var model = await OpenAsync();
        var page = Assert.Single(model.Pages);
        Assert.Same(page, model.SelectedPage);
        Assert.Equal(6, model.Columns);
        Assert.Equal(4, model.Rows);
        Assert.Equal(24, model.Buttons.Count);
        Assert.All(model.Buttons, button => Assert.True(button.IsEmpty));
        Assert.Equal(new[] { 1, 2, 3 }, model.Buttons.Take(3).Select(b => b.Number).ToArray());
        Assert.Equal(string.Format(CartWallText.PageLabel, 1, 1), model.PageLabel);
    }

    [Fact]
    public async Task PagesCanBeAddedRenamedResizedAndDeleted()
    {
        var model = await OpenAsync();
        await model.AddPageAsync("Beds");
        Assert.Equal("Beds", model.SelectedPage!.Name);
        Assert.Equal(string.Format(CartWallText.PageLabel, 2, 2), model.PageLabel);

        await model.AddPageAsync(null);
        Assert.Equal(string.Format(CartWallText.DefaultPageName, 3), model.SelectedPage!.Name);

        await model.ResizeAsync(3, 2);
        Assert.Equal(6, model.Buttons.Count);
        Assert.Equal((3, 2), (model.Columns, model.Rows));

        await model.RenamePageAsync("  Effets ");
        Assert.Equal("Effets", model.SelectedPage!.Name);

        await model.DeletePageAsync();
        Assert.Equal(2, model.Pages.Count);
        Assert.Equal(string.Format(CartWallText.PageLabel, 2, 2), model.PageLabel);

        var restarted = await OpenAsync();
        Assert.Equal(new[] { "Jingles", "Beds" }, restarted.Pages.Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task InvalidEditsReportAStatusAndChangeNothing()
    {
        var model = await OpenAsync();
        await model.ResizeAsync(0, 4);
        Assert.Equal(CartWallText.InvalidGrid, model.Status);
        Assert.Equal(24, model.Buttons.Count);

        await model.RenamePageAsync("   ");
        Assert.Equal(CartWallText.InvalidName, model.Status);
        Assert.Equal("Jingles", model.SelectedPage!.Name);

        await model.DeletePageAsync();
        Assert.Equal(CartWallText.LastPage, model.Status);
        Assert.Single(model.Pages);
    }

    [Fact]
    public async Task AssigningNeedsASelectedCellThenFillsItAndSurvivesRestart()
    {
        var model = await OpenAsync();
        long id = await AddMediaAsync("Jingle");

        await model.AssignAsync(id);
        Assert.Equal(CartWallText.SelectCell, model.Status);

        model.IsAssigning = true;
        await model.PressAsync(model.Buttons[7]);
        Assert.True(model.Buttons[7].IsSelected);
        await model.AssignAsync(id);

        var button = model.Buttons[7];
        Assert.False(button.IsEmpty);
        Assert.Equal("Jingle", button.Title);
        Assert.Equal("0:05", button.TimeText);
        Assert.Equal(string.Format(CartWallText.Assigned, "Jingle", 8), model.Status);

        var restarted = await OpenAsync();
        Assert.Equal("Jingle", restarted.Buttons[7].Title);
        Assert.True(restarted.Buttons[6].IsEmpty);
    }

    [Fact]
    public async Task AssignModeSelectsInsteadOfPlayingAndClearsTheSelectionWhenLeft()
    {
        var model = await OpenAsync();
        model.IsAssigning = true;
        await model.PressAsync(model.Buttons[0]);
        await model.PressAsync(model.Buttons[1]);
        Assert.False(model.Buttons[0].IsSelected);
        Assert.True(model.Buttons[1].IsSelected);
        Assert.Equal(PlayerState.Empty, players[PlayerId.WallA].Snapshot.State);

        model.IsAssigning = false;
        Assert.Null(model.SelectedButton);
        Assert.False(model.Buttons[1].IsSelected);
    }

    [Fact]
    public async Task PressingWithoutOutputExplainsInsteadOfTouchingTheLane()
    {
        var model = await OpenAsync(online: false);
        long id = await AddMediaAsync("Jingle");
        model.IsAssigning = true;
        await model.PressAsync(model.Buttons[0]);
        await model.AssignAsync(id);
        model.IsAssigning = false;

        await model.PressAsync(model.Buttons[0]);
        Assert.Equal(CartWallText.Offline, model.Status);
        Assert.Equal(PlayerState.Empty, players[PlayerId.WallA].Snapshot.State);
        model.Refresh();
        Assert.False(model.IsOnline);
    }

    public void Dispose()
    {
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        directory.Delete(true);
    }
}
