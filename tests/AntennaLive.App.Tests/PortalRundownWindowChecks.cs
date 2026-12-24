using System.IO;
using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

/// <summary>
/// Conducteur du portail dans la vraie fenêtre (POR-11, POR-12) : chargement à la demande, écran posé une seule fois,
/// rechargement sans rien perdre de joué, puis annulation. Appelé par <see cref="RundownWindowTests"/>.
/// </summary>
internal static class PortalRundownWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        var folder = Directory.CreateTempSubdirectory("antennalive-portal-rundown-");
        var time = new ManualTime(DateTimeOffset.UtcNow);
        var portal = new FakePortal(time);
        var preferences = new PortalPreferences(studio.Settings, new SecretProtector());
        using var client = new PortalClient(portal, time);
        var library = new PortalLibraryRepository(studio.Database);
        using var service = new PortalService(preferences, client, new PortalPlanStore(folder.FullName),
            new PortalMediaCache(Path.Combine(folder.FullName, "media")), time, NullLogger<PortalService>.Instance,
            library, studio.Players, new PortalRundownStore(folder.FullName));
        Assert.Equal(PortalPairOutcome.Paired, await service.PairAsync("portail.example.test", FakePortal.Code, default));

        var chronicle = Guid.NewGuid();
        var screen = Guid.NewGuid();
        var sound = portal.AddSound(File.ReadAllBytes(studio.WriteWave(1)));
        var spot = portal.AddSound(File.ReadAllBytes(studio.WriteWave(1.5)));
        var due = DateTimeOffset.Now.AddMinutes(20);
        portal.Publish(portal.Chronicle(chronicle, "segment", due, null, sound),
            portal.Screen(screen, due, "soft", (spot, "spot", 1.5)));
        var date = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        var block = Guid.NewGuid();
        Guid first = Guid.NewGuid(), second = Guid.NewGuid(), third = Guid.NewGuid();
        portal.PublishRundowns(date, portal.Show(block, due, false,
            portal.Line(first, "sound", "Cinéma", planItemId: chronicle),
            portal.Line(second, "ad_break", "Écran", planItemId: screen),
            portal.Line(third, "mic", "Accueil", seconds: 30)));
        await SyncAsync();

        try
        {
            await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual); // Sortie ouverte : la chronique est jouée.
            session.Window.InitializePortal(service, preferences);
            session.Window.InitializePortalLibrary(library, session.Media);
            session.Window.AskPortalRundown = _ => 0;
            await session.Window.LoadPortalRundownAsync();
            await FaderStudio.UntilAsync(() =>
            {
                session.Window.RefreshAdBreaks();
                return session.Rows.Length == 3 && session.Rows[1].IsAdBreak;
            }, "écran posé à sa place");
            var played = session.Rows[0];
            Assert.Equal(["Cinéma", "spot 0", "Accueil"], Titles());

            await session.AddTrackAsync("Ajout", 2);
            // Dû dans 20 min : hors conducteur du portail, il serait repoussé en fin de liste (ADR-85).
            session.Window.RefreshAdBreaks();
            Assert.Equal(["Cinéma", "spot 0", "Accueil", "Ajout"], Titles());
            await Session.ReadyAsync(played);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => played.IsPlayed, "chronique jouée");

            portal.PublishRundowns(date, portal.Show(block, due, false,
                portal.Line(first, "sound", "Cinéma", planItemId: chronicle),
                portal.Line(second, "ad_break", "Écran", planItemId: screen),
                portal.Line(third, "mic", "Accueil", seconds: 45),
                portal.Line(Guid.NewGuid(), "note", "Nouveau")));
            await SyncAsync();
            await session.Window.ReloadPortalRundownAsync();
            session.Window.RefreshAdBreaks();

            Assert.Equal(["Cinéma", "spot 0", "Accueil", "Ajout", "Nouveau"], Titles());
            Assert.Same(played, session.Rows[0]);
            Assert.Equal(TimeSpan.FromSeconds(45), session.Rows[2].Duration);

            session.Click("RundownUndo");
            session.Window.RefreshAdBreaks();
            Assert.Single(session.Rows, row => row.IsAdBreak);
            Assert.Equal(TimeSpan.FromSeconds(30), session.Rows.Single(row => row.Title == "Accueil").Duration);

            // Rien ne doit plus écrire dans la base quand le dossier du studio est supprimé.
            Assert.True(await ((IRundownHost)session.Window).FlushAsync());

            string[] Titles() => [.. session.Rows.Select(row => row.Title)];
        }
        finally
        {
            try { folder.Delete(recursive: true); }
            catch (IOException) { /* Un son encore ouvert : le dossier temporaire reste. */ }
        }

        async Task SyncAsync()
        {
            time.Advance(60);
            await service.SynchronizePlanAsync(default);
            await service.SynchronizeRundownsAsync(default);
            await service.SynchronizeMediaAsync(default);
        }
    }
}
