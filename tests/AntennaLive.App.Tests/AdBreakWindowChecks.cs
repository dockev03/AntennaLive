using System.IO;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Integrations.OnAirDesk;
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
        await VerifyStopEndsTheBreakAsync(hide);
        await VerifyOneBadSoundHoldsTheBreakAsync(hide);
        await VerifyOnlyStudioBreaksStartAsync(hide);
        await VerifyBreakGivenBackStartsOnTimeAsync(hide);
        await VerifyNothingStartsBeforeTheHourAsync(hide);
        await VerifyReleaseDuringTheBreakAsync(hide);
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
        /// <summary>L'antenne est prise et confirmée avant d'ouvrir la fenêtre, comme après un arrêt brutal.</summary>
        public bool TakesAir { get; init; } = true;

        public async Task PairAsync()
        {
            Assert.Equal(PortalPairOutcome.Paired, await Service.PairAsync("portail.example.test", FakePortal.Code, default));
            if (TakesAir)
                await TakeAirAsync();
        }

        private async Task TakeAirAsync()
        {
            Service.Air.Set(true);
            Service.Air.Acknowledge(Service.Air.Take);
            await Service.SynchronizePlanAsync(default);
            Assert.True(Service.Air.CanLaunch);
        }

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

        /// <summary>Une fermeture normale rend l'antenne : la reprendre avant chaque nouvelle fenêtre.</summary>
        public async Task AttachAsync(Session session)
        {
            if (TakesAir && !Service.Air.IsTaken)
                await TakeAirAsync();
            session.Window.InitializePortal(Service, preferences);
        }

        public async ValueTask DisposeAsync()
        {
            await Service.Air.FlushAsync(default); // Plus rien n'écrit dans le dossier supprimé.
            Service.Dispose();
            client.Dispose();
            try { folder.Delete(recursive: true); }
            catch (IOException) { /* Un son encore ouvert : le dossier temporaire reste. */ }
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
            await portal.AttachAsync(session);
            await session.AddTrackAsync("Avant", 240);
            await session.AddTrackAsync("Après", 5);

            // Un seul son manque : l'écran se montre entier, avec la raison, puis se complète.
            await portal.PublishAsync(session, screen);
            await FaderStudio.UntilAsync(() =>
            {
                session.Window.RefreshAdBreaks();
                return session.Rows.Length == 5;
            }, "écran proposé");
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));
            Assert.Equal([false, true, false], session.Rows[1..4].Select(row => row.IsMissing));
            await RefusedAsync(session.Rows[1], Notice(AdBreakRefusal.MissingSound));
            // POR-14 : annoncée une fois au conducteur, avec ses sons manquants.
            Assert.Equal((portal.Service.Plan!.Revision, 1), (portal.Service.Applied!.Value.Revision, portal.Service.Applied.Value.Missing));
            Assert.Empty(portal.Service.Applied.Value.Kept);
            portal.Fake.Repair(late);
            await portal.SyncAsync(session);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));
            var rows = session.Rows[1..4];
            Assert.All(rows, row => Assert.True(row.IsPlayable));
            await RefusedAsync(rows[0], "");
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

            // Souple, il se déplace d'un bloc, seulement là où il tient dans sa fenêtre ; il part alors à son rang.
            session.Window.DropRundownRow(rows[1], 0);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));
            Assert.Equal(PortalText.ScreenOutside(due.ToLocalTime(), due.AddMinutes(15).ToLocalTime()), session.Find<TextBlock>("Error").Text);
            session.Window.DropRundownRow(rows[1], 5);
            session.Window.RefreshAdBreaks();
            Assert.Equal(["Avant", "Après", "jingle 0", "spot 1", "spot 2"], Titles(session));
            Assert.Null(session.Rows[2].Fixed);
            session.Window.DropRundownRow(session.Rows[2], 1);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "spot 2", "Après"], Titles(session));

            // Le plan fait foi : heure stricte (elle ne se déplace plus), puis un seul son, puis retour.
            await portal.PublishAsync(session, portal.Fake.Screen(id, due, "strict", (jingle, "jingle", .5), (spot, "spot", 1.5)));
            Assert.Equal(["Avant", "jingle 0", "spot 1", "Après"], Titles(session));
            Assert.Equal(FixedTimeMode.Hard, session.Rows[1].Fixed!.Value.Mode);
            session.Window.DropRundownRow(session.Rows[1], 4);
            Assert.Equal(["Avant", "jingle 0", "spot 1", "Après"], Titles(session));
            Assert.Equal(PortalText.ScreenStrict, session.Find<TextBlock>("Error").Text);
            await portal.PublishAsync(session, portal.Fake.Screen(id, due, "soft", (jingle, "jingle", .5)));
            Assert.Equal(["Avant", "jingle 0", "Après"], Titles(session));
            await portal.PublishAsync(session, screen);
            Assert.Equal(5, session.Rows.Length);
            ids = [.. session.Rows.Select(row => row.Id)];
        }

        // Redémarrage : les lignes retrouvent leur copie, sans doublon ; retirées du plan, elles disparaissent.
        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        Assert.True(restarted.Rows[1].IsMissing);
        await portal.AttachAsync(restarted);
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
        await portal.AttachAsync(session);
        await portal.PublishAsync(session, screen);
        await FaderStudio.UntilAsync(() =>
        {
            session.Window.RefreshAdBreaks();
            return session.Rows.Count(row => row.IsAdBreak) == count;
        }, "écran proposé");
        return [.. session.Rows.Where(row => row.IsAdBreak)];
    }

    private static string Notice(AdBreakRefusal refusal, bool airTaken = true) => PortalText.Refusal(refusal, airTaken);

    private static Task RefusedAsync(RundownRow row, string notice) =>
        FaderStudio.UntilAsync(() => row.AdBreakNotice == notice, $"écran refusé : {notice}");

    /// <summary>Le bouton, les faders et la suite automatique passent tous par la même règle.</summary>
    private static async Task NothingToLaunchAsync(FaderStudio studio, Session session)
    {
        session.Click("StartRundownButton");
        await Task.Delay(400); // Rien ne doit partir : il n'y a pas d'état à attendre.
        Assert.Null(studio.Faders.PlanOf(PlayerId.DeckA)?.Launch);
        Assert.Null(studio.Faders.PlanOf(PlayerId.DeckB)?.Launch);
        Assert.All(session.Rows, row => Assert.Null(row.StartedAt));
    }

    private static void ClickDeck(Session session, PlayerId deck, string button)
    {
        var view = session.Find<DeckView>(deck == PlayerId.DeckA ? "DeckA" : "DeckB");
        Assert.IsType<Button>(view.FindName(button)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    /// <summary>Manuel : l'animateur lance le premier son, tout l'écran suit, le titre d'après attend.</summary>
    private static async Task VerifyManualPlaysTheWholeBreakAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var jingle = portal.Fake.AddSound(portal.Wave(.5));
        var spot = portal.Fake.AddSound(portal.Wave(1));
        var screenId = Guid.NewGuid();
        var screen = portal.Fake.Screen(screenId, DateTimeOffset.Now, "soft",
            (jingle, "jingle", .5), (spot, "spot", 1), (jingle, "jingle", .5));
        await using (var session = await Session.StartAsync(hide, studio, RundownMode.Manual))
        {
            await ProposeAsync(portal, session, screen, 3);
            await session.AddTrackAsync("Après", 2);
            var rows = session.Rows;
            Assert.Equal(["jingle 0", "spot 1", "jingle 2", "Après"], Titles(session));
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

            // Gardé à part (POR-17) : même le conducteur supprimé, il ne repart pas.
            var first = (await session.Rundowns.ListAsync(default)).Single(info => info.Id != second.Id);
            await session.Rundowns.DeleteAsync(first.Id, default);
            Assert.Contains(screenId, await session.Rundowns.ListStartedAdBreaksAsync(default));
        }

        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        await portal.AttachAsync(restarted);
        await Task.Delay(300); // Laisse relire les écrans passés.
        await portal.SyncAsync(restarted);
        Assert.Empty(restarted.Rows);
    }

    /// <summary>Stop arrête l'écran pour de bon : ni le bouton, ni le lecteur, ni un redémarrage ne le relancent (POR-17).</summary>
    private static async Task VerifyStopEndsTheBreakAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(2));
        await using (var session = await Session.StartAsync(hide, studio, RundownMode.Manual))
        {
            var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now, "soft",
                (spot, "spot", 2), (spot, "spot", 2)), 2);
            await Session.ReadyAsync(rows[0]);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");
            var deck = rows[0].Audio!.Deck;
            var started = rows[0].StartedAt;
            ClickDeck(session, deck, "StopButton");
            await FaderStudio.UntilAsync(() => !studio.IsPlaying(deck), "écran arrêté");
            await RefusedAsync(rows[1], Notice(AdBreakRefusal.AlreadyStarted));
            session.Click("StartRundownButton");
            ClickDeck(session, deck, "PlayButton");
            await Task.Delay(2500); // Au-delà de la fin prévue : rien ne doit repartir.
            Assert.False(studio.IsPlaying(PlayerId.DeckA) || studio.IsPlaying(PlayerId.DeckB));
            Assert.Null(rows[1].StartedAt);

            await session.AddTrackAsync("Après", 1);
            await Session.ReadyAsync(session.Rows[^1]);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => session.Rows[^1].StartedAt is not null, "titre suivant");
            Assert.Equal((started, null), (rows[0].StartedAt, rows[1].StartedAt));
            Assert.True(await ((IRundownHost)session.Window).FlushAsync());
            // Les lecteurs survivent à la fenêtre : sans cette attente, le titre jouerait encore après le redémarrage.
            await FaderStudio.UntilAsync(() => !studio.IsPlaying(PlayerId.DeckA) && !studio.IsPlaying(PlayerId.DeckB), "titre fini");
        }

        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual);
        await portal.AttachAsync(restarted);
        await Task.Delay(300); // Laisse relire les écrans passés.
        await portal.SyncAsync(restarted);
        Assert.Equal(2, restarted.Rows.Count(row => row.IsAdBreak)); // Les deux lignes passées, rien de reposé.
        restarted.Click("StartRundownButton");
        await Task.Delay(300);
        Assert.False(studio.IsPlaying(PlayerId.DeckA) || studio.IsPlaying(PlayerId.DeckB));
    }

    /// <summary>Un seul son manquant, illisible ou périmé : tout l'écran attend, avec la raison, et la suite passe.</summary>
    private static async Task VerifyOneBadSoundHoldsTheBreakAsync(Action<Window> hide)
    {
        foreach (var refusal in new[] { AdBreakRefusal.MissingSound, AdBreakRefusal.UnreadableSound, AdBreakRefusal.ExpiredSound })
        {
            await using var studio = new FaderStudio();
            await studio.StartAsync(online: false);
            await using var portal = new Portal(studio);
            await portal.PairAsync();
            var good = portal.Fake.AddSound(portal.Wave(.5));
            var bad = refusal switch
            {
                AdBreakRefusal.MissingSound => portal.Fake.AddSound(portal.Wave(1), [1, 2, 3]),
                AdBreakRefusal.UnreadableSound => portal.Fake.AddSound([.. Enumerable.Repeat((byte)7, 5000)]),
                _ => portal.Fake.AddSound(portal.Wave(1))
            };
            if (refusal == AdBreakRefusal.ExpiredSound)
                portal.Fake.Expiry[bad] = DateTimeOffset.Now.AddSeconds(-1);
            await using var session = await Session.StartAsync(hide, studio, RundownMode.Auto);
            var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now, "soft",
                (good, "jingle", .5), (bad, "spot", 1), (good, "jingle", .5)), 3);
            Assert.Equal(["jingle 0", "spot 1", "jingle 2"], Titles(session));
            await RefusedAsync(session.Rows[0], Notice(refusal));
            Assert.Contains(Notice(refusal), session.Rows[0].Badge, StringComparison.Ordinal);
            await FaderStudio.UntilAsync(() => session.Find<TextBlock>("RundownStatus").Text.Contains(Notice(refusal), StringComparison.Ordinal),
                "raison sous le conducteur");
            await NothingToLaunchAsync(studio, session);

            await session.AddTrackAsync("Après", 1);
            var next = session.Rows.Single(row => !row.IsAdBreak);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => next.StartedAt is not null, "titre suivant lancé");
            Assert.All(session.Rows.Where(row => row.IsAdBreak), row => Assert.Null(row.StartedAt));
        }
    }

    /// <summary>Écran du H24, sans détenteur, ou antenne pas prise : grisé, rien ne le lance, ni la main ni Auto (POR-16).</summary>
    private static async Task VerifyOnlyStudioBreaksStartAsync(Action<Window> hide)
    {
        foreach (var (air, taken, refusal) in new[]
        {
            ("h24", true, AdBreakRefusal.H24), (null, true, AdBreakRefusal.NoHolder), ("studio", false, AdBreakRefusal.NotConfirmed)
        })
        {
            await using var studio = new FaderStudio();
            await studio.StartAsync(online: false);
            await using var portal = new Portal(studio) { TakesAir = taken };
            portal.Fake.Air = air;
            await portal.PairAsync();
            var spot = portal.Fake.AddSound(portal.Wave(.5));
            await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
            var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now, "strict",
                (spot, "spot", .5), (spot, "spot", .5)), 2);
            await RefusedAsync(rows[0], Notice(refusal, taken));
            Assert.True(rows[1].IsAdBreakRefused);
            await NothingToLaunchAsync(studio, session);
            session.Find<ComboBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
            await NothingToLaunchAsync(studio, session);
        }
    }

    /// <summary>Passé du H24 au studio pendant le direct, même après avoir été dépassé, il part à son heure.</summary>
    private static async Task VerifyBreakGivenBackStartsOnTimeAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(.5));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Auto);
        var id = Guid.NewGuid();
        var wanted = DateTimeOffset.Now.AddSeconds(8);
        var at = wanted.AddTicks(-(wanted.Ticks % TimeSpan.TicksPerSecond));
        portal.Fake.Air = "h24";
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(id, at, "strict", (spot, "spot", .5)), 1);
        await RefusedAsync(rows[0], Notice(AdBreakRefusal.H24));
        await session.AddTrackAsync("En cours", 30);
        var playing = session.Rows.Single(row => !row.IsAdBreak);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => playing.StartedAt is not null, "titre lancé");

        portal.Fake.Air = "studio";
        await portal.PublishAsync(session, portal.Fake.Screen(id, at, "strict", (spot, "spot", .5)));
        await FaderStudio.UntilAsync(() => session.Rows is [_, { IsAdBreak: true, AdBreakNotice: "" }], "écran reposé après le titre");
        var screen = session.Rows[1];
        while (DateTimeOffset.Now < at.AddSeconds(-.5))
        {
            Assert.Null(screen.StartedAt);
            await Task.Delay(50);
        }
        await FaderStudio.UntilAsync(() => session.Rows[1].StartedAt is not null, "écran à l'heure");
        Assert.InRange((session.Rows[1].StartedAt!.Value - at).TotalSeconds, -.05, 1);
    }

    /// <summary>Jamais avant son heure, même à la main : la suite passe devant, ou rien ne part.</summary>
    private static async Task VerifyNothingStartsBeforeTheHourAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var portal = new Portal(studio);
        await portal.PairAsync();
        var spot = portal.Fake.AddSound(portal.Wave(.5));
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now.AddMinutes(2), "soft",
            (spot, "spot", .5)), 1);
        await Session.ReadyAsync(rows[0]);
        await NothingToLaunchAsync(studio, session);
        Assert.Equal(PortalText.ScreenTooEarly, session.Find<TextBlock>("Error").Text);

        await session.AddTrackAsync("Devant", 2);
        await FaderStudio.UntilAsync(() => session.Rows[0].Title == "Devant", "titre passé devant");
        await Session.ReadyAsync(session.Rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => session.Rows[0].StartedAt is not null, "titre lancé");
        Assert.Null(session.Rows[1].StartedAt);
    }

    /// <summary>Antenne rendue pendant un écran : garder l'antenne, finir d'abord, ou arrêter (POR-18).</summary>
    private static async Task VerifyReleaseDuringTheBreakAsync(Action<Window> hide)
    {
        foreach (var choice in new[] { ReleaseChoice.Finish, ReleaseChoice.Stop })
        {
            await using var studio = new FaderStudio();
            await studio.StartAsync(online: false);
            await using var portal = new Portal(studio);
            await portal.PairAsync();
            var spot = portal.Fake.AddSound(portal.Wave(1.5));
            var protector = new SecretProtector();
            var preferences = new IntegrationPreferences(studio.Settings, protector);
            var webhookSettings = new WebhookPreferences(studio.Settings, protector);
            using var webhooks = new WebhookService(webhookSettings, TimeProvider.System, NullLogger<WebhookService>.Instance);
            using var state = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, new OnAirDeskSimulator());
            await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual);
            session.Window.InitializeIntegrations(preferences, state, webhookSettings, webhooks);
            var banner = Assert.IsType<StudioBannerModel>(session.Find<StudioBanner>("Banner").DataContext);
            var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now, "soft",
                (spot, "spot", 1.5), (spot, "spot", 1.5)), 2);
            Assert.True(banner.AzuraCastPanel.LiveExpected); // Reprise gardée par le portail.
            Assert.True(studio.Players.Starts.OnAir);
            await Session.ReadyAsync(rows[0]);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "écran lancé");

            session.Window.AskReleaseDuringAdBreak = () => ReleaseChoice.Cancel;
            banner.AzuraCastPanel.ToggleAirCommand.Execute(null);
            Assert.True(banner.AzuraCastPanel.LiveExpected);
            session.Window.AskReleaseDuringAdBreak = () => choice;
            banner.AzuraCastPanel.ToggleAirCommand.Execute(null);
            if (choice == ReleaseChoice.Finish)
            {
                Assert.True(banner.AzuraCastPanel.LiveExpected);
                Assert.Equal(PortalText.AirReleasing, banner.Notices.Air);
                await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "écran fini d'abord");
                Assert.True(portal.Service.Air.IsTaken);
            }
            await FaderStudio.UntilAsync(() => !banner.AzuraCastPanel.LiveExpected, "antenne rendue");
            Assert.Equal((false, false), (portal.Service.Air.IsTaken, studio.Players.Starts.OnAir));
            Assert.Equal(choice == ReleaseChoice.Finish, rows[1].StartedAt is not null);
            await FaderStudio.UntilAsync(() => !studio.IsPlaying(PlayerId.DeckA) && !studio.IsPlaying(PlayerId.DeckB), "silence");
        }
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
        var rows = await ProposeAsync(portal, session, portal.Fake.Screen(Guid.NewGuid(), DateTimeOffset.Now, "soft",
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
