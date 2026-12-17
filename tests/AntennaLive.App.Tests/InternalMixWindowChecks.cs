using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Mixage interne dans les vraies fenêtres (AUD-10, AUD-08). Appelé par <see cref="RundownWindowTests"/> : WPF n'accepte
/// qu'une application par processus.
/// </summary>
internal static class InternalMixWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await RunAsync(hide, "Backup", degraded: false);
        await RunAsync(hide, "Connect", degraded: true);
    }

    private static async Task RunAsync(Action<Window> hide, string button, bool degraded)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.StartAsync(online: false);
        var media = new MediaRepository(studio.Database);
        var status = new X32StatusViewModel(studio.Console);
        using var mic = new MicOnAir(studio.Console, studio.Channels, studio.Preferences, TimeProvider.System);
        var window = new MainWindow(studio.Players, studio.Output, new RoutingSettings(studio.Settings, studio.Players),
            new FadePreferences(studio.Settings, studio.Players), () => throw new InvalidOperationException(), new SystemClock(),
            studio.Settings, new CartWallRepository(studio.Database), new CartridgeRepository(studio.Database),
            () => new CartridgePickerViewModel(media, new CategoryRepository(studio.Database)), status,
            () => new X32Window(new X32ViewModel(studio.Preferences, status, studio.Channels)), studio.Faders, mic);
        hide(window);
        try
        {
            window.Show();
            await window.LoadSettingsAsync(default);
            Assert.False(Find<DockPanel>(window, "ProgramPanel").IsVisible);
            Find<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FaderStudio.UntilAsync(() => Find<StackPanel>(window, "Transport").IsVisible, "mixage actif");
            Assert.Equal(degraded ? Strings.MixFallback : Strings.Mix, Find<TextBlock>(window, "Status").Text);
            var banner = Assert.IsType<StudioBannerModel>(Find<StudioBanner>(window, "Banner").DataContext);
            Assert.Equal(degraded, banner.IsDegraded);

            // Le conducteur alterne A puis B, comme sur la console.
            for (int i = 0; i < 3; i++)
                window.InsertRundownTrack(new MediaRow(studio.Media($"T{i + 1}", 1.5), new CategoryChoice(null, "", "")), i);
            var rows = Find<DataGrid>(window, "RundownList").Items.OfType<RundownRow>().ToArray();
            await FaderStudio.UntilAsync(() => rows[0].Audio is not null && rows[1].Audio is not null, "titres prêts");
            Assert.Equal([PlayerId.DeckA, PlayerId.DeckB], rows[..2].Select(row => row.Audio!.Deck));
            var deckB = Find<DeckView>(window, "DeckB");
            Assert.True(deckB.IsEnabled);
            Assert.Equal(Strings.MixRoute, deckB.Route.Text);
            Find<ComboBox>(window, "RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
            await FaderStudio.UntilAsync(() => studio.IsPlaying(PlayerId.DeckB), "T2 enchaîné sur B");
            await FaderStudio.UntilAsync(() => deckB.Meter.Reading.Left > .5, "vumètre B");

            // Pré-écoute : toujours réservée à la X-USB, la raison est affichée.
            Assert.False(Find<Button>(window, "RundownPfl").IsEnabled);
            Assert.Equal(LibraryText.PreviewUnavailable, Find<TextBlock>(window, "RundownPflStatus").Text);

            var wall = window.ShowCartWall();
            var wallModel = Assert.IsType<CartWallViewModel>(wall.DataContext);
            await FaderStudio.UntilAsync(() => wallModel.LaneOutput == CartWallText.LaneMix && wallModel.IsOnline, "cart wall ouvert");
            var cartridges = window.ShowCartridges();
            var cartridgeModel = Assert.IsType<CartridgeViewModel>(cartridges.DataContext);
            await FaderStudio.UntilAsync(() => cartridgeModel.Slots.Count > 0 &&
                cartridgeModel.Slots[0].Output == CartridgeText.OutputMix && cartridgeModel.IsOnline, "cartouches prêtes");

            // Deux sons forts ensemble dépassent la pleine échelle : le voyant SAT s'allume.
            var saturation = Find<TextBlock>(window, "Saturation");
            Assert.False(saturation.IsVisible);
            foreach (var id in new[] { PlayerId.WallA, PlayerId.Cartridge1 })
            {
                await studio.Players[id].LoadAsync(studio.WriteWave(10, .8f), default, FadeSettings.None);
                Assert.True(studio.Players[id].TryPlay());
            }
            await FaderStudio.UntilAsync(() => saturation.IsVisible, "SAT");
            await FaderStudio.UntilAsync(() => wallModel.Level.Left > .5 && cartridgeModel.Slots[0].Level.Left > .5,
                "vumètres du cart wall et de la cartouche");

            await studio.Output.StopAsync(default);
            await FaderStudio.UntilAsync(() => !Find<DockPanel>(window, "ProgramPanel").IsVisible && !banner.IsDegraded, "sortie coupée");
        }
        finally
        {
            window.Close();
        }
    }

    private static T Find<T>(Window window, string name) => Assert.IsType<T>(window.FindName(name));

    private sealed class SystemClock : IClock
    {
        public DateTimeOffset Now => DateTimeOffset.Now;
    }
}
