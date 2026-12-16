using System.Runtime.InteropServices;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartridgeViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private StudioDatabase? database;

    private async Task<CartridgeViewModel> OpenAsync(bool online = true)
    {
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var model = new CartridgeViewModel(new CartridgeRepository(database), players, () => online,
            new CartridgePreferences(new SettingRepository(database)));
        await model.LoadAsync();
        return model;
    }

    private async Task<long> AddMediaAsync(string title, double seconds = 5)
    {
        string path = Path.Combine(directory.FullName, title + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            var samples = Enumerable.Repeat(.25f, (int)(seconds * Player.SampleRate) * 2).ToArray();
            writer.WriteSamples(samples, 0, samples.Length);
        }
        var media = new MediaRepository(database!);
        await media.SaveBatchAsync([new(0, path, title, "Radio", null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    private void Render(int frames = 256, CartridgeViewModel? model = null)
    {
        var output = new float[RoutingMatrix.ChannelCount * frames];
        players.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        model?.Refresh();
    }

    private async Task RenderUntilAsync(CartridgeViewModel model, Func<bool> condition)
    {
        for (int attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            Render(256, model);
            await Task.Delay(2);
        }
        Assert.True(condition());
    }

    private async Task<CartridgeViewModel> WithOneLoadedAsync(double seconds = 5)
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Slots[0], await AddMediaAsync("A", seconds));
        Render(256, model);
        return model;
    }

    [Fact]
    public async Task OpeningShowsSixEmptyCartridgesOnTheirOwnUsbPairs()
    {
        var model = await OpenAsync();
        Assert.Equal(6, model.Slots.Count);
        Assert.Equal(3, model.Columns);
        Assert.Equal(2, model.Rows);
        Assert.All(model.Slots, slot => Assert.True(slot.IsEmpty));
        Assert.Equal("USB 13/14", model.Slots[0].Output);
        Assert.Equal("USB 15/16", model.Slots[1].Output);
        Assert.Equal(CartridgeText.Empty, model.Slots[0].StateText);
    }

    [Fact]
    public async Task DroppingATrackAssignsPersistsAndLoadsTheCartridgeReady()
    {
        var model = await WithOneLoadedAsync();
        var slot = model.Slots[0];

        Assert.Equal("A", slot.Title);
        Assert.Equal(CartridgePhase.Ready, slot.State.Phase);
        Assert.Equal(CartridgeText.Ready, slot.StateText);
        Assert.Equal("0:05.0", slot.TimeText);
        Assert.Equal(PlayerState.Loaded, players[PlayerId.Cartridge1].Snapshot.State);

        var reopened = await OpenAsync();
        Assert.Equal("A", reopened.Slots[0].Title);
        await RenderUntilAsync(reopened, () => reopened.Slots[0].State.Phase == CartridgePhase.Ready);
    }

    [Fact]
    public async Task PlayThenPauseThenPlayResumesTheSameCartridge()
    {
        var model = await WithOneLoadedAsync();
        var slot = model.Slots[0];

        model.PlayPause(slot);
        await RenderUntilAsync(model, () => slot.State.Phase == CartridgePhase.Playing);
        Assert.Equal(CartridgeText.Pause, slot.PlayLabel);
        Assert.True(slot.IsOnAir);
        Assert.True(model.LastStartLatency < TimeSpan.FromMilliseconds(50));

        model.PlayPause(slot);
        Render(256, model);
        Assert.Equal(CartridgePhase.Paused, slot.State.Phase);
        Assert.Equal(CartridgeText.Play, slot.PlayLabel);

        model.PlayPause(slot);
        Render(256, model);
        Assert.Equal(CartridgePhase.Playing, slot.State.Phase);
    }

    [Fact]
    public async Task ACartridgeThatReachedTheEndComesBackToReadyAndPlaysAgain()
    {
        var model = await WithOneLoadedAsync(.2);
        var slot = model.Slots[0];

        model.PlayPause(slot);
        await RenderUntilAsync(model, () => slot.State.IsOnAir);
        await RenderUntilAsync(model, () => slot.State.Phase == CartridgePhase.Ready &&
            players[PlayerId.Cartridge1].Snapshot is { State: PlayerState.Loaded, Frames: 0 });

        Assert.Equal("0:00.2", slot.TimeText);
        model.PlayPause(slot);
        await RenderUntilAsync(model, () => slot.State.IsOnAir);
    }

    [Fact]
    public async Task ReplacingIsRefusedWhilePlayingOrPausedUntilTheCartridgeIsEjected()
    {
        var model = await WithOneLoadedAsync();
        var slot = model.Slots[0];
        long other = await AddMediaAsync("B");

        model.PlayPause(slot);
        await RenderUntilAsync(model, () => slot.State.IsOnAir);
        await model.DropAsync(slot, other);
        Assert.Equal(string.Format(CartridgeText.Locked, 1), model.Status);
        Assert.Equal("A", slot.Title);

        await model.EjectAsync(slot);
        Assert.Equal(string.Format(CartridgeText.PlayingNoEject, 1), model.Status);

        model.PlayPause(slot);
        Render(256, model);
        Assert.Equal(CartridgePhase.Paused, slot.State.Phase);
        await model.DropAsync(slot, other);
        Assert.Equal("A", slot.Title);

        await model.EjectAsync(slot);
        Assert.True(slot.IsEmpty);
        Render(256, model);
        Assert.Equal(PlayerState.Empty, players[PlayerId.Cartridge1].Snapshot.State);
        await model.DropAsync(slot, other);
        Assert.Equal("B", slot.Title);
    }

    [Fact]
    public async Task EjectEmptiesTheCartridgeInTheDatabaseToo()
    {
        var model = await WithOneLoadedAsync();
        await model.EjectAsync(model.Slots[0]);
        var reopened = await OpenAsync();
        Assert.True(reopened.Slots[0].IsEmpty);
    }

    [Fact]
    public async Task WithoutXUsbCartridgesAreAssignedButNeitherLoadedNorPlayable()
    {
        var model = await OpenAsync(online: false);
        await model.DropAsync(model.Slots[0], await AddMediaAsync("A"));
        Render(256, model);

        Assert.False(model.IsOnline);
        Assert.Equal("A", model.Slots[0].Title);
        Assert.Equal(CartridgePhase.Unavailable, model.Slots[0].State.Phase);
        Assert.Equal(PlayerState.Empty, players[PlayerId.Cartridge1].Snapshot.State);

        model.PlayPause(model.Slots[0]);
        Assert.Equal(CartridgeText.Offline, model.Status);
    }

    [Fact]
    public async Task AMissingFileMarksOnlyThatCartridgeAndKeepsTheAssignment()
    {
        var model = await OpenAsync();
        long gone = await AddMediaAsync("Gone");
        long fine = await AddMediaAsync("Fine");
        File.Delete(Path.Combine(directory.FullName, "Gone.wav"));

        await model.DropAsync(model.Slots[0], gone);
        Assert.Equal(string.Format(CartridgeText.FileError, 1), model.Status);
        await model.DropAsync(model.Slots[1], fine);
        Render(256, model);

        Assert.Equal("Gone", model.Slots[0].Title);
        Assert.Equal(CartridgePhase.Unavailable, model.Slots[0].State.Phase);
        Assert.Equal(CartridgePhase.Ready, model.Slots[1].State.Phase);
        model.PlayPause(model.Slots[0]);
        Assert.Equal(string.Format(CartridgeText.FileError, 1), model.Status);
    }

    [Fact]
    public async Task CartridgesLoadedBeforeXUsbCameBackLoadWhenTheOutputReturns()
    {
        bool online = false;
        database ??= new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        await new CartridgeRepository(database).AssignAsync(1, await AddMediaAsync("A"), default);
        var model = new CartridgeViewModel(new CartridgeRepository(database), players, () => online,
            new CartridgePreferences(new SettingRepository(database)));
        await model.LoadAsync();
        Assert.Equal(CartridgePhase.Unavailable, model.Slots[0].State.Phase);

        online = true;
        await RenderUntilAsync(model, () => model.Slots[0].State.Phase == CartridgePhase.Ready);
    }

    [Fact]
    public async Task TheCountCanBeChangedBetweenFourAndEightAndSurvivesARestart()
    {
        var model = await OpenAsync();
        await model.DropAsync(model.Slots[5], await AddMediaAsync("A"));

        await model.ApplyCountAsync(8);
        Assert.Equal(8, model.Slots.Count);
        Assert.Equal(3, model.Rows);
        await model.ApplyCountAsync(4);
        Assert.Equal(4, model.Slots.Count);
        Assert.Equal(2, model.Columns);
        Assert.Equal(2, model.Rows);

        var reopened = await OpenAsync();
        Assert.Equal(4, reopened.Slots.Count);
        await reopened.ApplyCountAsync(6);
        Assert.Equal("A", reopened.Slots[5].Title); // l'affectation hors affichage a été conservée
        // Le chargement de la cartouche réaffichée part en tâche de fond : l'attendre avant de supprimer le dossier.
        await RenderUntilAsync(reopened, () => reopened.Slots[5].Loaded);
    }

    [Fact]
    public async Task AnInvalidCountIsRefusedAndAPlayingHiddenCartridgeBlocksTheReduction()
    {
        var model = await OpenAsync();
        await model.ApplyCountAsync(9);
        Assert.Equal(CartridgeText.InvalidCount, model.Status);
        Assert.Equal(6, model.Slots.Count);

        await model.DropAsync(model.Slots[5], await AddMediaAsync("A"));
        Render(256, model);
        model.PlayPause(model.Slots[5]);
        await RenderUntilAsync(model, () => model.Slots[5].State.IsOnAir);
        await model.ApplyCountAsync(4);
        Assert.Equal(CartridgeText.CountBlocked, model.Status);
        Assert.Equal(6, model.Slots.Count);
    }

    public void Dispose()
    {
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}
