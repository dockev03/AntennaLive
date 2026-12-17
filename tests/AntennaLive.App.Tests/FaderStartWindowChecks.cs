using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Fader start dans la vraie fenêtre, selon le mode du conducteur (X32-02). Appelé par <see cref="RundownWindowTests"/> :
/// WPF n'accepte qu'une application par processus.
/// </summary>
internal static class FaderStartWindowChecks
{
    private const int A = 9;
    private const int B = 10;

    public static async Task VerifyAsync(Action<Window> hide)
    {
        await RunAsync(hide, RundownMode.Manual, 2, VerifyManualAsync);
        await RunAsync(hide, RundownMode.Assisted, 1.5, VerifyChainSurvivesThePreviousFaderAsync);
        await RunAsync(hide, RundownMode.Assisted, 2, VerifyStopBreaksTheChainAsync);
        await RunAsync(hide, RundownMode.Assisted, 1, VerifyResumeArmsTheChainAsync);
        await RunAsync(hide, RundownMode.Auto, 2, VerifyEarlyStartInAutoAsync);
    }

    private static async Task RunAsync(Action<Window> hide, RundownMode mode, double seconds,
        Func<MainWindow, FaderStudio, RundownRow[], Task> verify)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        var media = new MediaRepository(studio.Database);
        var status = new X32StatusViewModel(studio.Console);
        using var mic = new MicOnAir(studio.Console, studio.Channels, studio.Preferences, TimeProvider.System);
        var window = new MainWindow(studio.Players, studio.Output, new RoutingSettings(studio.Settings, studio.Players),
            new FadePreferences(studio.Settings, studio.Players), () => throw new InvalidOperationException(), new FixedClock(),
            studio.Settings, new CartWallRepository(studio.Database), new CartridgeRepository(studio.Database),
            () => new CartridgePickerViewModel(media, new CategoryRepository(studio.Database)), status,
            () => new X32Window(new X32ViewModel(studio.Preferences, status, studio.Channels)), studio.Faders, mic);
        hide(window);
        try
        {
            window.Show();
            await window.LoadSettingsAsync(default);
            Find<Button>(window, "Connect").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FaderStudio.UntilAsync(() => Find<StackPanel>(window, "Transport").IsVisible, "sortie active");
            if (mode != RundownMode.Auto) // En Auto, la sélection du mode lance aussitôt le premier titre.
                Find<ComboBox>(window, "RundownModePicker").SelectedIndex = (int)mode;
            for (int i = 0; i < 3; i++)
                window.InsertRundownTrack(new MediaRow(studio.Media($"T{i + 1}", seconds), new CategoryChoice(null, "", "")), i);
            var rows = Find<DataGrid>(window, "RundownList").Items.OfType<RundownRow>().ToArray();
            await FaderStudio.UntilAsync(() => rows[0].Audio is not null && rows[1].Audio is not null, "titres prêts");
            if (mode != RundownMode.Auto)
                await ReadyAsync(studio, PlayerId.DeckA, rows[0]);
            await verify(window, studio, rows);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task VerifyManualAsync(MainWindow window, FaderStudio studio, RundownRow[] rows)
    {
        // Le thread UI est bloqué ici : seul un départ qui ne passe pas par lui peut sonner.
        Task.Run(() => studio.Console.Fader(A, .8f)).Wait();
        SpinWait.SpinUntil(() => studio.IsPlaying(PlayerId.DeckA), 2000);
        Assert.True(studio.IsPlaying(PlayerId.DeckA));

        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 observé");
        Assert.Equal("X32 · tranche 9 · fader levé", Deck(window, "DeckA").Fader.Text);
        Assert.Equal("X32 · tranche 10 · fader bas", Deck(window, "DeckB").Fader.Text);
        studio.Console.Fader(B, .8f);
        await studio.WhenAsync(PlayerId.DeckB, PlayerState.Playing);
        studio.Console.Fader(A, 0);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Loaded);
        Assert.True(studio.IsPlaying(PlayerId.DeckB));
        await studio.WhenAsync(PlayerId.DeckB, PlayerState.Played);
        await Task.Delay(200);
        Assert.False(rows[2].HasStarted); // Manuel : pas de suite.
    }

