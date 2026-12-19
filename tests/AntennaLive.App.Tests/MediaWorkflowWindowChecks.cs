using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

internal static class MediaWorkflowWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await VerifyRelinkAsync(hide);
        await VerifyImportAndValidityAsync(hide);
    }

    private static async Task VerifyRelinkAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        await session.AddTrackAsync("En cours", 12);
        var missing = studio.Media("Déplacé", 2);
        var replacement = studio.WriteWave(2);
        File.Delete(missing.Path);
        await session.Media.SaveBatchAsync([missing], default);
        var persisted = Assert.Single(await session.Media.FindPathsAsync([missing.Path], default));
        session.Window.InsertRundownTrack(new(persisted, new(null, "", "")), int.MaxValue);
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null && rows[1].Failed, "titre suivant manquant");
        var playing = rows[0].Audio;
        session.Click("RundownLibrary");
        var library = Assert.Single(session.Window.OwnedWindows.OfType<LibraryWindow>());
        var model = Assert.IsType<LibraryViewModel>(library.DataContext);
        await FaderStudio.UntilAsync(() => model.IsReady && model.Rows.Count == 2, "médiathèque chargée");

        await model.RelinkAsync(Assert.Single(model.Rows, row => row.IsFileMissing), replacement);
        Assert.Equal(replacement, rows[1].Media.Path);
        Assert.Same(playing, rows[0].Audio);
        Assert.Null(rows[1].StartedAt);
        await Session.ReadyAsync(rows[1]);
        Assert.False(rows[1].Failed);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "titre réassocié lancé");
    }

    private static async Task VerifyImportAndValidityAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        await session.AddTrackAsync("Dernier", 2);

        string first = studio.WriteWave(1);
        string second = studio.WriteWave(1);
        await session.Window.DropExplorerRundownAsync([first, second], 0);
        var rows = session.Rows;
        Assert.Equal(3, rows.Length);
        Assert.Equal([first, second], rows[..2].Select(row => row.Media.Path));
        Assert.All(rows, row => Assert.Null(row.StartedAt));

        var expired = new MediaValidity(null, DateOnly.FromDateTime(DateTime.Today).AddDays(-1));
        await session.Media.SaveValidityAsync(rows[0].Media.Id, expired, default);
        await session.Media.SaveValidityAsync(rows[1].Media.Id, expired, default);
        studio.Players.SetMediaValidity(await session.Media.ListValidityAsync(default));
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        Assert.Equal(LibraryText.OutsideValidity, session.Find<TextBlock>("RundownStatus").Text);
        Assert.Null(rows[0].StartedAt);

        session.Find<ComboBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
        await FaderStudio.UntilAsync(() => rows[2].StartedAt is not null, "titre valide en Auto");
        Assert.All(rows[..2], row =>
        {
            Assert.True(row.IsSkipped);
            Assert.Null(row.StartedAt);
        });

        var cartridges = new CartridgeViewModel(new CartridgeRepository(studio.Database), studio.Players,
            () => true, new CartridgePreferences(studio.Settings));
        try
        {
            await cartridges.LoadAsync();
            var slot = cartridges.Slots[0];
            var drop = new ExplorerMediaDrop(session.Media, new MediaImporter(session.Media));
            Assert.True(await cartridges.DropFileAsync(slot, [first], drop));
            await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Loaded);
            cartridges.Refresh();
            Assert.True(slot.IsOutsideValidity);
            studio.Console.Fader(13, .8f);
            await Task.Delay(150);
            Assert.Equal(PlayerState.Loaded, studio.State(PlayerId.Cartridge1));
            cartridges.PlayPause(slot);
            Assert.Equal(LibraryText.OutsideValidity, cartridges.Status);

            studio.Players.SetMediaValidity([]);
            studio.Console.Fader(13, 0);
            await FaderStudio.UntilAsync(() => studio.Channels.IsRaised(13) == false, "fader de la cartouche baissé");
            studio.Console.Fader(13, .8f);
            await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
            string other = studio.WriteWave(1);
            // CAR-07 : déposer sur une cartouche en lecture ne remplace rien, le fichier importé rejoint la file.
            Assert.True(await cartridges.DropFileAsync(slot, [other], drop));
            Assert.NotEmpty(await session.Media.FindPathsAsync([other], default));
            Assert.Equal(rows[0].Media.Id, slot.Slot?.MediaId);
            Assert.Equal(1, slot.QueueLength);
        }
        finally { cartridges.Close(); }
    }
}
