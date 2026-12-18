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
            Assert.False(await cartridges.DropFileAsync(slot, [other], drop));
            Assert.Empty(await session.Media.FindPathsAsync([other], default));
            Assert.Equal(rows[0].Media.Id, slot.Slot?.MediaId);
        }
        finally { cartridges.Close(); }
    }
}
