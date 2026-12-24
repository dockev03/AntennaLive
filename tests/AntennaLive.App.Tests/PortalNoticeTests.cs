using System.IO;
using System.Net;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Alertes de dernière minute (POR-13), révision appliquée (POR-14) et marqueurs (POR-15).</summary>
public sealed class PortalNoticeTests : IAsyncLifetime
{
    private const string Address = "https://portail.example.test/";

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("antennalive-portal-notices-");
    private readonly ManualTime time = new();
    private readonly FakePortal portal;
    private readonly StudioDatabase database;
    private readonly List<IDisposable> owned = [];
    private readonly List<IAsyncDisposable> players = [];

    public PortalNoticeTests()
    {
        portal = new FakePortal(time);
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
    }

    public Task InitializeAsync() => database.InitializeAsync(default);

    public async Task DisposeAsync()
    {
        foreach (var item in owned)
            item.Dispose();
        foreach (var item in players)
            await item.DisposeAsync();
        SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }

    private sealed record Studio(PortalService Service, PortalInboxService Inbox, PortalReporter Reporter,
        PortalMarkers Markers, PortalNotices Notices, StudioPlayers Players);

    /// <summary>Une exécution de l'application sur la même base ; la recréer joue un redémarrage.</summary>
    private async Task<Studio> StartAsync()
    {
        var preferences = new PortalPreferences(new SettingRepository(database), new SecretProtector());
        await preferences.LoadAsync(default);
        var client = new PortalClient(portal, time);
        var studio = new StudioPlayers(time);
        players.Add(studio);
        var library = new PortalLibraryRepository(database);
        var service = new PortalService(preferences, client, new PortalPlanStore(directory.FullName),
            new PortalMediaCache(Path.Combine(directory.FullName, "media")), time, NullLogger<PortalService>.Instance,
            library, studio);
        var queue = new PortalPlayRepository(database);
        var journal = new AsRunService(studio, new AsRunRepository(database), NullLogger<AsRunService>.Instance, queue);
        var notices = new PortalNoticeRepository(database);
        var inbox = new PortalInboxService(preferences, client, service, notices, new PortalInboxStore(directory.FullName),
            time, NullLogger<PortalInboxService>.Instance);
        var reporter = new PortalReporter(queue, journal, service, preferences, client, time,
            NullLogger<PortalReporter>.Instance, notices);
        var markers = new PortalMarkers(notices, preferences, journal, time);
        var banner = new PortalNotices();
        banner.Attach(inbox, markers);
        owned.Add(service);
        owned.Add(inbox);
        owned.Add(reporter);
        if (!preferences.Current.IsPaired)
            Assert.Equal(PortalPairOutcome.Paired, await service.PairAsync(Address, FakePortal.Code, default));
        await service.LoadAsync(default);
        return new(service, inbox, reporter, markers, banner, studio);
    }

    private DateTimeOffset Due => time.GetUtcNow().AddMinutes(20);

