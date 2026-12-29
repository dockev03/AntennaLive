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
        var backup = new TestBackup(studio.WriteWave(10));
        using var mic = new MicOnAir(studio.Console, studio.Channels, studio.Preferences, TimeProvider.System);
        var window = new MainWindow(studio.Players, studio.Output, new RoutingSettings(studio.Settings, studio.Players),
            new FadePreferences(studio.Settings, studio.Players), () => throw new InvalidOperationException(), new SystemClock(),
            studio.Settings, new CartWallRepository(studio.Database), new CartridgeRepository(studio.Database),
            () => new CartridgePickerViewModel(media, new CategoryRepository(studio.Database)), status,
            () => new X32Window(new X32ViewModel(studio.Preferences, status, studio.Channels)), studio.Faders, mic, backup: backup);
        hide(window);
        try
        {
            window.Show();
            await window.LoadSettingsAsync(default);
            Assert.False(Find<DockPanel>(window, "ProgramPanel").IsVisible);
            // WPF impose le noir aux panneaux repliés : illisible sur le thème sombre.
            Assert.Same(window.FindResource("TextBrush"), Find<Expander>(window, "ManualDeck").Foreground);
            Find<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FaderStudio.UntilAsync(() => Find<StackPanel>(window, "Transport").IsVisible, "mixage actif");
            Assert.Equal(degraded ? Strings.MixFallback : Strings.Mix, Find<TextBlock>(window, "Status").Text);
            VerifyLimiterSettings(studio, window);
            var banner = Assert.IsType<StudioBannerModel>(Find<StudioBanner>(window, "Banner").DataContext);
            Assert.Equal(degraded, banner.IsDegraded);
            if (!degraded)
                await VerifySilenceBackupAsync(studio, window, banner, backup);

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

            // Pré-écoute : aucune carte de casque choisie, la raison est affichée.
            Assert.False(Find<Button>(window, "RundownPfl").IsEnabled);
            Assert.Equal(LibraryText.PreviewUnavailable, Find<TextBlock>(window, "RundownPflStatus").Text);

            var wall = window.ShowCartWall();
            var wallModel = Assert.IsType<CartWallViewModel>(wall.DataContext);
            await FaderStudio.UntilAsync(() => wallModel.IsOnline &&
                wallModel.Lanes.All(lane => lane.Output == string.Format(CartWallText.LaneMix, lane.Letter)), "cart wall ouvert");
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
            // Le limiteur retient la somme (AUD-13) : son voyant s'allume avec SAT.
            await FaderStudio.UntilAsync(() => Find<TextBlock>(window, "LimiterBadge").IsVisible, "LIM");
            await FaderStudio.UntilAsync(() => wallModel.Lanes[0].Level.Left > .5 && cartridgeModel.Slots[0].Level.Left > .5,
                "vumètres du cart wall et de la cartouche");

            if (!degraded)
                await VerifyHeadphonesAsync(studio, window);

            await studio.Output.StopAsync(default);
            await FaderStudio.UntilAsync(() => !Find<DockPanel>(window, "ProgramPanel").IsVisible && !banner.IsDegraded, "sortie coupée");
        }
        finally
        {
            window.Close();
        }
    }

    // Réglage par défaut appliqué au chargement, latence du programme affichée (AUD-13, AUD-15).
    private static void VerifyLimiterSettings(FaderStudio studio, MainWindow window)
    {
        Assert.Equal(new LimiterSettings(), studio.Output.Limiter);
        Assert.True(Find<CheckBox>(window.Settings, "LimiterEnabled").IsChecked);
        Assert.Equal("-1", Find<TextBox>(window.Settings, "LimiterCeiling").Text);
        Assert.Equal("100", Find<TextBox>(window.Settings, "LimiterRelease").Text);
        var latency = Assert.IsType<OutputLatency>(studio.Output.ProgramLatency);
        Assert.Equal(TimeSpan.FromMilliseconds(1), latency.Limiter);
        Assert.Equal(string.Format(LimiterText.LatencyProgram, LimiterEntry.Describe(latency)),
            Find<TextBlock>(window.Settings, "LatencyStatus").Text.Split(Environment.NewLine)[0]);
    }

    private static async Task VerifySilenceBackupAsync(FaderStudio studio, MainWindow window, StudioBannerModel banner, TestBackup backup)
    {
        var enabled = Find<CheckBox>(window.Settings, "SilenceEnabled");
        var duration = Find<TextBox>(window.Settings, "SilenceSeconds");
        var save = Find<Button>(window.Settings, "SaveSilence");
        Assert.False(enabled.IsChecked);
        Assert.Equal("-55", Find<TextBox>(window.Settings, "SilenceThreshold").Text);
        Assert.Equal("5", duration.Text);
        enabled.IsChecked = true;
        duration.Text = "1";
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await FaderStudio.UntilAsync(() => banner.Silence.StateText == SilenceText.Waiting, "veille en attente de son");
        Assert.Equal(0, backup.Loads);

        var deck = studio.Players[PlayerId.DeckB];
        await deck.LoadAsync(studio.WriteWave(10), default, FadeSettings.None);
        Assert.True(deck.TryPlay());
        await FaderStudio.UntilAsync(() => banner.Silence.StateText == SilenceText.Monitoring, "programme surveillé");
        Assert.True(deck.TryStop());
        await FaderStudio.UntilAsync(() => studio.Players[PlayerId.DeckA].Snapshot.Display?.IsBackup == true &&
            banner.Silence.StateText == SilenceText.Detected && banner.Panic.Phase == PanicPhase.Backup, "secours automatique à l'antenne");

        banner.Panic.StopBackup();
        await FaderStudio.UntilAsync(() => !studio.IsPlaying(PlayerId.DeckA) &&
            banner.Silence.StateText == SilenceText.Waiting, "arrêt du secours");
        Assert.Equal(1, backup.Loads);

        enabled.IsChecked = false;
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await FaderStudio.UntilAsync(() => banner.Silence.StateText == SilenceText.Off && save.IsEnabled, "veille désactivée");
    }

    private sealed class TestBackup(string path) : IBackupSource
    {
        public int Loads { get; private set; }

        public Task<IReadOnlyList<BackupTrack>> LoadAsync(CancellationToken token)
        {
            Loads++;
            return Task.FromResult<IReadOnlyList<BackupTrack>>([new(path, "Secours", null, null)]);
        }
    }

    /// <summary>Choix des cartes, perte du casque, secours, coupure et retour, pendant que le programme joue (ADR-30).</summary>
    private static async Task VerifyHeadphonesAsync(FaderStudio studio, MainWindow window)
    {
        var message = Find<TextBlock>(window.Settings, "DeviceStatus");
        var status = Find<TextBlock>(window, "HeadphoneStatus");
        var pfl = Find<Button>(window, "RundownPfl");
        var pflStatus = Find<TextBlock>(window, "RundownPflStatus");
        Find<DataGrid>(window, "RundownList").SelectedIndex = 2;
        Assert.Equal(string.Format(DeviceText.ProgramActive, "Carte shared-program"), Find<TextBlock>(window, "ProgramDeviceStatus").Text);

        await SaveAsync(program: 0, headphones: 1, backup: 0, DeviceText.DuplicateDefault);
        await SaveAsync(program: 1, headphones: 1, backup: 0, DeviceText.Duplicate);
        await SaveAsync(program: 0, headphones: 3, backup: 3, DeviceText.Duplicate);
        await SaveAsync(program: 0, headphones: 0, backup: 4, DeviceText.BackupAlone);
        Assert.Equal(new MixDevices(), studio.Output.Devices);
        await SaveAsync(program: 0, headphones: 2, backup: 0, DeviceText.SharedAdapter);
        await SaveAsync(program: 0, headphones: 3, backup: 4, Strings.Saved);
        await FaderStudio.UntilAsync(() => pfl.IsEnabled && pflStatus.Text == "" &&
            status.Text == string.Format(DeviceText.HeadphonesMain, "Carte phones"), "PFL disponible au casque");

        pfl.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await studio.WhenAsync(PlayerId.Preview, PlayerState.Playing);
        studio.Devices.Remove("phones");
        await FaderStudio.UntilAsync(() => status.Text == string.Format(DeviceText.HeadphonesBackup, "Carte backup"), "casque de secours");
        Assert.True(pfl.IsEnabled);
        studio.Devices.Remove("backup");
        await FaderStudio.UntilAsync(() => status.Text == DeviceText.HeadphonesMissing && !pfl.IsEnabled &&
            pflStatus.Text == DeviceText.PreviewMissing, "pré-écoute coupée");
        Assert.Equal(PlayerState.Empty, studio.State(PlayerId.Preview));
        Assert.Equal(OutputMode.Mix, studio.Output.Mode);
        Assert.True(studio.IsPlaying(PlayerId.WallA));

        // Une carte absente reste proposée sous son nom : actualiser ne perd pas le choix.
        Click("RefreshDevices");
        await FaderStudio.UntilAsync(() => Find<StackPanel>(window.Settings, "DeviceEditor").IsEnabled, "cartes relues");
        Assert.Equal(string.Format(DeviceText.Absent, "Carte phones"), Find<ComboBox>(window.Settings, "HeadphoneDevice").SelectedItem?.ToString());
        studio.Devices.Restore("phones");
        await FaderStudio.UntilAsync(() => pfl.IsEnabled && pflStatus.Text == "", "casque revenu");
        Assert.Equal(PlayerState.Empty, studio.State(PlayerId.Preview));

        async Task SaveAsync(int program, int headphones, int backup, string expected)
        {
            Find<ComboBox>(window.Settings, "ProgramDevice").SelectedIndex = program;
            Find<ComboBox>(window.Settings, "HeadphoneDevice").SelectedIndex = headphones;
            Find<ComboBox>(window.Settings, "BackupDevice").SelectedIndex = backup;
            message.Text = "";
            Click("SaveDevices");
            await FaderStudio.UntilAsync(() => message.Text != "" && Find<StackPanel>(window.Settings, "DeviceEditor").IsEnabled, expected);
            Assert.Equal(expected, message.Text);
        }

        void Click(string name) => Find<Button>(window.Settings, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static T Find<T>(Window window, string name) => Assert.IsType<T>(window.FindName(name));

    private sealed class SystemClock : IClock
    {
        public DateTimeOffset Now => DateTimeOffset.Now;
    }
}
