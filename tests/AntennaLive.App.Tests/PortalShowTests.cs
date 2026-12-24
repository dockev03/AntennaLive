using System.IO;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using AntennaLive.Library;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Chroniques (POR-07 à POR-09) et conducteurs du portail (POR-10, POR-11), avec le faux portail.</summary>
public sealed class PortalShowTests : IAsyncLifetime
{
    private static readonly DateOnly Date = new(2026, 12, 17);

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("antennalive-portal-shows-");
    private readonly ManualTime time = new();
    private readonly FakePortal portal;
    private readonly StudioDatabase database;
    private readonly MediaRepository media;
    private readonly PortalLibraryRepository library;
    private readonly List<IAsyncDisposable> players = [];
    private readonly List<IDisposable> owned = [];

    public PortalShowTests()
    {
        portal = new FakePortal(time);
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        media = new MediaRepository(database);
        library = new PortalLibraryRepository(database);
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

    private async Task<(PortalService Service, StudioPlayers Players)> StartAsync(bool pair = true)
    {
        var preferences = new PortalPreferences(new SettingRepository(database), new SecretProtector());
        await preferences.LoadAsync(default);
        var client = new PortalClient(portal, time);
        var studio = new StudioPlayers(time);
        var service = new PortalService(preferences, client, new PortalPlanStore(directory.FullName),
            new PortalMediaCache(Path.Combine(directory.FullName, "media")), time, NullLogger<PortalService>.Instance,
            library, studio, new PortalRundownStore(directory.FullName));
        owned.Add(service);
        players.Add(studio);
        if (pair && !preferences.Current.IsPaired)
            Assert.Equal(PortalPairOutcome.Paired,
                await service.PairAsync("portail.example.test", FakePortal.Code, default));
        await service.LoadAsync(default);
        return (service, studio);
    }

    private static async Task SyncAsync(PortalService service)
    {
        await service.SynchronizePlanAsync(default);
        await service.SynchronizeRundownsAsync(default);
        await service.SynchronizeMediaAsync(default);
    }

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

    private async Task<MediaItem[]> ChroniclesAsync() => [.. await media.ListChroniclesAsync(default)];

    [Fact]
    public async Task PlanChronicleIsListedWithIntroAndValidityThenGreyedWhenWithdrawn()
    {
        var (service, studio) = await StartAsync();
        var sound = portal.AddSound(Wave(1));
        var backup = portal.AddSound(Wave(1, .1f));
        var due = time.GetUtcNow().AddHours(1);
        var expires = time.GetUtcNow().AddDays(2);
        portal.Publish(portal.Chronicle(Guid.NewGuid(), "segment", due, expires, sound),
            portal.Chronicle(Guid.NewGuid(), "fallback", due.AddMinutes(1), null, backup));
        await SyncAsync(service);

        var listed = await ChroniclesAsync();
        Assert.Equal(["segment", "fallback"], listed.Select(item => item.Portal!.Kind));
        Assert.Equal(("Place au cinéma.", expires), (listed[0].Portal!.Intro, listed[0].Portal!.ExpiresAt!.Value));
        Assert.All(listed, item => Assert.True(studio.CanStartMedia(item.Id)));
        Assert.Empty(await media.ListAsync(default)); // Jamais dans les médias locaux.
        Assert.Equal(0, service.Snapshot.Missing);

        // Portail injoignable : rien ne change.
        portal.Online = false;
        await SyncAsync(service);
        Assert.All(await ChroniclesAsync(), item => Assert.True(studio.CanStartMedia(item.Id)));

        portal.Online = true;
        portal.Publish();
        await SyncAsync(service);
        listed = await ChroniclesAsync();
        Assert.Equal(2, listed.Length);
        Assert.All(listed, item => Assert.False(studio.CanStartMedia(item.Id)));
    }

    [Fact]
    public async Task WithdrawnChronicleIsNotCutWhilePlaying()
    {
        var (service, studio) = await StartAsync();
        var sound = portal.AddSound(Wave(5));
        portal.Publish(portal.Chronicle(Guid.NewGuid(), "segment", time.GetUtcNow(), null, sound));
        await SyncAsync(service);
        var track = Assert.Single(await ChroniclesAsync());
        var deck = studio[PlayerId.DeckA];
        await deck.LoadAsync(track.Path, default, FadeSettings.None, new(track.Title) { MediaId = track.Id });
        Assert.True(deck.TryPlay());
        var block = new byte[480 * studio.WaveFormat.BlockAlign];
        studio.Read(block);

        portal.Publish();
        await SyncAsync(service);
        Assert.Equal(PlayerState.Playing, deck.Snapshot.State);
        Assert.True(Assert.Single(await ChroniclesAsync()).Portal!.Active);

        Assert.True(deck.TryStop());
        studio.Read(block);
        await SyncAsync(service);
        Assert.False(Assert.Single(await ChroniclesAsync()).Portal!.Active);
        Assert.False(studio.CanStartMedia(track.Id));
    }

    [Fact]
    public async Task ExpiredChronicleDoesNotStartEvenOffline()
    {
        var (service, studio) = await StartAsync();
        var sound = portal.AddSound(Wave(1));
        portal.Publish(portal.Chronicle(Guid.NewGuid(), "segment", time.GetUtcNow(), time.GetUtcNow().AddHours(1), sound));
        await SyncAsync(service);
        var track = Assert.Single(await ChroniclesAsync());
        Assert.True(studio.CanStartMedia(track.Id));

        portal.Online = false;
        time.Advance(3600);
        Assert.False(studio.CanStartMedia(track.Id));
    }

    /// <summary>Contrat studio-v1 : aucun départ après la fenêtre, même à la main (POR-09).</summary>
    [Fact]
    public async Task ChronicleDoesNotStartAfterItsWindow()
    {
        var (service, studio) = await StartAsync();
        var sound = portal.AddSound(Wave(1));
        portal.Publish(portal.Chronicle(Guid.NewGuid(), "segment", "strict", time.GetUtcNow(), null, sound));
        await SyncAsync(service);
        var track = Assert.Single(await ChroniclesAsync());
        Assert.True(track.Portal!.Strict);
        Assert.True(studio.CanStartMedia(track.Id));

        time.Advance(portal.Window.TotalSeconds);
        Assert.False(studio.CanStartMedia(track.Id));
    }

    [Fact]
    public async Task ReplacedSoundKeepsTheLibraryEntry()
    {
        var (service, _) = await StartAsync();
        var id = Guid.NewGuid();
        var backup = portal.AddSound(Wave(1, .1f));
        var expected = portal.AddSound(Wave(1));
        portal.Publish(portal.Chronicle(id, "fallback", time.GetUtcNow(), null, backup));
        await SyncAsync(service);
        var before = Assert.Single(await ChroniclesAsync());

        portal.Publish(portal.Chronicle(id, "segment", time.GetUtcNow(), null, expected));
        await SyncAsync(service);
        var after = Assert.Single(await ChroniclesAsync());
        Assert.Equal((before.Id, "segment", expected), (after.Id, after.Portal!.Kind, after.Portal.SoundId));
        Assert.NotEqual(before.Path, after.Path);
    }

    [Fact]
    public async Task RundownsAreKeptOfflineAndBadFreeSoundNeverPlays()
    {
        var (service, studio) = await StartAsync();
        var bad = portal.AddSound(Wave(1), Wave(1, .5f));
        portal.PublishRundowns(Date, portal.Show(Guid.NewGuid(), time.GetUtcNow(), false,
            portal.Line(Guid.NewGuid(), "sound", "Billet", sound: bad)));
        await SyncAsync(service);
        await SyncAsync(service);

        Assert.True(portal.RundownsNotModified > 0);
        var free = Assert.Single(await library.ListFreeMediaAsync(default));
        Assert.False(studio.CanStartMedia(free.Value));
        Assert.Equal(1, service.Snapshot.Rejected);

        portal.Online = false;
        var (restarted, _) = await StartAsync(pair: false);
        Assert.Equal("La Matinale", Assert.Single(restarted.Rundowns, day => day.Date == Date).Rundowns[0].Show);
    }

    [Fact]
    public async Task RundownLinesBecomeStudioLines()
    {
        var (service, _) = await StartAsync();
        var chronicle = Guid.NewGuid();
        var sound = portal.AddSound(Wave(1));
        var free = portal.AddSound(Wave(1, .1f));
        var spot = portal.AddSound(Wave(1, .2f));
        var screen = Guid.NewGuid();
        portal.Publish(portal.Chronicle(chronicle, "segment", time.GetUtcNow().AddHours(1), null, sound),
            portal.Screen(screen, time.GetUtcNow().AddHours(1), "soft", (spot, "spot", 1)));
        portal.PublishRundowns(Date, portal.Show(Guid.NewGuid(), time.GetUtcNow(), true,
            portal.Line(Guid.NewGuid(), "sound", "Cinéma", planItemId: chronicle, toCut: true),
            portal.Line(Guid.NewGuid(), "sound", "Billet", sound: free),
            portal.Line(Guid.NewGuid(), "sound", "Perdu"),
            portal.Line(Guid.NewGuid(), "mic", "Accueil", seconds: 30),
            portal.Line(Guid.NewGuid(), "title", "Été indien", artist: "Joe Dassin", seconds: 215),
            portal.Line(Guid.NewGuid(), "ad_break", "Écran 11h", planItemId: screen),
            portal.Line(Guid.NewGuid(), "ad_break", "Écran absent", planItemId: Guid.NewGuid()),
            portal.Line(Guid.NewGuid(), "note", "Météo")));
        await SyncAsync(service);

        var rundown = Assert.Single(service.Rundowns, day => day.Date == Date).Rundowns[0];
        Assert.True(rundown.Orphan);
        var rundowns = new RundownRepository(database, time);
        var store = new RundownStore(rundowns, media, new CategoryRepository(database), new SettingRepository(database),
            new FixedClock(time), new MediaImporter(media));
        var items = await store.PortalItemsAsync(rundown, Date, service.Plan, library, TimeZoneInfo.Utc, default);

        Assert.Equal([RundownItemKind.Track, RundownItemKind.Track, RundownItemKind.Note, RundownItemKind.Microphone,
            RundownItemKind.Note, RundownItemKind.Note, RundownItemKind.Note, RundownItemKind.Note],
            items.Select(item => item.Kind));
        Assert.Equal(RundownPriority.CutCandidate, items[0].Priority);
        Assert.Equal(TimeSpan.FromSeconds(30), items[3].Duration);
        Assert.Contains("Joe Dassin", items[4].Title, StringComparison.Ordinal);
        Assert.Contains("3:35", items[4].Title, StringComparison.Ordinal);
        Assert.Equal(screen, items[5].PortalLine!.ScreenId);

        var info = await store.ImportPortalAsync(rundown, Date, items, TimeZoneInfo.Utc, default);
        Assert.Equal(Date, info.AirDate);
        Assert.Equal(items.Select(item => item.PortalLine), (await rundowns.ListItemsAsync(info.Id, default)).Select(item => item.PortalLine));
        Assert.Equal(rundown.Fingerprint, (await rundowns.GetPortalLinkAsync(info.Id, default))!.Fingerprint);
    }

    private sealed class FixedClock(ManualTime time) : IClock
    {
        public DateTimeOffset Now => time.GetUtcNow();
    }
}
