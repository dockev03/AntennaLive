using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RundownWindowTests
{
    [Fact]
    public async Task LibrarySelectionAndRundownEditsKeepDisplayAndEstimatesInOrder()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                VerifyRundown();
                result.SetResult();
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void VerifyRundown()
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var folder = Directory.CreateTempSubdirectory();
        var players = new StudioPlayers();
        var output = new StudioOutput(players);
        try
        {
            var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
            database.InitializeAsync(default).GetAwaiter().GetResult();
            var media = new MediaRepository(database);
            var settings = new SettingRepository(database);
            var library = new LibraryWindow(new LibraryViewModel(media, new CategoryRepository(database),
                new MediaImporter(media)), output);
            HideFromDesktop(library);
            using var close = new WindowScope(new MainWindow(players, output, new RoutingSettings(settings, players),
                new FadePreferences(settings, players), () => library, new FixedClock()));
            var window = close.Window;
            HideFromDesktop(window);
            window.Show();
            Click(window, "RundownLibrary");

            var tracks = Assert.IsType<DataGrid>(library.FindName("Tracks"));
            MediaRow first = Media("Premier", 10);
            MediaRow second = Media("Second", 20);
            tracks.ItemsSource = new[] { first, second };
            tracks.SelectedItems.Add(second);
            tracks.SelectedItems.Add(first);
            Click(library, "AddToRundown");

            var rundown = Assert.IsType<DataGrid>(window.FindName("RundownList"));
            var rows = rundown.Items.OfType<RundownRow>().ToArray();
            Assert.Equal(["Premier", "Second"], rows.Select(row => row.Title));
            Assert.Equal(["≈ 09:00:00", "≈ 09:00:10"], rows.Select(row => row.Estimate));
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
            Assert.False(Assert.IsType<Button>(window.FindName("RundownPfl")).IsEnabled);
            Click(window, "RundownRemove");
            Assert.Equal(["Interlude", "Premier"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));

            var ready = Media("Direct", 1, Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"));
            window.InsertRundownTrack(ready, 0);
            var committed = Assert.IsType<RundownRow>(rundown.Items[0]);
            var audio = players.PrepareRundownAsync(PlayerId.DeckA, committed.Media, committed.Display, default)
                .GetAwaiter().GetResult();
            committed.Audio = audio;
            players.SetRundownLaunch(new RundownLaunch(null, audio, RundownTransition.Auto, true));
            players.Read(new byte[RoutingMatrix.ChannelCount * sizeof(float)]);
            Assert.True(audio.Started);

            Click(window, "RundownRemove");
            rundown.SelectedItem = rows[0];
            Click(window, "RundownFirst");
            Assert.Equal(["Direct", "Premier", "Interlude"], rundown.Items.OfType<RundownRow>().Select(row => row.Title));
            Assert.Equal(1, players[PlayerId.DeckA].Snapshot.Frames);
        }
        finally
        {
            output.DisposeAsync().AsTask().GetAwaiter().GetResult();
            players.DisposeAsync().AsTask().GetAwaiter().GetResult();
            app.Shutdown();
            folder.Delete(true);
        }
    }

    private static void Click(Window window, string name)
    {
        var button = Assert.IsType<Button>(window.FindName(name));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void HideFromDesktop(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -20_000;
        window.ShowActivated = window.ShowInTaskbar = false;
    }

    private static MediaRow Media(string title, int seconds, string? path = null) =>
        new(new MediaItem(seconds, path ?? title, title, null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null),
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