    private byte[] Wave(double seconds, float level = .25f)
    {
        string path = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            float[] samples = [.. Enumerable.Repeat(level, (int)(seconds * Player.SampleRate) * 2)];
            writer.WriteSamples(samples, 0, samples.Length);
        }
        return File.ReadAllBytes(path);
    }

    [Fact]
    public async Task InboxIsReadEveryFiveSecondsOnAirAndThirtyOtherwise()
    {
        var studio = await StartAsync();
        await studio.Inbox.SynchronizeAsync(default);
        time.Advance(29);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Equal(1, portal.InboxReads);
        time.Advance(1);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Equal((2, 1), (portal.InboxReads, portal.InboxNotModified));

        studio.Inbox.SetLive(true);
        time.Advance(4);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Equal(2, portal.InboxReads);
        time.Advance(1);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Equal(3, portal.InboxReads);
    }

    [Fact]
    public async Task NewMessagesAreShownAndUnknownTypesIgnored()
    {
        var studio = await StartAsync();
        var replaced = Guid.NewGuid();
        var modified = Guid.NewGuid();
        portal.PublishInbox(portal.Message(replaced, "replaced", 3, Due),
            portal.Message(Guid.NewGuid(), "added", 3, Due, type: "chat"),
            portal.Message(modified, "postponed", 3, Due.AddMinutes(1), "Le billet"),
            portal.Message(Guid.NewGuid(), "withdrawn", 3, Due, seenAt: time.GetUtcNow()));
        await studio.Inbox.SynchronizeAsync(default);

        Assert.Equal([(replaced, PortalChange.Replaced, "La chronique éco"), (modified, PortalChange.Modified, "Le billet")],
            studio.Inbox.Alerts.Select(alert => (alert.Id, alert.Change, alert.Label)));
        studio.Notices.Refresh();
        Assert.Contains("La chronique éco", studio.Notices.Alerts[0].Text, StringComparison.Ordinal);
        Assert.Contains("MODIFIÉ", studio.Notices.Alerts[1].Text, StringComparison.Ordinal);
        Assert.True(studio.Notices.IsVisible);
        Assert.Empty(portal.Seen); // Rien n'est accusé sans l'animateur.

        // La fenêtre finie retire l'alerte, même hors ligne.
        portal.Online = false;
        time.Advance(36 * 60);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Empty(studio.Inbox.Alerts);
    }

    [Fact]
    public async Task HigherRevisionAsksForThePlanAtOnce()
    {
        var studio = await StartAsync();
        portal.Publish();
        await studio.Service.SynchronizePlanAsync(default);
        portal.PublishInbox(portal.Message(Guid.NewGuid(), "added", 1, Due));
        await studio.Inbox.SynchronizeAsync(default);
        Assert.False(studio.Service.IsPlanRequested);

        portal.PublishInbox(portal.Message(Guid.NewGuid(), "added", 2, Due));
        time.Advance(30);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.True(studio.Service.IsPlanRequested);
    }

    [Fact]
    public async Task SeenDuringAnOutageIsSentOnReturnAndSurvivesARestart()
    {
        var studio = await StartAsync();
        var message = Guid.NewGuid();
        portal.PublishInbox(portal.Message(message, "added", 1, Due));
        await studio.Inbox.SynchronizeAsync(default);

        portal.Online = false;
        await studio.Inbox.MarkSeenAsync(message, default);
        Assert.Empty(studio.Inbox.Alerts);
        await studio.Inbox.SynchronizeAsync(default);

        var restarted = await StartAsync();
        await restarted.Inbox.SynchronizeAsync(default);
        Assert.Empty(restarted.Inbox.Alerts); // Gardé vu, avant tout accusé.

        portal.Online = true;
        time.Advance(5);
        await restarted.Inbox.SynchronizeAsync(default);
        time.Advance(30);
        await restarted.Inbox.SynchronizeAsync(default);
        Assert.Equal([message], portal.Seen);
        Assert.Empty(restarted.Inbox.Alerts);
    }

    [Fact]
    public async Task SeenIsDroppedWhenThePortalNoLongerKnowsTheMessage()
    {
        var studio = await StartAsync();
        var message = Guid.NewGuid();
        portal.PublishInbox(portal.Message(message, "added", 1, Due));
        await studio.Inbox.SynchronizeAsync(default);
        portal.ForgetMessages();
        await studio.Inbox.MarkSeenAsync(message, default);
        await studio.Inbox.SynchronizeAsync(default);
        time.Advance(60);
        await studio.Inbox.SynchronizeAsync(default);
        Assert.Single(portal.Requests, path => path.EndsWith("/seen", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReplacedChronicleIsAppliedOnlyOnceCopiedAndInPlace()
    {
        var studio = await StartAsync();
        var first = portal.AddSound(Wave(1));
        var id = Guid.NewGuid();
        portal.Publish(portal.Chronicle(id, "segment", Due, null, first));
        await ApplyAsync();
        Assert.Equal((1, 0), Reported());

        // Le nouveau son ne se copie pas encore : la révision annoncée dit qu'il manque.
        var second = portal.AddSound(Wave(1, .1f), [1, 2, 3]);
        portal.Publish(portal.Chronicle(id, "segment", Due, null, second));
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal((1, 0), Reported());
        await ApplyAsync();
        Assert.Equal((2, 1), Reported());

        portal.Repair(second);
        time.Advance(60);
        await ApplyAsync();
        Assert.Equal((2, 0), Reported());

        (long, int) Reported() => (studio.Service.Applied!.Value.Revision, studio.Service.Applied.Value.Missing);

        async Task ApplyAsync()
        {
            await studio.Service.SynchronizePlanAsync(default);
            await studio.Service.SynchronizeMediaAsync(default);
            var plan = studio.Service.Plan!;
            studio.Service.RundownApplied(plan, plan.DistinctMedia.Count(sound => studio.Service.PlayablePath(sound) is null));
        }
    }

    [Fact]
    public async Task ARevisionWaitsForAChronicleStillPlaying()
    {
        var studio = await StartAsync();
        var id = Guid.NewGuid();
        portal.Publish(portal.Chronicle(id, "segment", Due, null, portal.AddSound(Wave(1))));
        await ApplyAsync();
        var listed = Assert.Single(await new MediaRepository(database).ListChroniclesAsync(default));
        await studio.Players[PlayerId.DeckA].LoadAsync(listed.Path, default, FadeSettings.None, new("Chronique") { MediaId = listed.Id });
        Assert.True(studio.Players[PlayerId.DeckA].TryPlay());
        studio.Players.Read(new byte[480 * studio.Players.WaveFormat.BlockAlign]);

        portal.Publish(portal.Chronicle(id, "segment", Due, null, portal.AddSound(Wave(1, .1f))));
        await ApplyAsync();
        Assert.Equal(1, studio.Service.Applied!.Value.Revision);
        Assert.Equal(PlayerState.Playing, studio.Players[PlayerId.DeckA].Snapshot.State); // La lecture n'est pas coupée.

        async Task ApplyAsync()
        {
            await studio.Service.SynchronizePlanAsync(default);
            await studio.Service.SynchronizeMediaAsync(default);
            studio.Service.RundownApplied(studio.Service.Plan!, 0);
        }
    }

    [Fact]
    public async Task MarkerKeepsTheClickInstantAndIsSentOnceAfterARestart()
    {
        var studio = await StartAsync();
        portal.Online = false;
        studio.Notices.SetState(paired: true, live: true);
        var clicked = time.GetUtcNow();
        studio.Notices.Mark();
        time.Advance(12);
        await studio.Notices.FinishAsync("  Fou rire  ");
        await studio.Reporter.SynchronizeAsync(default);
        Assert.Empty(portal.Markers);

        portal.Online = true;
        var restarted = await StartAsync();
        portal.LoseNextAnswer = true;
        await restarted.Reporter.SynchronizeAsync(default);
        time.Advance(10);
        await restarted.Reporter.SynchronizeAsync(default);
        await restarted.Reporter.SynchronizeAsync(default);

        var marker = JsonDocument.Parse(Assert.Single(portal.Markers.Values)).RootElement;
        Assert.Equal(("marker", clicked, "Fou rire"), (marker.GetProperty("type").GetString(),
            marker.GetProperty("at").GetDateTimeOffset(), marker.GetProperty("label").GetString()));
        Assert.Equal(2, portal.MarkerRequests); // Réponse perdue puis même corps : 204.
        Assert.All(portal.States, state => Assert.Equal(0, state.GetProperty("pendingPlays").GetInt32()));
    }

    [Fact]
    public async Task MarkerWaitsForItsLabelAndLeavesWithoutItAfterAStop()
    {
        var studio = await StartAsync();
        await studio.Markers.Place()!.Written; // Écrit au clic, libellé encore en saisie.
        await studio.Reporter.SynchronizeAsync(default);
        Assert.Empty(portal.Markers);

        var restarted = await StartAsync();
        await restarted.Reporter.SynchronizeAsync(default);
        var marker = JsonDocument.Parse(Assert.Single(portal.Markers.Values)).RootElement;
        Assert.Equal(JsonValueKind.Null, marker.GetProperty("label").ValueKind);
    }

    [Fact]
    public async Task NoMarkerOffAirOrWithoutPortal()
    {
        var studio = await StartAsync();
        foreach (var (paired, live) in new[] { (false, true), (true, false), (false, false) })
        {
            studio.Notices.SetState(paired, live);
            Assert.False(studio.Notices.CanMark);
            studio.Notices.Mark();
            Assert.False(studio.Notices.IsNaming);
        }
        await studio.Service.DissociateAsync(default);
        Assert.Null(studio.Markers.Place());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task RefusedMarkerIsKeptAndNotSentAgain(HttpStatusCode refusal)
    {
        var studio = await StartAsync();
        portal.MarkerAnswer = _ => refusal;
        await studio.Markers.ReleaseAsync(studio.Markers.Place()!, null, default);
        await studio.Reporter.SynchronizeAsync(default);
        time.Advance(600);
        await studio.Reporter.SynchronizeAsync(default);
        Assert.Equal(1, portal.MarkerRequests);
        Assert.True(studio.Service.Snapshot.MarkerRefused);
        Assert.Equal(1, studio.Service.Snapshot.Markers.Rejected);
    }

    [Fact]
    public void LabelIsClippedWithoutCuttingACharacter()
    {
        Assert.Null(PortalMarkers.Clip("   "));
        Assert.Equal(200, PortalMarkers.Clip(new string('a', 250))!.Length);
        Assert.Equal(199, PortalMarkers.Clip(new string('a', 199) + "\U0001F600")!.Length);
    }
}
