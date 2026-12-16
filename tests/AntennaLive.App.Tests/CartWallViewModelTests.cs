using System.Runtime.InteropServices;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartWallViewModelTests : IDisposable
{
    private const int DefaultFade = 14_400; // 300 ms
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private StudioDatabase? database;
    private Player Lane => players[PlayerId.WallA];

    private async Task<CartWallViewModel> OpenAsync(bool online = true)
    {
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var model = new CartWallViewModel(new CartWallRepository(database), players, () => online,
            new CartWallPreferences(new SettingRepository(database)));
        await model.LoadAsync();
        return model;
    }

    // Un vrai fichier : les modes se vérifient sur le moteur, en comptant des trames rendues et non du temps réel.
    private async Task<long> AddMediaAsync(string title, double seconds = 5)
    {
        string path = Path.Combine(directory.FullName, title + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            var samples = Enumerable.Repeat(.25f, (int)(seconds * Player.SampleRate) * 2).ToArray();
            writer.WriteSamples(samples, 0, samples.Length);
        }
        var media = new MediaRepository(database!);
        await media.SaveBatchAsync([new(0, path, title, null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    private async Task<CartWallViewModel> WithSoundsAsync(CartButtonMode mode, double seconds = 5)
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("A", seconds));
        await model.DropAsync(model.Buttons[1], await AddMediaAsync("B", seconds));
        await model.SetModeAsync(model.Buttons[0], mode);
        return model;
    }

    private float[] Render(int frames)
    {
        var output = new float[2 * frames];
        Lane.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        return output;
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
    public async Task DroppingATitleFillsTheCellAndSurvivesRestart()
    {
        var model = await OpenAsync();
        long id = await AddMediaAsync("Jingle");

        await model.DropAsync(model.Buttons[7], id);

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
    public async Task ClearingEmptiesTheCellAndItsMode()
    {
        var model = await WithSoundsAsync(CartButtonMode.Loop);
        await model.ClearAsync(model.Buttons[0]);
        Assert.True(model.Buttons[0].IsEmpty);
        Assert.Equal(string.Format(CartWallText.Cleared, 1), model.Status);

        var restarted = await OpenAsync();
        Assert.True(restarted.Buttons[0].IsEmpty);
        Assert.False(restarted.Buttons[1].IsEmpty);
        await restarted.DropAsync(restarted.Buttons[0], await AddMediaAsync("C"));
        Assert.Equal(CartButtonMode.OneShot, restarted.Buttons[0].Mode);
    }

    [Fact]
    public async Task ModeIsStoredPerCellAndKeptWhenTheSoundChanges()
    {
        var model = await WithSoundsAsync(CartButtonMode.Loop);
        Assert.True(model.Buttons[0].IsLoop);
        Assert.False(model.Buttons[1].IsLoop);

        await model.DropAsync(model.Buttons[0], await AddMediaAsync("C"));
        Assert.Equal(CartButtonMode.Loop, model.Buttons[0].Mode);

        var restarted = await OpenAsync();
        Assert.Equal(CartButtonMode.Loop, restarted.Buttons[0].Mode);
        Assert.Equal(CartButtonMode.OneShot, restarted.Buttons[1].Mode);
    }

    [Fact]
    public async Task APlayingCellCannotBeClearedOrReplaced()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.PressAsync(model.Buttons[0]);
        Render(100);

        await model.ClearAsync(model.Buttons[0]);
        Assert.Equal(CartWallText.CellPlaying, model.Status);
        Assert.False(model.Buttons[0].IsEmpty);

        await model.DropAsync(model.Buttons[0], await AddMediaAsync("C"));
        Assert.Equal(CartWallText.CellPlaying, model.Status);
        Assert.Equal("A", model.Buttons[0].Title);
    }

    [Fact]
    public async Task OneShotPlaysOnceAndIgnoresAPressWhilePlaying()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);

        await model.PressAsync(model.Buttons[0]);
        Render(100);
        Assert.Equal(200, Lane.Snapshot.Frames);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
    }

    [Fact]
    public async Task ToggleStopsWithAFadeOnTheSecondPress()
    {
        var model = await WithSoundsAsync(CartButtonMode.Toggle);
        await model.PressAsync(model.Buttons[0]);
        Render(100);

        await model.PressAsync(model.Buttons[0]);
        var ramp = Render(DefaultFade / 2);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        Assert.True(ramp[0] > ramp[^2]);
        Assert.True(ramp[^2] > 0);

        Render(DefaultFade);
        Assert.Equal(PlayerState.Played, Lane.Snapshot.State);
    }

    [Fact]
    public async Task LoopKeepsPlayingPastTheFileEndAndStopsOnTheNextPress()
    {
        var model = await WithSoundsAsync(CartButtonMode.Loop, seconds: 0.1);
        await model.PressAsync(model.Buttons[0]);
        Render(Player.SampleRate / 4);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        Assert.Equal(0, Lane.Snapshot.Underruns);

        await model.PressAsync(model.Buttons[0]);
        // L'anneau de décodage ne contient que 0,5 s : on laisse le décodeur le regarnir entre deux blocs.
        for (int attempt = 0; attempt < 1000 && Lane.Snapshot.State != PlayerState.Played; attempt++)
        {
            Render(480);
            await Task.Delay(2);
        }
        Assert.Equal(PlayerState.Played, Lane.Snapshot.State);
    }

    [Fact]
    public async Task OneShotEndsAtTheEndOfTheFileWhereLoopWouldNot()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot, seconds: 0.1);
        await model.PressAsync(model.Buttons[0]);
        Render(Player.SampleRate / 4);
        Assert.Equal(PlayerState.Played, Lane.Snapshot.State);
    }

    [Fact]
    public async Task RestartPlaysAgainFromTheBeginningWhileFadingTheOldOne()
    {
        var model = await WithSoundsAsync(CartButtonMode.Restart);
        await model.PressAsync(model.Buttons[0]);
        Render(2000);

        await model.PressAsync(model.Buttons[0]);
        var output = Render(100);
        Assert.Equal(100, Lane.Snapshot.Frames);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        Assert.True(output[0] > .25f); // le nouveau son à pleine puissance plus la queue de l'ancien
    }

    [Fact]
    public async Task PressingAnotherCellReplacesTheSoundWithAFade()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        await model.PressAsync(model.Buttons[1]);
        var output = Render(DefaultFade + 100);

        Assert.Same(model.Buttons[1].Display, Lane.Snapshot.Display);
        Assert.Equal(.5f, output[0], 3);
        Assert.Equal(.25f, output[^2], 3);
        model.Refresh();
        Assert.True(model.Buttons[1].IsPlaying);
        Assert.False(model.Buttons[0].IsPlaying);
    }

    [Fact]
    public async Task StopUsesTheFadeAndAZeroFadeIsAHardStop()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        model.Stop();
        Render(100);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        Render(DefaultFade);
        Assert.Equal(PlayerState.Played, Lane.Snapshot.State);

        await model.ApplyStopFadeAsync(0);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        model.Stop();
        Render(10);
        Assert.Equal(PlayerState.Loaded, Lane.Snapshot.State);
    }

    [Fact]
    public async Task StopFadeIsBoundedAndPersistsAcrossRestart()
    {
        var model = await OpenAsync();
        Assert.Equal(CartWallPreferences.DefaultStopFadeMilliseconds, model.StopFadeMilliseconds);

        await model.ApplyStopFadeAsync(6000);
        Assert.Equal(CartWallText.InvalidFade, model.Status);
        Assert.Equal(300, model.StopFadeMilliseconds);

        await model.ApplyStopFadeAsync(750);
        Assert.Equal(750, model.StopFadeMilliseconds);
        var restarted = await OpenAsync();
        Assert.Equal(750, restarted.StopFadeMilliseconds);
    }

    [Fact]
    public async Task PressingWithoutOutputExplainsInsteadOfTouchingTheLane()
    {
        var model = await OpenAsync(online: false);
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("Jingle"));

        await model.PressAsync(model.Buttons[0]);
        Assert.Equal(CartWallText.Offline, model.Status);
        Assert.Equal(PlayerState.Empty, Lane.Snapshot.State);
        model.Refresh();
        Assert.False(model.IsOnline);
    }

    [Fact]
    public async Task AMissingFileReportsAnErrorWithoutTouchingTheLane()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        File.Delete(Path.Combine(directory.FullName, "A.wav"));
        await model.PressAsync(model.Buttons[0]);
        Assert.Equal(CartWallText.FileError, model.Status);
        Assert.Equal(PlayerState.Empty, Lane.Snapshot.State);
    }

    public void Dispose()
    {
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        directory.Delete(true);
    }
}
