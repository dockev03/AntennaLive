using System.IO;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

/// <summary>
/// Écrans publicitaires dans la vraie fenêtre (POR-04), avec le faux portail et de vrais sons. Appelé par
/// <see cref="RundownWindowTests"/>.
/// </summary>
internal static class AdBreakWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await VerifyPlanAndLockAsync(hide);
        await VerifyManualPlaysTheWholeBreakAsync(hide);
        await VerifyStopInterruptsTheBreakAsync(hide);
        await VerifyNothingStartsAfterTheWindowAsync(hide);
        await VerifyHardHourWaitsForTheBreakAsync(hide);
        await VerifyStrictBreakStartsOnTimeAsync(hide);
    }

    private sealed class Portal : IAsyncDisposable
    {
        private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("antennalive-adbreak-");
        private readonly ManualTime time = new(DateTimeOffset.UtcNow);
        private readonly PortalClient client;
        private readonly PortalPreferences preferences;
        private readonly FaderStudio studio;

        public Portal(FaderStudio studio)
        {
            this.studio = studio;
            Fake = new FakePortal(time);
            client = new PortalClient(Fake, time);
            preferences = new PortalPreferences(studio.Settings, new SecretProtector());
            Service = new PortalService(preferences, client, new PortalPlanStore(folder.FullName),
                new PortalMediaCache(Path.Combine(folder.FullName, "media")), time, NullLogger<PortalService>.Instance);
        }

        public FakePortal Fake { get; }
        public PortalService Service { get; }

        public async Task PairAsync() =>
            Assert.Equal(PortalPairOutcome.Paired, await Service.PairAsync("portail.example.test", FakePortal.Code, default));

        public byte[] Wave(double seconds) => File.ReadAllBytes(studio.WriteWave(seconds));

        public async Task PublishAsync(Session session, params object[] screens)
        {
            Fake.Publish(screens);
            await SyncAsync(session);
        }

        public async Task SyncAsync(Session session)
        {
            time.Advance(60); // Passe le délai de nouvel essai d'une copie refusée.
            await Service.SynchronizePlanAsync(default);
            await Service.SynchronizeMediaAsync(default);
            session.Window.RefreshAdBreaks();
        }

        public void Attach(Session session) => session.Window.InitializePortal(Service, preferences);

        public ValueTask DisposeAsync()
        {
            Service.Dispose();
            client.Dispose();
            try { folder.Delete(recursive: true); }
            catch (IOException) { /* Un son encore ouvert : le dossier temporaire reste. */ }
            return ValueTask.CompletedTask;
        }
    }

    private static string[] Titles(Session session) => [.. session.Rows.Select(row => row.Title)];

    private static async Task VerifyPlanAndLockAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var id = Guid.NewGuid();
        var due = DateTimeOffset.Now.AddMinutes(4);
        var jingle = portal.Fake.AddSound(portal.Wave(.5));
        var late = portal.Fake.AddSound(portal.Wave(1), [1, 2, 3]);
        var spot = portal.Fake.AddSound(portal.Wave(1.5));
        var screen = portal.Fake.Screen(id, due, "soft", (jingle, "jingle", .5), (late, "spot", 1), (spot, "spot", 1.5));
        Guid[] ids;
        await using (var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false))
        {
            portal.Attach(session);
            await session.AddTrackAsync("Avant", 240);
            await session.AddTrackAsync("Après", 5);

            // Un seul son manque : l'écran se propose avec les autres, puis se complète.
            await portal.PublishAsync(session, screen);
            await FaderStudio.UntilAsync(() =>
            {
                session.Window.RefreshAdBreaks();
                return session.Rows.Length == 4;
            }, "écran proposé");
            Assert.Equal(["Avant", "jingle 0", "spot 2", "Après"], Titles(session));
            // POR-14 : annoncée une fois au conducteur, avec ses sons manquants.
            Assert.Equal((portal.Service.Plan!.Revision, 1), (portal.Service.Applied!.Value.Revision, portal.Service.Applied.Value.Missing));
            Assert.Empty(portal.Service.Applied.Value.Kept);
            portal.Fake.Repair(late);
            await portal.SyncAsync(session);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));
            var rows = session.Rows[1..4];
            Assert.Equal(rows.Select(row => row.AdBreak), rows.Select(row => row.Display.AdBreak)); // Cité dans le passage réel (POR-05).
            Assert.Equal([RundownTransition.Cut, RundownTransition.Cut, RundownTransition.Auto], rows.Select(row => row.Transition));
            Assert.Equal((FixedTimeMode.Soft, null, null), (rows[0].Fixed!.Value.Mode, rows[1].Fixed, rows[2].Fixed));

            // Verrouillé : ni retrait, ni déplacement, ni réglage, ni ligne au milieu, ni annulation.
            session.Find<DataGrid>("RundownList").SelectedItem = rows[1];
            foreach (var name in new[] { "RundownRemove", "RundownFirst", "RundownRequired", "RundownCutCandidate", "RundownFixed", "RundownReplace" })
                Assert.False(session.Find<Button>(name).IsEnabled, name);
            session.Window.RemoveRundownRow(rows[0]);
            session.Window.MoveRundownRow(rows[2], 0);
            await session.Media.SaveBatchAsync([studio.Media("Glissé", 2)], default);
            var track = (await session.Media.ListAsync(default)).Single(item => item.Title == "Glissé");
            session.Window.InsertRundownTrack(new MediaRow(track, new CategoryChoice(null, "", "")), 2);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Glissé", "Après"], Titles(session));
            session.Window.MoveRundownRow(session.Rows[5], 2);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après", "Glissé"], Titles(session));
            session.Click("RundownUndo");
            session.Click("RundownUndo");
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));

            // Le plan fait foi : heure stricte, puis plus de spot, puis retour.
            await portal.PublishAsync(session, portal.Fake.Screen(id, due, "strict", (jingle, "jingle", .5), (spot, "spot", 1.5)));
            Assert.Equal(["Avant", "jingle 0", "spot 1", "Après"], Titles(session));
            Assert.Equal(FixedTimeMode.Hard, session.Rows[1].Fixed!.Value.Mode);
            await portal.PublishAsync(session, portal.Fake.Screen(id, due, "soft", (jingle, "jingle", .5)));
            Assert.Equal(["Avant", "Après"], Titles(session));
            await portal.PublishAsync(session, screen);
            Assert.Equal(5, session.Rows.Length);
            ids = [.. session.Rows.Select(row => row.Id)];
        }

        // Redémarrage : les lignes retrouvent leur copie, sans doublon ; retirées du plan, elles disparaissent.
        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        Assert.True(restarted.Rows[1].IsMissing);
        portal.Attach(restarted);
        await portal.SyncAsync(restarted);
        Assert.Equal(ids, restarted.Rows.Select(row => row.Id));
        Assert.All(restarted.Rows, row => Assert.True(row.IsPlayable));
        await portal.PublishAsync(restarted);
        await FaderStudio.UntilAsync(() =>
        {
            restarted.Window.RefreshAdBreaks();
            return restarted.Rows.Length == 2;
        }, "écran retiré du plan");
    }

    private static async Task<RundownRow[]> ProposeAsync(Portal portal, Session session, object screen, int count)
    {
        portal.Attach(session);
        await portal.PublishAsync(session, screen);
        await FaderStudio.UntilAsync(() =>
        {
            session.Window.RefreshAdBreaks();
            return session.Rows.Count(row => row.IsAdBreak) == count;
        }, "écran proposé");
        return [.. session.Rows.Where(row => row.IsAdBreak)];
    }

    /// <summary>Manuel : l'animateur lance le premier son, tout l'écran suit, le titre d'après attend.</summary>
    private static async Task VerifyManualPlaysTheWholeBreakAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var jingle = portal.Fake.AddSound(portal.Wave(.5));
        var unreadable = portal.Fake.AddSound([.. Enumerable.Repeat((byte)7, 5000)]);
        var spot = portal.Fake.AddSound(portal.Wave(1));
        var screenId = Guid.NewGuid();
        var screen = portal.Fake.Screen(screenId, DateTimeOffset.Now.AddMinutes(2), "soft",
            (jingle, "jingle", .5), (unreadable, "spot", 1), (spot, "spot", 1), (jingle, "jingle", .5));
        await using (var session = await Session.StartAsync(hide, studio, RundownMode.Manual))
        {
            await ProposeAsync(portal, session, screen, 4);
            await session.AddTrackAsync("Après", 2);
            // Le son illisible est écarté dès que sa préparation échoue.
            await FaderStudio.UntilAsync(() => session.Rows.Length == 4, "son illisible retiré");
            var rows = session.Rows;
            Assert.Equal(["jingle 0", "spot 2", "jingle 3", "Après"], Titles(session));
            await Session.ReadyAsync(rows[0]);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");

            // Vitesse bloquée, volume ramené vers la cible sans rien couper du son.
            var deck = session.Find<DeckView>(rows[0].Audio!.Deck == PlayerId.DeckA ? "DeckA" : "DeckB");
            await FaderStudio.UntilAsync(() => !Assert.IsAssignableFrom<UIElement>(deck.FindName("SpeedPanel")).IsEnabled, "vitesse bloquée");
            Assert.NotNull(rows[0].Media.Loudness.PeakDbfs); // Son constant : une crête, mais pas de volume.
            Assert.Equal((default, null), (rows[0].Media.AutoCues, rows[0].Media.Grid));
            Assert.Equal(TimeSpan.FromSeconds(.5), rows[0].Duration);

            // Commencé, il ne dépend plus du plan, et un autre conducteur attend sa fin.
            await portal.PublishAsync(session);
            // POR-14 : retiré après son départ, l'ancienne version est gardée et annoncée avec la révision.
            Assert.Equal([screenId], portal.Service.Applied!.Value.Kept);
            Assert.Equal(portal.Service.Plan!.Revision, portal.Service.Applied.Value.Revision);
            var second = await session.Rundowns.AddAsync("Suite", null, default);
            Assert.False(await session.Window.OpenRundownAsync(second.Id));
            await FaderStudio.UntilAsync(() => rows[2].StartedAt is not null, "écran joué en entier");
            Assert.NotNull(rows[1].StartedAt);
            await FaderStudio.UntilAsync(() => rows[2].IsPlayed, "dernier son fini");
            await Task.Delay(300); // Rien ne doit partir : il n'y a pas d'état à attendre.
            Assert.Null(rows[3].StartedAt);

            // Autre conducteur : l'écran déjà passé n'y revient pas.
            await portal.PublishAsync(session, screen);
            Assert.True(await session.Window.OpenRundownAsync(second.Id));
            session.Window.RefreshAdBreaks();
            Assert.Empty(session.Rows);
        }

        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        portal.Attach(restarted);
        await Task.Delay(300); // Laisse relire les écrans passés.
        await portal.SyncAsync(restarted);
        Assert.Empty(restarted.Rows);
    }

    /// <summary>L'animateur garde la main : Stop arrête l'écran, Lecture reprend au son suivant.</summary>
    private static async Task VerifyStopInterruptsTheBreakAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(2));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now.AddMinutes(1), "soft",
            (spot, "spot", 2), (spot, "spot", 2)), 2);
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");
        var deck = session.Find<DeckView>(rows[0].Audio!.Deck == PlayerId.DeckA ? "DeckA" : "DeckB");
        Assert.IsType<Button>(deck.FindName("StopButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(2500); // Au-delà de la fin prévue : rien ne doit repartir seul.
        Assert.Null(rows[1].StartedAt);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "écran repris");
    }

    /// <summary>Fenêtre finie : l'écran en cours continue, mais arrêté par l'animateur il ne repart plus.</summary>
    private static async Task VerifyNothingStartsAfterTheWindowAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        portal.Fake.Window = TimeSpan.FromSeconds(4);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(4));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        var end = DateTimeOffset.Now + portal.Fake.Window;
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), end - portal.Fake.Window, "soft",
            (spot, "spot", 4), (spot, "spot", 4), (spot, "spot", 4)), 3);
        await session.AddTrackAsync("Après", 1);
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "suite de l'écran en cours");
        Assert.True(rows[1].StartedAt > end);
        var deck = session.Find<DeckView>(rows[1].Audio!.Deck == PlayerId.DeckA ? "DeckA" : "DeckB");
        Assert.IsType<Button>(deck.FindName("StopButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        await Task.Delay(100); // Laisse passer un relevé de la file.
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => session.Rows[^1].StartedAt is not null, "titre suivant lancé");
        Assert.True(rows[2].IsSkipped);
    }

    private static async Task VerifyHardHourWaitsForTheBreakAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var first = portal.Fake.AddSound(portal.Wave(3));
        var second = portal.Fake.AddSound(portal.Wave(1.5));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Assisted);
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now.AddSeconds(30), "soft",
            (first, "spot", 3), (second, "spot", 1.5)), 2);
        await session.AddTrackAsync("Sauté", 5);
        await session.AddTrackAsync("Flash", 1);
        var flash = session.Rows[3];
        await Session.ReadyAsync(rows[0]);
        await Session.ReadyAsync(rows[1]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");
        session.Find<DataGrid>("RundownList").SelectedItem = flash;
        var at = DateTimeOffset.Now.AddSeconds(2);
        session.Window.AskFixedTime = _ => new(new FixedTime(new TimeOnly(at.Hour, at.Minute, at.Second), FixedTimeMode.Hard));
        session.Click("RundownFixed");
        await FaderStudio.UntilAsync(() => DateTimeOffset.Now > at.AddSeconds(.3), "heure passée");
        Assert.Null(flash.StartedAt);
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "second spot");
        await FaderStudio.UntilAsync(() => flash.StartedAt is not null, "flash après l'écran");
        Assert.True(flash.StartedAt - rows[1].StartedAt > TimeSpan.FromSeconds(1.3));
        Assert.True(session.Rows[2].IsSkipped);
    }

    private static async Task VerifyStrictBreakStartsOnTimeAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(1));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Assisted);
        await session.AddTrackAsync("En cours", 20);
        await session.AddTrackAsync("Suite", 3);
        var playing = session.Rows[0];
        await Session.ReadyAsync(playing);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => playing.StartedAt is not null, "titre lancé");
        session.Find<ComboBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
        var wanted = DateTimeOffset.Now.AddSeconds(4);
        var at = wanted.AddTicks(-(wanted.Ticks % TimeSpan.TicksPerSecond));
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), at, "strict", (spot, "spot", 1), (spot, "spot", 1)), 2);
        Assert.Equal(["En cours", "spot 0", "spot 1", "Suite"], Titles(session));
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran à l'heure");
        Assert.InRange((rows[0].StartedAt!.Value - at).TotalSeconds, -.05, 1);
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "second spot");
        await FaderStudio.UntilAsync(() => session.Rows[3].StartedAt is not null, "suite enchaînée");
    }
}
