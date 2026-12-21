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
    public async Task ExportingThenImportingAPageAddsANewPageAndLeavesTheOpenOneAlone()
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("A"));
        await model.SetGainAsync(model.Buttons[0], -6);
        string file = Path.Combine(directory.FullName, "page" + CartPageExchange.Extension);

        await model.ExportPageAsync(file);
        Assert.True(File.Exists(file));
        var plan = await model.PreviewImportAsync(file);
        Assert.NotNull(plan);
        Assert.Single(plan!.Assignments);
        await model.ApplyImportAsync(plan);

        Assert.Equal(2, model.Pages.Count);
        Assert.Equal("Jingles (2)", model.SelectedPage!.Name);
        Assert.Equal("A", model.Buttons[0].Title);
        Assert.Equal(-6, model.Buttons[0].Slot!.GainDb);
        model.SelectedPage = model.Pages[0];
        await model.PageTask;
        Assert.Equal("A", model.Buttons[0].Title);
    }

    [Fact]
    public async Task ImportIsRefusedWhileLockedAndAnUnreadableFileChangesNothing()
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("A"));
        string file = Path.Combine(directory.FullName, "page" + CartPageExchange.Extension);
        await model.ExportPageAsync(file);
        var plan = await model.PreviewImportAsync(file);

        model.SetLocked(true);
        await model.ApplyImportAsync(plan!);
        Assert.Single(model.Pages);
        Assert.Null(await model.PreviewImportAsync(file));
        model.SetLocked(false);

        string broken = Path.Combine(directory.FullName, "broken.alpage");
        await File.WriteAllTextAsync(broken, "pas une page");
        Assert.Null(await model.PreviewImportAsync(broken));
        Assert.Single(model.Pages);
        Assert.NotEmpty(model.Status);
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

    // CW-07, CW-12 : les quatre voies avancent ensemble, comme dans le rendu réel.
    private void RenderLanes(int frames)
    {
        var output = new float[2 * frames];
        foreach (var lane in CartLanes.All)
            players[CartLanes.Player(lane)].Read(MemoryMarshal.AsBytes(output.AsSpan()));
    }

    private PlayerState State(CartLane lane) => players[CartLanes.Player(lane)].Snapshot.State;

    private async Task<CartWallViewModel> WithLanesAsync(params (CartLane Lane, int Group)[] cells)
    {
        var model = await OpenAsync();
        for (int i = 0; i < cells.Length; i++)
        {
            await model.DropAsync(model.Buttons[i], await AddMediaAsync("S" + i));
            await model.SetLaneAsync(model.Buttons[i], cells[i].Lane);
            await model.SetExclusiveGroupAsync(model.Buttons[i], cells[i].Group);
        }
        return model;
    }

    [Fact]
    public async Task EachCellPlaysOnItsOwnLaneAndTheLanesPlayTogether()
    {
        var model = await WithLanesAsync((CartLane.A, 0), (CartLane.B, 0), (CartLane.D, 0));
        Assert.Equal("B", model.Buttons[1].Badge);

        await model.PressAsync(model.Buttons[0]);
        await model.PressAsync(model.Buttons[1]);
        await model.PressAsync(model.Buttons[2]);
        RenderLanes(DefaultFade + 100);

        Assert.Equal(PlayerState.Playing, State(CartLane.A));
        Assert.Equal(PlayerState.Playing, State(CartLane.B));
        Assert.Equal(PlayerState.Empty, State(CartLane.C));
        Assert.Equal(PlayerState.Playing, State(CartLane.D));
        Assert.Same(model.Buttons[1].Display, players[PlayerId.WallB].Snapshot.Display);
        model.Refresh();
        Assert.All(model.Buttons.Take(3), button => Assert.True(button.IsPlaying));
        Assert.Equal([true, true, false, true], model.Lanes.Select(lane => lane.IsPlaying).ToArray());
    }

    [Fact]
    public async Task APressOnAnotherLaneDoesNotCancelAStartStillOpeningItsFile()
    {
        var model = await WithLanesAsync((CartLane.A, 0), (CartLane.B, 0));
        var first = model.PressAsync(model.Buttons[0]);
        var second = model.PressAsync(model.Buttons[1]);
        await Task.WhenAll(first, second);
        RenderLanes(100);

        Assert.Equal(PlayerState.Playing, State(CartLane.A));
        Assert.Equal(PlayerState.Playing, State(CartLane.B));
    }

    [Fact]
    public async Task StartingACellStopsTheSameGroupOnTheOtherLanesWithTheStopFade()
    {
        var model = await WithLanesAsync((CartLane.A, 1), (CartLane.B, 1), (CartLane.C, 2), (CartLane.D, 0));
        await model.PressAsync(model.Buttons[0]);
        await model.PressAsync(model.Buttons[2]);
        await model.PressAsync(model.Buttons[3]);
        RenderLanes(100);

        await model.PressAsync(model.Buttons[1]);
        RenderLanes(DefaultFade / 2);
        Assert.Equal(PlayerState.Playing, State(CartLane.A)); // fondu en cours, pas de coupe sèche
        RenderLanes(DefaultFade);

        Assert.Equal(PlayerState.Played, State(CartLane.A));
        Assert.Equal(PlayerState.Playing, State(CartLane.B));
        Assert.Equal(PlayerState.Playing, State(CartLane.C)); // autre groupe
        Assert.Equal(PlayerState.Playing, State(CartLane.D)); // sans groupe
    }

    [Fact]
    public async Task CellsWithoutAGroupNeverStopEachOther()
    {
        var model = await WithLanesAsync((CartLane.A, 0), (CartLane.B, 0));
        await model.PressAsync(model.Buttons[0]);
        RenderLanes(100);
        await model.PressAsync(model.Buttons[1]);
        RenderLanes(DefaultFade + 100);
        Assert.Equal(PlayerState.Playing, State(CartLane.A));
        Assert.Equal(PlayerState.Playing, State(CartLane.B));
    }

    [Fact]
    public async Task TheGroupAlsoStopsASoundStartedFromAnotherPageOrBeforeReopening()
    {
        var model = await WithLanesAsync((CartLane.A, 3));
        await model.AddPageAsync("Beds");
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("Bed"));
        await model.SetLaneAsync(model.Buttons[0], CartLane.C);
        await model.SetExclusiveGroupAsync(model.Buttons[0], 3);
        await model.PressAsync(model.Buttons[0]);
        RenderLanes(100);
        model.Close();

        var reopened = await OpenAsync();
        Assert.Equal("Jingles", reopened.SelectedPage!.Name);
        await reopened.PressAsync(reopened.Buttons[0]);
        RenderLanes(DefaultFade + 100);

        Assert.Equal(PlayerState.Played, State(CartLane.C));
        Assert.Equal(PlayerState.Playing, State(CartLane.A));
    }

    [Fact]
    public async Task ANewerPressInTheGroupLeavesOnlyItsOwnSoundPlaying()
    {
        var model = await WithLanesAsync((CartLane.A, 1), (CartLane.B, 1));
        // Que le premier départ soit encore en ouverture (annulé) ou déjà parti (arrêté par le groupe), il ne reste
        // à la fin que le son le plus récent.
        var first = model.PressAsync(model.Buttons[0]);
        var second = model.PressAsync(model.Buttons[1]);
        await Task.WhenAll(first, second);
        RenderLanes(DefaultFade + 100);

        Assert.NotEqual(PlayerState.Playing, State(CartLane.A));
        Assert.Equal(PlayerState.Playing, State(CartLane.B));
    }

    [Fact]
    public async Task OneShotStillIgnoresAPressOnItsOwnLane()
    {
        var model = await WithLanesAsync((CartLane.C, 2));
        await model.PressAsync(model.Buttons[0]);
        RenderLanes(100);
        await model.PressAsync(model.Buttons[0]);
        RenderLanes(100);
        Assert.Equal(200, players[PlayerId.WallC].Snapshot.Frames);
    }

    [Fact]
    public async Task StoppingALaneLeavesTheOthersAndStopAllStopsTheFour()
    {
        var model = await WithLanesAsync((CartLane.A, 0), (CartLane.B, 0), (CartLane.C, 0), (CartLane.D, 0));
        foreach (var button in model.Buttons.Take(4))
            await model.PressAsync(button);
        RenderLanes(100);

        model.StopLane(CartLane.B);
        RenderLanes(DefaultFade + 100);
        Assert.Equal(PlayerState.Played, State(CartLane.B));
        Assert.Equal(PlayerState.Playing, State(CartLane.A));

        model.Stop();
        Assert.Equal("", model.Status);
        // L'anneau de décodage ne contient que 0,5 s : on laisse les décodeurs le regarnir entre deux blocs.
        for (int attempt = 0; attempt < 1000 && CartLanes.All.Any(lane => State(lane) == PlayerState.Playing); attempt++)
        {
            RenderLanes(480);
            await Task.Delay(2);
        }
        Assert.All(CartLanes.All, lane => Assert.NotEqual(PlayerState.Playing, State(lane)));
    }

    [Fact]
    public async Task LaneAndGroupCannotChangeWhileTheCellPlays()
    {
        var model = await WithLanesAsync((CartLane.B, 1));
        await model.PressAsync(model.Buttons[0]);
        RenderLanes(100);

        await model.SetLaneAsync(model.Buttons[0], CartLane.D);
        Assert.Equal(CartWallText.CellPlaying, model.Status);
        await model.SetExclusiveGroupAsync(model.Buttons[0], 4);
        Assert.Equal(CartWallText.CellPlaying, model.Status);
        Assert.Equal((CartLane.B, 1), (model.Buttons[0].Lane, model.Buttons[0].ExclusiveGroup));

        var restarted = await OpenAsync();
        Assert.Equal((CartLane.B, 1), (restarted.Buttons[0].Lane, restarted.Buttons[0].ExclusiveGroup));
        Assert.Equal(string.Format(CartWallText.LaneAndGroupBadge, "B", 1), restarted.Buttons[0].Badge);
    }

    [Fact]
    public async Task TheFooterShowsEachLaneWithItsOutput()
    {
        var model = await OpenAsync();
        model.Refresh();
        Assert.Equal(["A", "B", "C", "D"], model.Lanes.Select(lane => lane.Letter).ToArray());
        Assert.Equal(CartLanes.All.Select(lane =>
        {
            int left = players.Routing[CartLanes.Player(lane)];
            return string.Format(CartWallText.LaneOutput, lane, left, left + 1);
        }).ToArray(), model.Lanes.Select(lane => lane.Output).ToArray());
        Assert.Equal(string.Format(CartWallText.LaneOutput, "B", 7, 8), model.Lanes[1].Output);
    }

    [Fact]
    public async Task OpeningShowsTheStudioProfileAndEachProfileKeepsItsOwnPages()
    {
        var model = await OpenAsync();
        Assert.Equal("Studio", Assert.Single(model.Presenters).Name);
        Assert.Same(model.Presenters[0], model.SelectedPresenter);

        await model.AddPresenterAsync("Marie");
        Assert.Equal("Marie", model.SelectedPresenter!.Name);
        Assert.Equal(new[] { string.Format(CartWallText.DefaultPageName, 1) }, model.Pages.Select(p => p.Name).ToArray());
        await model.AddPageAsync("Beds");
        Assert.Equal(2, model.Pages.Count);

        model.SelectedPresenter = model.Presenters[0];
        await model.PresenterTask;
        Assert.Equal(new[] { "Jingles" }, model.Pages.Select(p => p.Name).ToArray());
        Assert.Equal(string.Format(CartWallText.PageLabel, 1, 1), model.PageLabel);
        Assert.Equal(24, model.Buttons.Count);
    }

    [Fact]
    public async Task EachProfileHasItsOwnCellsAndTheOpenProfileIsRememberedAfterARestart()
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("Studio"));
        await model.AddPresenterAsync("Marie");
        Assert.True(model.Buttons[0].IsEmpty);
        await model.DropAsync(model.Buttons[0], await AddMediaAsync("Marie"));
        model.Close();

        var restarted = await OpenAsync();
        Assert.Equal("Marie", restarted.SelectedPresenter!.Name);
        Assert.Equal("Marie", restarted.Buttons[0].Title);

        restarted.SelectedPresenter = restarted.Presenters[0];
        await restarted.PresenterTask;
        Assert.Equal("Studio", restarted.Buttons[0].Title);
        restarted.Close();

        var third = await OpenAsync();
        Assert.Equal("Studio", third.SelectedPresenter!.Name);
    }

    [Fact]
    public async Task ProfilesCanBeRenamedAndDeletedAndInvalidNamesChangeNothing()
    {
        var model = await OpenAsync();
        await model.AddPresenterAsync("Marie");
        await model.AddPresenterAsync("marie");
        Assert.Equal(CartWallText.InvalidProfileName, model.Status);
        Assert.Equal(2, model.Presenters.Count);
        await model.AddPresenterAsync("   ");
        Assert.Equal(CartWallText.InvalidProfileName, model.Status);

        await model.RenamePresenterAsync(" Marie D. ");
        Assert.Equal("Marie D.", model.SelectedPresenter!.Name);
        await model.RenamePresenterAsync("Studio");
        Assert.Equal(CartWallText.InvalidProfileName, model.Status);
        Assert.Equal("Marie D.", model.SelectedPresenter!.Name);

        await model.DeletePresenterAsync();
        Assert.Equal("Studio", model.SelectedPresenter!.Name);
        Assert.Equal("Jingles", model.SelectedPage!.Name);
        await model.DeletePresenterAsync();
        Assert.Equal(CartWallText.LastProfile, model.Status);
        Assert.Single(model.Presenters);
    }

    [Fact]
    public async Task ADeletedRememberedProfileFallsBackToTheFirstOne()
    {
        var model = await OpenAsync();
        await model.AddPresenterAsync("Marie");
        await new CartWallRepository(database!).DeletePresenterAsync(model.SelectedPresenter!.Id, default);
        model.Close();

        var restarted = await OpenAsync();
        Assert.Equal("Studio", restarted.SelectedPresenter!.Name);
        Assert.Equal("Jingles", restarted.SelectedPage!.Name);
    }

    [Fact]
    public async Task TheLockRefusesEveryEditButNotStartsNorPageOrProfileChanges()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        var other = await AddMediaAsync("C");
        await model.AddPageAsync("Beds");
        model.SelectedPage = model.Pages[0];
        await model.PageTask;

        model.SetLocked(true);
        Assert.True(model.IsLocked);
        Assert.Equal(CartWallText.LockedOn, model.Status);
        Assert.All(model.Buttons, button => Assert.True(button.IsLocked));
        Assert.False(model.Buttons[0].CanEdit);
        Assert.True(model.Buttons[0].HasSound);

        string name = model.SelectedPage!.Name;
        foreach (var attempt in new Func<Task>[]
        {
            () => model.DropAsync(model.Buttons[2], other),
            () => model.ClearAsync(model.Buttons[0]),
            () => model.SetModeAsync(model.Buttons[0], CartButtonMode.Loop),
            () => model.SetLaneAsync(model.Buttons[0], CartLane.C),
            () => model.SetExclusiveGroupAsync(model.Buttons[0], 2),
            () => model.SetGainAsync(model.Buttons[0], 3),
            () => model.SetDucksAsync(model.Buttons[0], true),
            () => model.SetColorAsync(model.Buttons[0], "#E5484D"),
            () => model.AddPageAsync("Nouvelle"),
            () => model.RenamePageAsync("Autre"),
            () => model.DeletePageAsync(),
            () => model.ResizeAsync(3, 3),
            () => model.AddPresenterAsync("Marie"),
            () => model.RenamePresenterAsync("Autre"),
            () => model.DeletePresenterAsync()
        })
        {
            model.SetLocked(true);
            await attempt();
            Assert.Equal(CartWallText.Locked, model.Status);
        }

        Assert.Equal(name, model.SelectedPage!.Name);
        Assert.Equal(2, model.Pages.Count);
        Assert.Single(model.Presenters);
        Assert.Equal(24, model.Buttons.Count);
        Assert.True(model.Buttons[2].IsEmpty);
        Assert.Equal(CartButtonMode.OneShot, model.Buttons[0].Mode);
        Assert.Equal((CartLane.A, 0, 0d, (string?)null), (model.Buttons[0].Lane, model.Buttons[0].ExclusiveGroup,
            model.Buttons[0].GainDb, model.Buttons[0].ChosenColor));

        await model.PressAsync(model.Buttons[0]); // lancer reste possible
        Render(100);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        model.SelectedPage = model.Pages[1]; // changer de page aussi
        await model.PageTask;
        Assert.All(model.Buttons, button => Assert.True(button.IsLocked)); // le verrou suit la page affichée
    }

    [Fact]
    public async Task UnlockingAllowsEditsAgainAndTheLockIsNotRemembered()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        model.SetLocked(true);
        await model.SetModeAsync(model.Buttons[0], CartButtonMode.Loop);
        Assert.Equal(CartButtonMode.OneShot, model.Buttons[0].Mode);

        model.SetLocked(false);
        Assert.Equal("", model.Status);
        Assert.True(model.Buttons[0].CanEdit);
        await model.SetModeAsync(model.Buttons[0], CartButtonMode.Loop);
        Assert.Equal(CartButtonMode.Loop, model.Buttons[0].Mode);

        model.SetLocked(true);
        model.Close();
        Assert.False((await OpenAsync()).IsLocked);
    }

    [Fact]
    public async Task TheLockDoesNotSlowTheStartOfACell()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        model.SetLocked(true);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        Assert.Equal(PlayerState.Playing, Lane.Snapshot.State);
        Assert.Equal(.25f, Render(10)[0], 3);
        Assert.True(model.LastStartLatency < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task TheCellGainIsStoredShownAndAppliedAtPlayback()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.SetGainAsync(model.Buttons[0], 6);
        Assert.Equal(6, model.Buttons[0].GainDb);
        Assert.Equal(string.Format(CartWallText.GainBadge, "A", 6d), model.Buttons[0].Badge);
        Assert.Equal("A", model.Buttons[1].Badge);

        await model.PressAsync(model.Buttons[0]);
        Assert.Equal(.25f * 1.9952623f, Render(100)[0], 3);
        await model.SetGainAsync(model.Buttons[0], -6);
        Assert.Equal(CartWallText.CellPlaying, model.Status); // fixé à l'ouverture : refusé pendant la lecture
        Assert.Equal(6, model.Buttons[0].GainDb);
        model.Stop();

        var restarted = await OpenAsync();
        Assert.Equal(6, restarted.Buttons[0].GainDb);
        Assert.Equal(0, restarted.Buttons[1].GainDb);
    }

    [Fact]
    public async Task ADuckingCellIsStoredShownAndLowersTheDecksWhileItPlays()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.SetDucksAsync(model.Buttons[0], true);
        Assert.True(model.Buttons[0].Ducks);
        Assert.Equal(string.Format(CartWallText.DuckBadge, "A"), model.Buttons[0].Badge);
        Assert.False(model.Buttons[1].Ducks);

        await model.PressAsync(model.Buttons[0]);
        var block = new float[RoutingMatrix.ChannelCount * 7200]; // 150 ms : attaque passée
        players.Read(MemoryMarshal.AsBytes(block.AsSpan()));
        Assert.Equal(DuckSettings.Default.Gain, players.DuckGain(PlayerId.DeckA), 3);
        await model.SetDucksAsync(model.Buttons[0], false);
        Assert.Equal(CartWallText.CellPlaying, model.Status); // fixé à l'ouverture : refusé pendant la lecture
        model.Stop();

        var restarted = await OpenAsync();
        Assert.True(restarted.Buttons[0].Ducks);
        Assert.False(restarted.Buttons[1].Ducks);
    }

    [Fact]
    public async Task AnOutOfRangeGainIsRefusedAndChangesNothing()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.SetGainAsync(model.Buttons[0], 7);
        Assert.Equal(CartWallText.SaveError, model.Status);
        await model.SetGainAsync(model.Buttons[0], -25);
        Assert.Equal(0, model.Buttons[0].GainDb);
        await model.SetGainAsync(model.Buttons[3], 3); // case vide
        Assert.Equal(0, model.Buttons[3].GainDb);
    }

    [Fact]
    public async Task TheCellColorOverridesTheCategoryColorAndNullGoesBackToIt()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        string category = model.Buttons[0].Color;
        Assert.Equal(CartButtonViewModel.DefaultColor, category); // titre sans catégorie : couleur par défaut

        await model.SetColorAsync(model.Buttons[0], "#3dd68c");
        Assert.Equal("#3DD68C", model.Buttons[0].Color);
        Assert.Equal("#3DD68C", model.Buttons[0].ChosenColor);
        Assert.Equal(CartButtonViewModel.DefaultColor, model.Buttons[1].Color);

        var restarted = await OpenAsync();
        Assert.Equal("#3DD68C", restarted.Buttons[0].Color);

        await restarted.SetColorAsync(restarted.Buttons[0], null);
        Assert.Equal(CartButtonViewModel.DefaultColor, restarted.Buttons[0].Color);
        Assert.Null(restarted.Buttons[0].ChosenColor);

        await restarted.SetColorAsync(restarted.Buttons[0], "#123456");
        Assert.Equal(CartWallText.SaveError, restarted.Status);
        Assert.Null(restarted.Buttons[0].ChosenColor);
    }

    [Fact]
    public async Task TheColorCanChangeWhileTheCellPlays()
    {
        var model = await WithSoundsAsync(CartButtonMode.OneShot);
        await model.PressAsync(model.Buttons[0]);
        Render(100);
        await model.SetColorAsync(model.Buttons[0], "#F5A524");
        Assert.Equal("#F5A524", model.Buttons[0].Color);
        Assert.Equal("", model.Status);
    }

    public void Dispose()
    {
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        directory.Delete(true);
    }
}
