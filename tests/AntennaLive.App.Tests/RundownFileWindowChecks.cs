using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using AntennaLive.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Conducteur enregistré et lignes spéciales dans la vraie fenêtre (CON-16, CON-13). Appelé par
/// <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class RundownFileWindowChecks
{
    private const int FaderB = 10;

    public static async Task VerifyAsync(Action<Window> hide)
    {
        await VerifyHoldAndRestartAsync(hide);
        await VerifyAutoPassesSpecialLinesAsync(hide);
        await VerifyOpeningDuringATrackAsync(hide);
        await VerifyListWindowAsync(hide);
        await VerifyOnAirDeskImportAsync(hide);
        await VerifyLightConductorAsync(hide);
    }

    /// <summary>PER-16 : mode en trois boutons, menu Ajouter, cadre de la ligne sélectionnée, alertes hors du défilement.</summary>
    private static async Task VerifyLightConductorAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);

        var modes = session.Find<ListBox>("RundownModePicker");
        var model = Assert.IsType<StudioBannerModel>(session.Find<StudioBanner>("Banner").DataContext);
        Assert.Equal([Strings.RundownManual, Strings.RundownAssisted, Strings.RundownAuto],
            modes.Items.OfType<ListBoxItem>().Select(item => item.Content));
        modes.SelectedIndex = (int)RundownMode.Assisted;
        Assert.Contains(Strings.RundownAssisted.ToUpperInvariant(), model.RundownModeText);

        var desk = session.Find<ScrollViewer>("Desk");
        Assert.False(session.Find<TextBlock>("Error").IsDescendantOf(desk));
        Assert.False(session.Find<TextBlock>("LimiterBadge").IsDescendantOf(desk));

        var panel = session.Find<Border>("SelectionPanel");
        var hint = session.Find<TextBlock>("SelectionHint");
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (panel.Visibility, hint.Visibility));

        var menu = session.Find<Popup>("RundownAddMenu");
        session.Window.AskRundownItem = (kind, _) => ($"{kind}", TimeSpan.FromSeconds(30));
        foreach (var name in new[] { "RundownAddStop", "RundownAddMicrophone", "RundownAddNote", "RundownAddComment" })
        {
            session.Click("RundownAddMenuButton");
            Assert.True(menu.IsOpen);
            session.Click(name);
            Assert.False(menu.IsOpen);
        }
        Assert.Equal([RundownItemKind.Stop, RundownItemKind.Microphone, RundownItemKind.Note, RundownItemKind.Comment],
            session.Rows.Select(row => row.Kind));

        // La dernière ligne ajoutée reste sélectionnée : son cadre la nomme.
        Assert.Equal((Visibility.Visible, Visibility.Collapsed), (panel.Visibility, hint.Visibility));
        Assert.EndsWith(session.Rows[3].Title, session.Find<TextBlock>("SelectionTitle").Text);

        // Un commentaire masqué n'a plus d'actions à l'écran.
        var comments = session.Find<CheckBox>("RundownShowComments");
        comments.IsChecked = false;
        comments.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(Visibility.Collapsed, panel.Visibility);

        session.Find<DataGrid>("RundownList").SelectedItem = null;
        Assert.Equal((Visibility.Collapsed, Visibility.Visible), (panel.Visibility, hint.Visibility));
        // Arrêter la PFL ne dépend pas de la sélection : il n'est pas dans le cadre.
        Assert.False(session.Find<Button>("RundownPflStop").IsDescendantOf(panel));
    }

    private static async Task VerifyOnAirDeskImportAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        await session.Media.SaveBatchAsync([
            studio.Media("Jingle", 2), studio.Media("Ambigu", 2), studio.Media("Ambigu", 2)
        ], default);
        var goal = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var desk = new OnAirDeskSimulator
        {
            Rundown = new("show", "Matinale", new(2026, 12, 19), goal, [
                new("one", "audio", "jingle", null, 2000, true),
                new("two", "audio", "Jingle", null, 2000, false),
                new("talk", "microphone", "Chronique au micro", null, 17000, false),
                new("ad", "audio", "Ambigu", null, 1200, false)
            ])
        };
        var protector = new SecretProtector();
        var preferences = new IntegrationPreferences(studio.Settings, protector);
        await preferences.SaveAsync(false, true, "https://desk.studio", "test-token", default);
        var webhookSettings = new WebhookPreferences(studio.Settings, protector);
        using var webhooks = new WebhookService(webhookSettings, TimeProvider.System, NullLogger<WebhookService>.Instance);
        using var state = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, desk);
        var journal = new AsRunRepository(studio.Database);
        using var plays = new OnAirDeskPlaySync(journal, preferences, desk, TimeProvider.System, NullLogger<OnAirDeskPlaySync>.Instance);
        session.Window.InitializeIntegrations(preferences, state, webhookSettings, webhooks);
        session.Window.InitializeOnAirDeskRundown(desk, plays);

        desk.Online = false;
        session.Click("ImportOnAirDesk");
        await FaderStudio.UntilAsync(() => session.Find<Button>("ImportOnAirDesk").IsEnabled, "échec de l’import");
        Assert.Empty(session.Rows);
        Assert.Single(await session.Rundowns.ListAsync(default));
        desk.Online = true;
        session.Click("ImportOnAirDesk");
        await FaderStudio.UntilAsync(() => session.Find<Button>("ImportOnAirDesk").IsEnabled, "import terminé");

        var rows = session.Rows;
        Assert.Equal(["one", "two", "talk", "ad"], rows.Select(row => row.Display.OnAirDesk?.ItemId));
        Assert.All(rows, row => Assert.Null(row.Fixed));
        Assert.Equal(RundownPriority.CutCandidate, rows[0].Priority);
        Assert.Equal(rows[0].Media.Id, rows[1].Media.Id);
        Assert.NotEqual(rows[0].Id, rows[1].Id);
        Assert.Equal(RundownItemKind.Microphone, rows[2].Kind);
        Assert.Equal(TimeSpan.FromSeconds(17), rows[2].Duration);
        Assert.True(rows[3].IsMissing);
        Assert.False(studio.IsPlaying(PlayerId.DeckA));
        Assert.False(studio.IsPlaying(PlayerId.DeckB));

        var imported = (await session.Rundowns.ListAsync(default)).Single(info => info.Name == "Matinale");
        Assert.Equal(goal, imported.TargetEndAt);
        Assert.StartsWith("Objectif de fin", session.Find<TextBlock>("RundownEndGoal").Text);
        var stored = await session.Rundowns.ListItemsAsync(imported.Id, default);
        Assert.Equal(rows.Select(row => row.Display.OnAirDesk), stored.Select(item => item.OnAirDesk));
    }

    internal sealed class Session : IAsyncDisposable
    {
        private readonly MicOnAir mic;

        private Session(FaderStudio studio, Action<Window> hide, IClock? rundownClock, AsRunRepository? asRun,
            AsRunService? asRunService)
        {
            Studio = studio;
            Media = new MediaRepository(studio.Database);
            var importer = new MediaImporter(Media);
            Rundowns = new RundownRepository(studio.Database, TimeProvider.System);
            var status = new X32StatusViewModel(studio.Console);
            var clock = rundownClock ?? new SystemClock();
            mic = new MicOnAir(studio.Console, studio.Channels, studio.Preferences, TimeProvider.System);
            Window = new MainWindow(studio.Players, studio.Output, new RoutingSettings(studio.Settings, studio.Players),
                new FadePreferences(studio.Settings, studio.Players), () =>
                {
                    var library = new LibraryWindow(new LibraryViewModel(Media, new CategoryRepository(studio.Database),
                        importer), studio.Output);
                    hide(library);
                    return library;
                }, clock,
                studio.Settings, new CartWallRepository(studio.Database), new CartridgeRepository(studio.Database),
                () => new CartridgePickerViewModel(Media, new CategoryRepository(studio.Database)), status,
                () => new X32Window(new X32ViewModel(studio.Preferences, status, studio.Channels)), studio.Faders, mic,
                rundownStore: new RundownStore(Rundowns, Media, new CategoryRepository(studio.Database), studio.Settings, clock, importer),
                asRun: asRun, asRunService: asRunService,
                explorerDrop: new ExplorerMediaDrop(Media, importer), categories: new CategoryRepository(studio.Database))
            {
                ConfirmRundown = _ => throw new InvalidOperationException("Confirmation inattendue."),
                AskRundownItem = (_, _) => throw new InvalidOperationException("Saisie inattendue.")
            };
            hide(Window);
        }

        public FaderStudio Studio { get; }
        public MainWindow Window { get; }
        public MediaRepository Media { get; }
        public RundownRepository Rundowns { get; }
        public RundownRow[] Rows => [.. Find<DataGrid>("RundownList").Items.OfType<RundownRow>()];

        public static async Task<Session> StartAsync(Action<Window> hide, FaderStudio studio, RundownMode mode, bool online = true,
            IClock? clock = null, AsRunRepository? asRun = null, AsRunService? asRunService = null)
        {
            var session = new Session(studio, hide, clock, asRun, asRunService);
            session.Window.Show();
            await session.Window.LoadSettingsAsync(default);
            if (online)
            {
                session.Click("Connect");
                await FaderStudio.UntilAsync(() => session.Find<StackPanel>("Transport").IsVisible, "sortie active");
                session.Find<ListBox>("RundownModePicker").SelectedIndex = (int)mode;
            }
            return session;
        }

        public T Find<T>(string name) => Assert.IsType<T>(Window.FindName(name));
        public void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        public async Task AddTrackAsync(string title, double seconds)
        {
            await Media.SaveBatchAsync([Studio.Media(title, seconds)], default);
            var item = (await Media.ListAsync(default)).Single(track => track.Title == title);
            Window.InsertRundownTrack(new MediaRow(item, new CategoryChoice(null, "", "")), int.MaxValue);
        }

        public static Task ReadyAsync(RundownRow row) => FaderStudio.UntilAsync(() => row.Audio is not null, $"{row.Title} préparé");

        public ValueTask DisposeAsync()
        {
            Window.Close();
            mic.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Assisté s'arrête sur Micro, le fader relance, puis l'application redémarre sur le même conducteur.</summary>
    private static async Task VerifyHoldAndRestartAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        Guid[] ids;
        await using (var session = await Session.StartAsync(hide, studio, RundownMode.Assisted))
        {
            Assert.StartsWith("Conducteur du ", session.Find<TextBlock>("RundownName").Text);
            await session.AddTrackAsync("T1", 1);
            session.Window.AskRundownItem = (kind, row) => ($"{kind} {row?.Title}".Trim(), TimeSpan.FromSeconds(30));
            session.Click("RundownAddMicrophone");
            session.Click("RundownAddComment");
            await session.AddTrackAsync("T2", 1);
            await session.AddTrackAsync("T3", 3);
            session.Click("RundownAddStop");
            var rows = session.Rows;
            Assert.Equal([RundownItemKind.Track, RundownItemKind.Microphone, RundownItemKind.Comment, RundownItemKind.Track,
                RundownItemKind.Track, RundownItemKind.Stop], rows.Select(row => row.Kind));

            // Modifier garde la place et l'identifiant ; la PFL est sans objet sur une ligne spéciale.
            session.Find<DataGrid>("RundownList").SelectedItem = rows[1];
            Assert.True(session.Find<Button>("RundownEdit").IsEnabled);
            Assert.False(session.Find<Button>("RundownPfl").IsEnabled);
            session.Click("RundownEdit");
            Assert.Equal((rows[1].Id, "Microphone Microphone"), (session.Rows[1].Id, session.Rows[1].Title));

            var comments = session.Find<CheckBox>("RundownShowComments");
            comments.IsChecked = false;
            comments.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(session.Rows[2].IsConcealed);

            rows = session.Rows;
            await Session.ReadyAsync(rows[0]);
            await Session.ReadyAsync(rows[3]);
            Assert.Equal((PlayerId.DeckA, PlayerId.DeckB), (rows[0].Audio!.Deck, rows[3].Audio!.Deck));
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null && rows[3].State == RundownRowState.Next, "T1 lancé");
            await studio.WhenAsync(PlayerId.DeckA, PlayerState.Played);
            await Task.Delay(300); // Rien ne doit partir : il n'y a pas d'état à attendre.
            Assert.False(studio.IsPlaying(PlayerId.DeckB));
            Assert.False(rows[1].IsPlayed);

            // Relance au fader : la ligne Micro et le commentaire sont passés, puis T3 s'enchaîne sans attendre.
            studio.Console.Fader(FaderB, .8f);
            await FaderStudio.UntilAsync(() => rows[1].IsPlayed && rows[2].IsPlayed, "lignes spéciales passées");
            Assert.Equal(rows[3].StartedAt, rows[1].StartedAt);
            await FaderStudio.UntilAsync(() => rows[4].StartedAt is not null, "T3 enchaîné");
            ids = [.. rows.Select(row => row.Id)];
        } // La fermeture écrit ce qui ne l'est pas encore.

        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        Assert.Equal(ids, restarted.Rows.Select(row => row.Id));
        Assert.Equal([true, true, true, true, true, false], restarted.Rows.Select(row => row.IsPlayed));
        Assert.Equal(["T1", "T2", "T3"], restarted.Rows.Where(row => row.IsPlayable).Select(row => row.Title));
        Assert.Equal("", restarted.Find<TextBlock>("RundownSaveStatus").Text);
    }

    private static async Task VerifyAutoPassesSpecialLinesAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        session.Window.AskRundownItem = (_, _) => ("Météo", TimeSpan.FromMinutes(1));
        await session.AddTrackAsync("T1", 1);
        session.Click("RundownAddStop");
        session.Click("RundownAddMicrophone");
        await session.AddTrackAsync("T2", 2);
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        await Session.ReadyAsync(rows[3]);
        session.Find<ListBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
        await FaderStudio.UntilAsync(() => rows[3].StartedAt is not null, "T2 enchaîné malgré Stop et Micro");
        Assert.All(rows, row => Assert.NotNull(row.StartedAt));
        Assert.Equal([true, true, true, false], rows.Select(row => row.IsPlayed));
    }

    /// <summary>Ouvrir un autre conducteur : le titre à l'antenne finit, rien ne part ensuite, chacun garde ses lignes.</summary>
    private static async Task VerifyOpeningDuringATrackAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        await session.AddTrackAsync("Avant", 3);
        await session.AddTrackAsync("Jamais", 1);
        var first = (await session.Rundowns.ListAsync(default)).Single();
        long media = (await session.Media.ListAsync(default)).Single(track => track.Title == "Jamais").Id;
        var second = await session.Rundowns.AddAsync("Suite", null, default);
        await session.Rundowns.SaveItemsAsync(second.Id,
        [
            new(Guid.NewGuid(), RundownItemKind.Note, null, "Déjà lue", null, default, default, DateTimeOffset.Now),
            new(Guid.NewGuid(), RundownItemKind.Track, media, "Jamais", null, default, default, null)
        ], default);

        var old = session.Rows;
        await Session.ReadyAsync(old[0]);
        await Session.ReadyAsync(old[1]);
        session.Find<ListBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto; // Lance « Avant ».
        await FaderStudio.UntilAsync(() => old[0].StartedAt is not null, "premier titre lancé");

        session.Window.ConfirmRundown = _ => false;
        Assert.False(await session.Window.OpenRundownAsync(second.Id));
        Assert.Equal(old, session.Rows);
        session.Window.ConfirmRundown = _ => true;
        Assert.True(await session.Window.OpenRundownAsync(second.Id));
        Assert.Equal(["Déjà lue", "Avant", "Jamais"], session.Rows.Select(row => row.Title));
        Assert.Equal("Suite", session.Find<TextBlock>("RundownName").Text);
        Assert.True(studio.IsPlaying(PlayerId.DeckA));
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Played);
        await Task.Delay(300);
        Assert.Null(session.Rows[2].StartedAt); // Mode Auto, mais rien ne part sans l'animateur.

        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => session.Rows[2].StartedAt is not null, "nouveau conducteur lancé");
        Assert.True(await ((IRundownHost)session.Window).FlushAsync());
        Assert.Equal([true, false], (await session.Rundowns.ListItemsAsync(first.Id, default)).Select(item => item.StartedAt is not null));
        var saved = await session.Rundowns.ListItemsAsync(second.Id, default);
        Assert.Equal(["Déjà lue", "Jamais"], saved.Select(item => item.Title));
        Assert.All(saved, item => Assert.NotNull(item.StartedAt));
    }

    private static async Task VerifyListWindowAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        session.Window.AskRundownItem = (_, _) => ("À préparer", default);
        session.Click("RundownAddNote");
        session.Click("RundownManage");
        var list = Assert.IsType<RundownListWindow>(session.Window.OwnedWindows.OfType<Window>().Single());
        hide(list);
        var choices = Assert.IsType<ListBox>(list.FindName("RundownChoices"));
        await FaderStudio.UntilAsync(() => choices.Items.Count == 1 && choices.IsEnabled, "liste chargée");
        Assert.Equal(1, Assert.IsType<RundownChoice>(choices.SelectedItem).Items);
        Press("NewRundown");
        await FaderStudio.UntilAsync(() => choices.Items.Count == 2 && choices.IsEnabled, "conducteur créé");
        bool closed = false;
        list.Closed += (_, _) => closed = true;
        Press("OpenRundown");
        await FaderStudio.UntilAsync(() => closed, "liste fermée après ouverture");
        Assert.Empty(session.Rows);

        void Press(string name) =>
            Assert.IsType<Button>(list.FindName(name)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private sealed class SystemClock : IClock
    {
        public DateTimeOffset Now => DateTimeOffset.Now;
    }
}
