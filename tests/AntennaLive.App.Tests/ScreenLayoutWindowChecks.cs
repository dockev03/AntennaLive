using System.Windows;
using System.Windows.Input;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

internal sealed class FakeMonitors(params MonitorInfo[] initial) : IMonitorProvider
{
    public List<MonitorInfo> Monitors { get; } = [.. initial];
    public IReadOnlyList<MonitorInfo> GetMonitors() => [.. Monitors];
}

/// <summary>
/// Disposition multi-écrans dans les vraies fenêtres (PER-01), sur des écrans simulés placés très loin hors du bureau :
/// placement Win32 réel, plein écran, fermeture refusée, écran perdu puis retrouvé, cartoucheur sans fenêtre.
/// Appelé par <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class ScreenLayoutWindowChecks
{
    // Écrans simulés sous 1024 x 768 : Windows plafonne une fenêtre à la taille de l'écran réel (1024 sur un
    // runner CI) plus ses bordures, et refuserait des zones plus grandes. Ils restent au-dessus des tailles minimales.
    private static readonly MonitorInfo Wide = new("WIDE", new PixelRect(-20000, -20000, 1600, 640),
        new PixelRect(-20000, -20000, 1600, 600), true);
    private static readonly MonitorInfo Small = new("SMALL", new PixelRect(-17000, -20000, 720, 640),
        new PixelRect(-17000, -20000, 720, 640), false);

    public static async Task VerifyAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: true);
        var media = new MediaRepository(studio.Database);
        await media.SaveBatchAsync([new(0, studio.WriteWave(5), "CART", "Radio", null, null, null,
            TimeSpan.FromSeconds(5).Ticks, null)], default);
        await new CartridgeRepository(studio.Database).AssignAsync(1, (await media.ListAsync(default)).Single().Id, default);

        var monitors = new FakeMonitors(Wide, Small);
        var layout = new ScreenLayoutService(monitors, new LayoutPreferences(studio.Settings));
        var status = new X32StatusViewModel(studio.Console);
        using var mic = new MicOnAir(studio.Console, studio.Channels, studio.Preferences, TimeProvider.System);
        var window = new MainWindow(studio.Players, studio.Output, new RoutingSettings(studio.Settings, studio.Players),
            new FadePreferences(studio.Settings, studio.Players), () => throw new InvalidOperationException(), new FixedClock(),
            studio.Settings, new CartWallRepository(studio.Database), new CartridgeRepository(studio.Database),
            () => new CartridgePickerViewModel(media, new CategoryRepository(studio.Database)), status,
            () => new X32Window(new X32ViewModel(studio.Preferences, status, studio.Channels)), studio.Faders, mic, layout);
        hide(window);
        try
        {
            window.Show();
            await window.LoadSettingsAsync(default);
            await window.StartStudioAsync();
            var wall = window.ShowCartWall();
            var cartridges = window.ShowCartridges();

            // Les tailles minimales des fenêtres (en DIP, donc fonction du DPI réel) et le plafond de taille de Windows
            // (écran réel) dépendent du poste : le test les neutralise pour ne mesurer que le placement.
            foreach (var each in new Window[] { window, wall, cartridges })
                each.MinWidth = each.MinHeight = 0;
            layout.ApplyAll();

            // Placement réel : chaque module sur sa zone, sans bordure, le plein écran étant la valeur par défaut à deux écrans.
            Near(new PixelRect(-20000, -20000, 800, 600), Bounds(window));
            Near(new PixelRect(-19200, -20000, 800, 600), Bounds(wall));
            Near(Small.WorkArea, Bounds(cartridges));
            Assert.Equal(WindowStyle.None, wall.WindowStyle);
            Assert.True(layout.IsFullscreen);
            Assert.False(window.FindName("SettingsPanel") is FrameworkElement { Visibility: Visibility.Visible });

            // Cartoucheur : chargé sans fenêtre, lancé au fader fenêtre fermée.
            cartridges.Close();
            Assert.False(cartridges.IsVisible);
            Assert.Same(cartridges, window.ShowCartridges());
            cartridges.Close();
            await FaderStudio.UntilAsync(() => studio.State(PlayerId.Cartridge1) == PlayerState.Loaded, "cartouche chargée");
            studio.Console.Fader(13, .8f);
            await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Playing);
            studio.Console.Fader(13, 0);
            await studio.WhenAsync(PlayerId.Cartridge1, PlayerState.Paused);

            // Plein écran : la fermeture est refusée, F11 bascule, puis la fenêtre se ferme normalement.
            wall.Close();
            Assert.True(wall.IsVisible);
            wall.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(wall)!, 0, Key.F11)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.False(layout.IsFullscreen);
            Assert.Equal(WindowStyle.SingleBorderWindow, wall.WindowStyle);
            Near(new PixelRect(-19200, -20000, 800, 600), Bounds(wall));

            // Mémorisation : relue telle quelle par un autre exemplaire des préférences.
            Assert.True(await layout.SaveCurrentAsync(default));
            Assert.Equal(LayoutText.Saved, layout.Notice);
            var reread = new LayoutPreferences(studio.Settings);
            Assert.True(await reread.LoadAsync(default));
            Assert.Equal("SMALL", reread.Saved!.Find(StudioModule.Cartridges)!.MonitorId);

            // Écran 24" débranché en direct : cartoucheur en secours sur l'écran principal, layout enregistré intact.
            layout.ToggleFullscreen();
            cartridges = window.ShowCartridges();
            monitors.Monitors.Remove(Small);
            layout.HandleDisplayChange();
            var fallback = Bounds(cartridges);
            Assert.True(Wide.WorkArea.IntersectionArea(fallback) > 0);
            Assert.Equal(WindowStyle.SingleBorderWindow, cartridges.WindowStyle);
            Assert.Equal(string.Format(LayoutText.ScreenMissing, 1), layout.Notice);
            Assert.Equal("SMALL", layout.Layout.Find(StudioModule.Cartridges)!.MonitorId);

            // Écran retrouvé : rien ne bouge seul, le bouton Replacer remet la fenêtre.
            monitors.Monitors.Add(Small);
            layout.HandleDisplayChange();
            Assert.Equal(fallback, Bounds(cartridges));
            Assert.Equal(LayoutText.ScreenBack, layout.Notice);
            layout.ApplyAll();
            Near(Small.WorkArea, Bounds(cartridges));
            Assert.Equal("", layout.Notice);

            // Fenêtré : la fermeture du cart wall est permise et il se rouvre.
            layout.ToggleFullscreen();
            Assert.False(layout.IsFullscreen);
            wall.Close();
            Assert.False(wall.IsVisible);
            Assert.NotSame(wall, window.ShowCartWall());
        }
        finally
        {
            layout.ShuttingDown = true;
            window.Close();
        }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 16, 9, 0, 0, TimeSpan.Zero);
    }

    private static PixelRect Bounds(Window window) =>
        Win32MonitorProvider.GetWindowBounds(new System.Windows.Interop.WindowInteropHelper(window).Handle)!.Value;

    private static void Near(PixelRect expected, PixelRect actual)
    {
        Assert.InRange(Math.Abs(expected.X - actual.X), 0, 3);
        Assert.InRange(Math.Abs(expected.Y - actual.Y), 0, 3);
        Assert.InRange(Math.Abs(expected.Width - actual.Width), 0, 3);
        Assert.InRange(Math.Abs(expected.Height - actual.Height), 0, 3);
    }
}