    private static async Task VerifyChainSurvivesThePreviousFaderAsync(MainWindow window, FaderStudio studio, RundownRow[] rows)
    {
        studio.Console.Fader(A, .8f);
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 observé");
        await ReadyAsync(studio, PlayerId.DeckB, rows[1]);
        studio.Console.Fader(B, .8f);
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "T2 lancé par-dessus T1");
        Assert.True(studio.IsPlaying(PlayerId.DeckA)); // Enchaînement Auto : T1 continue sous T2.
        studio.Console.Fader(A, 0);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Loaded);
        Assert.False(rows[2].HasStarted);
        await FaderStudio.UntilAsync(() => rows[2].HasStarted, "T3 enchaîné malgré la descente du fader A");
        await FaderStudio.UntilAsync(() => Deck(window, "DeckA").Fader.Foreground == System.Windows.Media.Brushes.Orange,
            "alerte fader bas en lecture");
    }

    private static async Task VerifyStopBreaksTheChainAsync(MainWindow window, FaderStudio studio, RundownRow[] rows)
    {
        studio.Console.Fader(A, .8f);
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 observé");
        await ReadyAsync(studio, PlayerId.DeckB, rows[1]);
        studio.Console.Fader(A, 0);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Loaded);
        await Task.Delay(300);
        Assert.False(rows[1].HasStarted);

        await FaderStudio.UntilAsync(() => studio.Faders.PlanOf(PlayerId.DeckA) is { CanPlayLoaded: true }, "T1 relançable au fader");
        studio.Console.Fader(A, .8f); // Remonté sans autre départ : le même titre repart du début.
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Playing);
        studio.Console.Fader(A, 0);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Loaded);
        await Task.Delay(100);
        Assert.False(rows[1].HasStarted);

        await ReadyAsync(studio, PlayerId.DeckB, rows[1]);
        studio.Console.Fader(B, .8f);
        await studio.WhenAsync(PlayerId.DeckB, PlayerState.Playing);
        await FaderStudio.UntilAsync(() => rows[2].HasStarted, "suite réarmée par le fader B");
    }

    private static async Task VerifyResumeArmsTheChainAsync(MainWindow window, FaderStudio studio, RundownRow[] rows)
    {
        studio.Console.Fader(A, .8f);
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 observé");
        Deck(window, "DeckA").PauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Paused);
        studio.Console.Fader(A, 0);
        await Task.Delay(150);
        Assert.Equal(PlayerState.Paused, studio.State(PlayerId.DeckA)); // Baisser ne rembobine pas une pause.
        studio.Console.Fader(A, .8f);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Playing);
        await FaderStudio.UntilAsync(() => rows[1].HasStarted, "T2 enchaîné après la reprise");
    }

    private static async Task VerifyEarlyStartInAutoAsync(MainWindow window, FaderStudio studio, RundownRow[] rows)
    {
        rows[0].Transition = RundownTransition.Cut;
        Find<ComboBox>(window, "RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 en Auto");
        await ReadyAsync(studio, PlayerId.DeckB, rows[1]);
        studio.Console.Fader(B, .8f);
        await studio.WhenAsync(PlayerId.DeckB, PlayerState.Playing);
        Assert.False(studio.IsPlaying(PlayerId.DeckA)); // Coupe sèche : T1 s'arrête au départ de T2.
        await FaderStudio.UntilAsync(() => rows[2].HasStarted, "T3 enchaîné");
    }

    // Un fader levé avant la publication du départ est ignoré, à raison : sur un poste lent, un délai fixe ne suffit pas.
    private static Task ReadyAsync(FaderStudio studio, PlayerId deck, RundownRow row) => FaderStudio.UntilAsync(
        () => row.Audio is { } audio && ReferenceEquals(studio.Faders.PlanOf(deck)?.Launch?.Next, audio), $"départ au fader publié sur {deck}");

    private static T Find<T>(Window window, string name) => Assert.IsType<T>(window.FindName(name));
    private static DeckView Deck(Window window, string name) => Find<DeckView>(window, name);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 12, 16, 9, 0, 0, TimeSpan.FromHours(1));
    }
}
