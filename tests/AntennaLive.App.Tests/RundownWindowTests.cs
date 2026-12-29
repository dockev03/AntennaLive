using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>De vraies fenêtres et du son en temps réel : jamais en même temps que les autres tests, qui prendraient le processeur.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealWindowCollection
{
    public const string Name = "Fenêtres réelles";
}

[Collection(RealWindowCollection.Name)]
public sealed class RundownWindowTests
{
    // Limite par phase et non pour l'ensemble : ajouter une phase n'use pas le temps des autres, et un blocage est nommé.
    private static readonly TimeSpan PhaseLimit = TimeSpan.FromSeconds(60);
    private static volatile string phase = "";
    private static long phaseStarted;

    [Fact]
    public async Task LibrarySelectionAndRundownEditsKeepDisplayAndEstimatesInOrder()
    {
        Enter("conducteur");
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await VerifyRundownAsync();
                    result.SetResult();
                }
                catch (Exception error)
                {
                    result.SetException(error);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                }
            });
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        while (await Task.WhenAny(result.Task, Task.Delay(500)) != result.Task)
        {
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref phaseStarted)) > PhaseLimit)
                throw new TimeoutException($"Phase « {phase} » non terminée en {PhaseLimit.TotalSeconds:0} s.");
        }
        await result.Task;
    }

    private static void Enter(string name)
    {
        phase = name;
        Volatile.Write(ref phaseStarted, Stopwatch.GetTimestamp());
    }

    private static async Task VerifyRundownAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var token = timeout.Token;
        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
            Resources = new ResourceDictionary() // Reprend les dictionnaires fusionnés de App.xaml.
        };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AntennaLive.App;component/Theme.xaml", UriKind.Relative)
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AntennaLive.App;component/Buttons.xaml", UriKind.Relative)
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AntennaLive.App;component/Controls.xaml", UriKind.Relative)
        });
        var folder = Directory.CreateTempSubdirectory();
        var players = new StudioPlayers();
        var output = new StudioOutput(players);
        try
        {
            var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
            await database.InitializeAsync(token);
            var media = new MediaRepository(database);
            var settings = new SettingRepository(database);
            var library = new LibraryWindow(new LibraryViewModel(media, new CategoryRepository(database),
                new MediaImporter(media)), output);
            HideFromDesktop(library);
            var x32 = new FakeX32Console();
            var x32Status = new X32StatusViewModel(x32);
            X32Window? x32Window = null;
            var preferences = new X32Preferences(settings);
            using var channels = new X32Channels(x32, preferences, TimeProvider.System);
            using var mic = new MicOnAir(x32, channels, preferences, TimeProvider.System);
            var faders = new FaderStartService(channels, preferences, x32, players, output,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<FaderStartService>.Instance);
            using var close = new WindowScope(new MainWindow(players, output, new RoutingSettings(settings, players),
                new FadePreferences(settings, players), () => library, new FixedClock(), settings,
                new CartWallRepository(database), new CartridgeRepository(database),
                () => new CartridgePickerViewModel(media, new CategoryRepository(database)), x32Status,
                () => x32Window = new X32Window(new X32ViewModel(preferences, x32Status, channels)), faders, mic));
            var window = close.Window;
            HideFromDesktop(window);
            window.Show();
            await VerifyX32Async(window, x32, () => x32Window, token);
            await VerifyMicrophoneAsync(window, x32, preferences, token);
            var orange = Assert.IsType<TextBox>(window.Settings.FindName("RundownOrangeSeconds"));
            var red = Assert.IsType<TextBox>(window.Settings.FindName("RundownRedSeconds"));
            Assert.Equal("10", orange.Text);
            Assert.Equal("3", red.Text);
            orange.Text = "15";
            red.Text = "5";
            Click(window.Settings, "SaveRundownAlerts");
            while (Text(window.Settings, "RundownAlertStatus") == "")
                await Task.Delay(10, token);
            Assert.Equal(Strings.Saved, Text(window.Settings, "RundownAlertStatus"));
            orange.Text = red.Text = "2";
            Click(window.Settings, "SaveRundownAlerts");
            Assert.Equal(Strings.RundownAlertInvalid, Text(window.Settings, "RundownAlertStatus"));
            await window.LoadSettingsAsync(token);
            Assert.Equal("15", orange.Text);
            Assert.Equal("5", red.Text);
            Click(window, "RundownLibrary");

            var tracks = Assert.IsType<DataGrid>(library.FindName("Tracks"));
            Assert.Equal("Durée restante : 0:00", Text(window, "RundownRemaining"));
            Assert.Equal($"Fin prévue : {Strings.Empty}", Text(window, "RundownFinish"));
            MediaRow first = Media("Premier", 10, segueSeconds: 6);
            MediaRow second = Media("Second", 20);
            tracks.ItemsSource = new[] { first, second };
            // PER-17 : sans sélection, les actions du cadre sont grisées.
            // La fenêtre n'est pas affichée ici : on lit l'état du groupe, pas celui des boutons qui attendent le chargement.
            var actions = Assert.IsType<WrapPanel>(library.FindName("SelectionActions"));
            Assert.False(actions.IsEnabled);
            Assert.False(Assert.IsType<Button>(library.FindName("PreviewStart")).IsEnabled);
            Assert.Equal(LibraryText.NoSelection, Text(library, "SelectionTitle"));
            tracks.SelectedItems.Add(second);
            Assert.True(actions.IsEnabled);
            Assert.Equal("Second", Text(library, "SelectionTitle"));
            tracks.SelectedItems.Add(first);
            Assert.Equal(string.Format(LibraryText.SelectedCount, 2), Text(library, "SelectionTitle"));
            Click(library, "AddToRundown");
            // PER-17 : un menu s'ouvre, puis se referme au choix d'une de ses entrées.
            var menu = Assert.IsType<System.Windows.Controls.Primitives.Popup>(library.FindName("TransferMenu"));
            Click(library, "TransferMenuButton");
            Assert.True(menu.IsOpen);
            var entry = ((StackPanel)((Border)menu.Child).Child).Children.OfType<Button>().Last();
            Assert.Equal(LibraryText.ImportReport, entry.Content);
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(menu.IsOpen);

            var rundown = Assert.IsType<DataGrid>(window.FindName("RundownList"));
            var rows = rundown.Items.OfType<RundownRow>().ToArray();
            Assert.Equal(["Premier", "Second"], rows.Select(row => row.Title));
            Assert.Equal(["≈ 09:00:00", "≈ 09:00:06"], rows.Select(row => row.Estimate));
            Assert.Equal("Durée restante : 0:26", Text(window, "RundownRemaining"));
            Assert.Equal("Fin prévue : ≈ 09:00:26", Text(window, "RundownFinish"));
            Assert.All(rows, row => Assert.Equal(RundownTransition.Auto, row.Transition));

            window.InsertRundownTrack(Media("Interlude", 5), 1);
            Assert.Equal(["Premier", "Interlude", "Second"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            window.MoveRundownRow(rows[0], rundown.Items.Count);
            Assert.Equal(["Interlude", "Second", "Premier"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            rundown.SelectedItem = rows[1];
            Click(window, "RundownFirst");
            Assert.Equal(["Second", "Interlude", "Premier"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            Assert.Equal(["≈ 09:00:00", "≈ 09:00:20", "≈ 09:00:25"],
                rundown.Items.OfType<RundownRow>().Select(row => row.Estimate));
            Assert.Equal("Durée restante : 0:35", Text(window, "RundownRemaining"));
            Assert.False(Assert.IsType<Button>(window.FindName("RundownPfl")).IsEnabled);
            Click(window, "RundownCutCandidate");
            Assert.Equal(RundownPriority.CutCandidate, rows[1].Priority);
            Click(window, "RundownRequired");
            Assert.Equal(RundownPriority.Required, rows[1].Priority);
            Assert.False(Assert.IsType<Button>(window.FindName("RundownCutCandidate")).IsEnabled);
            Assert.False(Assert.IsType<Button>(window.FindName("RundownRemove")).IsEnabled);
            window.RemoveRundownRow(rows[1]);
            Assert.Contains(rows[1], rundown.Items.OfType<RundownRow>());
            Click(window, "RundownRequired");
            Assert.Equal(RundownPriority.Normal, rows[1].Priority);
            Click(window, "RundownRemove");
            Assert.Equal(["Interlude", "Premier"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));

            var banner = Assert.IsType<StudioBanner>(window.FindName("Banner"));
            var bannerModel = Assert.IsType<StudioBannerModel>(banner.DataContext);
            Assert.Equal(BannerText.RundownDriftPending, bannerModel.RundownDrift);

            var ready = Media("Direct", 1, Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"));
            window.InsertRundownTrack(ready, 0);
            var committed = Assert.IsType<RundownRow>(rundown.Items[0]);
            var audio = await players.PrepareRundownAsync(PlayerId.DeckA, committed.Media, committed.Display, token);
            committed.Audio = audio;
            players.SetRundownLaunch(new RundownLaunch(null, audio, RundownTransition.Auto, true));
            players.Read(new byte[RoutingMatrix.ChannelCount * sizeof(float)]);
            Assert.True(audio.Started);

            Click(window, "RundownRemove");
            Assert.NotEqual(BannerText.RundownDriftPending, bannerModel.RundownDrift);
            rundown.SelectedItem = rows[0];
            Click(window, "RundownFirst");
            Assert.Equal(["Direct", "Premier", "Interlude"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            Assert.Equal(1, players[PlayerId.DeckA].Snapshot.Frames);

            Assert.False(committed.IsPlayed);
            window.DropRundownRow(committed, rundown.Items.Count);
            Assert.Equal(3, rundown.Items.Count);

            var interlude = Media("Interlude", 5);
            foreach (var upcoming in rundown.Items.OfType<RundownRow>().Skip(1).ToArray())
            {
                rundown.SelectedItem = upcoming;
                Click(window, "RundownRemove");
            }
            var remaining = players[PlayerId.DeckA].Snapshot.Remaining;
            Assert.True(remaining > TimeSpan.Zero);
            Assert.Equal($"Durée restante : 0:{Math.Ceiling(remaining.TotalSeconds):00}", Text(window, "RundownRemaining"));
            Assert.Equal($"Fin prévue : {new FixedClock().Now.Add(remaining):HH:mm:ss}", Text(window, "RundownFinish"));
            window.InsertRundownTrack(first, 1);
            window.InsertRundownTrack(interlude, 2);

            Assert.True(players[PlayerId.DeckA].TryStop());
            players.Read(new byte[RoutingMatrix.ChannelCount * sizeof(float)]);
            rundown.SelectedItem = committed;
            Click(window, "RundownRemove");
            Assert.True(committed.IsPlayed);
            committed.Transition = RundownTransition.Fade;
            window.DropRundownRow(committed, 0);
            Assert.Equal(3, rundown.Items.Count);
            window.DropRundownRow(committed, 2);
            Assert.Equal(["Direct", "Premier", "Direct", "Interlude"],
                rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            Assert.Same(committed, rundown.Items[0]);
            var replay = Assert.IsType<RundownRow>(rundown.Items[2]);
            Assert.NotSame(committed.Display, replay.Display);
            Assert.Equal(RundownTransition.Fade, replay.Transition);
            Assert.False(replay.HasStarted);
            Assert.Null(replay.Audio);
            Enter("cart wall");
            await VerifyCartWallAsync(database, settings, players, token);
            Enter("fader start");
            await FaderStartWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("mixage interne");
            await InternalMixWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("conducteur enregistré");
            await RundownFileWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("annuler et papier de secours");
            await RundownUndoPrintWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("répétition hors antenne");
            await RehearsalWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("télécommande web");
            await RemoteWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("portail");
            await PortalWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("écrans publicitaires");
            await AdBreakWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("conducteur du portail");
            await PortalRundownWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("remplacement rapide et ajustement à l'heure fixe");
            await RundownFitWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("heures fixes dures");
            await FixedTimeWindowChecks.VerifyHardAsync(HideFromDesktop);
            Enter("heures fixes souples");
            await FixedTimeWindowChecks.VerifySoftAndManualAsync(HideFromDesktop);
            Enter("validité et dépôts Explorateur");
            await MediaWorkflowWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("loudness et boucle d'intro");
            await LoudnessWindowChecks.VerifyAsync(HideFromDesktop);
            await RecorderWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("réglages");
            await SettingsWindowChecks.VerifyAsync(HideFromDesktop);
            Enter("disposition des écrans");
            await ScreenLayoutWindowChecks.VerifyAsync(HideFromDesktop);
        }
        finally
        {
            await output.DisposeAsync();
            await players.DisposeAsync();
            app.Shutdown();
            folder.Delete(true);
        }
    }

    // CW-04 et CW-06 dans la vraie fenêtre : le XAML se charge, le dépôt tactile atteint la case, le badge suit le mode.
    private static async Task VerifyCartWallAsync(StudioDatabase database, SettingRepository settings,
        StudioPlayers players, CancellationToken token)
    {
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new(0, "wall.wav", "Bed", null, null, null, null, TimeSpan.FromSeconds(9).Ticks, null)], token);
        var item = (await media.ListAsync(token)).Single(track => track.Title == "Bed");
        var model = new CartWallViewModel(new CartWallRepository(database), players, () => true,
            new CartWallPreferences(settings));
        var wall = new CartWallWindow(model);
        HideFromDesktop(wall);
        try
        {
            wall.Show();
            while (model.Buttons.Count != 24)
                await Task.Delay(10, token);
            await Task.Delay(50, token);
            var pads = Descendants<Button>(wall).Where(button => button.DataContext is CartButtonViewModel).ToArray();
            Assert.Equal(24, pads.Length);
            Assert.All(pads, pad => Assert.True(pad.AllowDrop));
            Assert.All(pads, pad => Assert.Same(wall.FindResource("TextBrush"), pad.Foreground));
            Assert.Equal(13, pads[0].ContextMenu!.Items.Count); // dont « Atténue les autres » (CW-13)

            // CW-07 : une zone par voie dans le pied, chacune avec son propre Stop.
            var lanes = Assert.IsType<ItemsControl>(wall.FindName("LanePanel"));
            Assert.Equal(4, lanes.Items.Count);
            Assert.Equal(["Stop A", "Stop B", "Stop C", "Stop D"],
                Descendants<Button>(lanes).Select(button => (string)button.Content).ToArray());

            var screen = pads[2].PointToScreen(new Point(10, 10));
            Assert.True(wall.TryDropTouch(new MediaRow(item, new CategoryChoice(null, "", "")), screen));
            while (model.Buttons[2].IsEmpty)
                await Task.Delay(10, token);
            Assert.Equal("Bed", model.Buttons[2].Title);

            Assert.False(Descendants<TextBlock>(pads[2]).Single(text => text.Text == CartWallText.Loop).IsVisible);
            await model.SetModeAsync(model.Buttons[2], CartButtonMode.Loop);
            wall.UpdateLayout();
            Assert.True(Descendants<TextBlock>(pads[2]).Single(text => text.Text == CartWallText.Loop).IsVisible);

            // CW-07, CW-12 : le menu de la case propose les quatre voies et les groupes, la valeur actuelle cochée.
            var menu = pads[2].ContextMenu!;
            menu.PlacementTarget = pads[2];
            menu.IsOpen = true;
            try
            {
                var laneMenu = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Lane"));
                var groupMenu = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Group"));
                Assert.Equal(4, laneMenu.Items.Count);
                Assert.Equal(CartExclusiveGroup.Max + 1, groupMenu.Items.Count);
                Assert.Equal([true, false, false, false], laneMenu.Items.OfType<MenuItem>().Select(item => item.IsChecked).ToArray());

                // CW-11 : gain et couleur, la valeur actuelle cochée (0 dB, couleur de la catégorie).
                var gainMenu = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Gain"));
                var colorMenu = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "Color"));
                Assert.Equal(CartButtonGain.Presets.Count, gainMenu.Items.Count);
                Assert.Equal([0d], gainMenu.Items.OfType<MenuItem>().Where(item => item.IsChecked).Select(item => (double)item.Tag).ToArray());
                Assert.Equal(CartPalette.All.Count + 1, colorMenu.Items.Count);
                Assert.Equal([""], colorMenu.Items.OfType<MenuItem>().Where(item => item.IsChecked).Select(item => (string)item.Tag).ToArray());
            }
            finally
            {
                menu.IsOpen = false;
            }
            await model.SetLaneAsync(model.Buttons[2], CartLane.C);
            await model.SetExclusiveGroupAsync(model.Buttons[2], 2);
            wall.UpdateLayout();
            Assert.Equal(string.Format(CartWallText.LaneAndGroupBadge, "C", 2),
                Assert.IsType<TextBlock>(Descendants<TextBlock>(pads[2]).Single(text => text.Name == "LaneBadge")).Text);

            // CW-09, CW-10 : sélecteur de profil, et cadenas qui grise les réglages de la case sans empêcher de la lancer.
            var profiles = Assert.IsType<ComboBox>(wall.FindName("ProfileBox"));
            Assert.Equal(["Studio"], profiles.Items.OfType<CartPresenterItem>().Select(item => item.Name).ToArray());
            var padMenu = pads[2].ContextMenu!;
            padMenu.PlacementTarget = pads[2];
            padMenu.IsOpen = true;
            try
            {
                Assert.Contains(padMenu.Items.OfType<MenuItem>(), item => Equals(item.Tag, "Gain") && item.IsEnabled);
                var padLock = Assert.IsType<System.Windows.Controls.Primitives.ToggleButton>(wall.FindName("LockPages"));
                padLock.IsChecked = true;
                wall.UpdateLayout();
                Assert.True(model.IsLocked);
                Assert.Contains(padMenu.Items.OfType<MenuItem>(), item => Equals(item.Tag, "Gain") && !item.IsEnabled);
                Assert.Contains(padMenu.Items.OfType<MenuItem>(), item => Equals(item.Tag, "Color") && !item.IsEnabled);
                Assert.DoesNotContain(padMenu.Items.OfType<MenuItem>(), item => Equals(item.Tag, CartButtonMode.Loop) && item.IsEnabled);
                padLock.IsChecked = false;
                Assert.False(model.IsLocked);
            }
            finally
            {
                padMenu.IsOpen = false;
            }
        }
        finally
        {
            wall.Close();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in Descendants<T>(child))
                yield return nested;
        }
    }

    private static void Click(Window window, string name)
    {
        var button = Assert.IsType<Button>(window.FindName(name));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static string Text(Window window, string name) =>
        Assert.IsType<TextBlock>(window.FindName(name)).Text;

    private static void HideFromDesktop(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -20_000;
        window.ShowActivated = window.ShowInTaskbar = false;
    }

    private static async Task VerifyX32Async(MainWindow window, FakeX32Console console, Func<X32Window?> opened, CancellationToken token)
    {
        Assert.Equal("X32 · DÉSACTIVÉE", Text(window, "X32IndicatorText"));
        await Task.Run(() => console.Set(new X32ConsoleState(X32Status.Offline)), token); // Notification hors du thread UI.
        while (Text(window, "X32IndicatorText") != "X32 · HORS LIGNE")
            await Task.Delay(10, token);

        Click(window, "X32Indicator");
        var settings = Assert.IsType<X32Window>(opened());
        while (!Assert.IsType<StackPanel>(settings.FindName("Editors")).IsEnabled)
            await Task.Delay(10, token);
        Assert.Equal("X32 · HORS LIGNE", Text(settings, "StatusText"));
        Assert.Equal("5", Assert.IsType<TextBox>(settings.FindName("ThresholdBox")).Text);
        Click(settings, "SaveChannels");
        while (Text(settings, "ChannelsNote") == "")
            await Task.Delay(10, token);
        Assert.Equal(Strings.Saved, Text(settings, "ChannelsNote"));
        settings.Close();
    }

    // X32-04 : le bandeau suit la console, depuis un autre thread que l'UI.
    private static async Task VerifyMicrophoneAsync(MainWindow window, FakeX32Console console, X32Preferences preferences,
        CancellationToken token)
    {
        var banner = Assert.IsType<StudioBanner>(window.FindName("Banner"));
        var view = Assert.IsType<MicOnAirView>(banner.FindName("Mic"));
        var text = Assert.IsType<TextBlock>(view.FindName("MicText"));
        Assert.False(text.IsVisible);
        await preferences.SaveChannelsAsync(preferences.Channels, 5, true, [1], token);
        await Task.Run(() => console.Connect(), token);
        while (!text.IsVisible || text.Text != X32Text.MicClosed)
            await Task.Delay(10, token);
        await Task.Run(() => console.Connect(raised: [1], on: [1]), token);
        while (text.Text != "ON AIR 00:01")
            await Task.Delay(10, token);
        await preferences.SaveChannelsAsync(preferences.Channels, 5, true, [], token);
        console.Set(new X32ConsoleState(X32Status.Offline));
    }

    private static MediaRow Media(string title, int seconds, string? path = null, int? segueSeconds = null) =>
        new(new MediaItem(seconds, path ?? title, title, null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null)
        { Markers = new PlaybackMarkers(Segue: segueSeconds is { } segue ? TimeSpan.FromSeconds(segue) : null) },
            new CategoryChoice(null, "", ""));

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 12, 16, 9, 0, 0, TimeSpan.FromHours(1));
    }

    private sealed class WindowScope(MainWindow window) : IDisposable
    {
        public MainWindow Window => window;
        public void Dispose() => window.Close();
    }
}
