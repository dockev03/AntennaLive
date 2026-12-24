using System.IO;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Liaison AzuraPortail : association et horloge (POR-01), plan (POR-02), copies des sons (POR-03).</summary>
public sealed class PortalTests : IAsyncLifetime
{
    private const string Address = "https://portail.example.test/";

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("antennalive-portal-");
    private readonly ManualTime time = new();
    private readonly FakePortal portal;
    private readonly StudioDatabase database;
    private readonly List<IDisposable> owned = [];

    public PortalTests()
    {
        portal = new FakePortal(time);
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
    }

    public Task InitializeAsync() => database.InitializeAsync(default);

    public async Task DisposeAsync()
    {
        foreach (var item in owned)
            item.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        await Task.Yield();
        directory.Delete(recursive: true);
    }

    /// <summary>Un studio : reconstruit sur le même dossier, il joue le redémarrage de l'application.</summary>
    private async Task<(PortalService Service, PortalMediaCache Cache, PortalPreferences Preferences)> StartAsync()
    {
        var preferences = new PortalPreferences(new SettingRepository(database), new SecretProtector());
        await preferences.LoadAsync(default);
        var client = new PortalClient(portal, time);
        var cache = new PortalMediaCache(Path.Combine(directory.FullName, "media"));
        var service = new PortalService(preferences, client, new PortalPlanStore(directory.FullName), cache, time,
            NullLogger<PortalService>.Instance);
        owned.Add(service);
        await service.LoadAsync(default);
        return (service, cache, preferences);
    }

    private static async Task SyncAsync(PortalService service)
    {
        await service.SynchronizePlanAsync(default);
        await service.SynchronizeMediaAsync(default);
    }

    private static byte[] Sound(int seed, int length = 200_000)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Volume mesuré après la copie ; un son que l'analyse ne lit pas reste jouable, sans gain (POR-04).</summary>
    [Fact]
    public async Task CopiesAreMeasuredWithoutDelayingThem()
    {
        string path = Path.Combine(directory.FullName, "spot.wav");
        using (var writer = new NAudio.Wave.WaveFileWriter(path, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            for (int i = 0; i < 48000 * 2; i++)
            {
                float sample = .5f * MathF.Sin(2 * MathF.PI * 1000 * i / 48000);
                writer.WriteSample(sample);
                writer.WriteSample(sample);
            }
        }
        var spot = portal.AddSound(File.ReadAllBytes(path));
        var unreadable = portal.AddSound(Sound(1));
        portal.Publish(portal.Screen(unreadable, spot));
        var (service, _, _) = await StartAsync();
        await service.PairAsync("portail.example.test", FakePortal.Code, default);
        await service.SynchronizePlanAsync(default);
        Assert.Equal(default, service.Loudness(spot));
        await service.SynchronizeMediaAsync(default);

        Assert.All(service.Plan!.DistinctMedia, sound => Assert.NotNull(service.PlayablePath(sound)));
        Assert.Equal(1, new Core.LoudnessSettings().Gain(service.Loudness(unreadable)));
        var measure = service.Loudness(spot);
        Assert.InRange(measure.Lufs!.Value, -7, -5);
        Assert.Equal(-18 - measure.Lufs.Value, new Core.LoudnessSettings().GainDb(measure), 6);

        portal.Publish();
        await SyncAsync(service);
        Assert.Equal(default, service.Loudness(spot));
    }

    [Fact]
    public async Task PairingCopiesEachSoundOnceAndKeepsTheTokenEncrypted()
    {
        var jingle = portal.AddSound(Sound(1));
        var spot = portal.AddSound(Sound(2));
        portal.Publish(portal.Screen(jingle, spot, jingle), new { kind = "segment", inconnu = true });
        var (service, cache, _) = await StartAsync();

        Assert.Equal(PortalPairOutcome.Paired, await service.PairAsync("portail.example.test", FakePortal.Code, default));
        await SyncAsync(service);
        await SyncAsync(service);

        var item = Assert.Single(service.Plan!.Items);
        Assert.Equal(3, item.Media.Count);
        Assert.All(item.Media, media => Assert.NotNull(cache.PlayablePath(media)));
        Assert.Equal(1, portal.MediaRequests(jingle));
        Assert.Equal(1, portal.NotModified);
        Assert.Equal(PortalStatus.Connected, service.Snapshot.Status);
        Assert.Equal((2, 0, "Radio Test"), (service.Snapshot.Sounds, service.Snapshot.Missing, service.Snapshot.StationName));
        Assert.Equal(time.GetUtcNow(), service.Snapshot.LastSync);
        var stored = await new SettingRepository(database).GetAsync(PortalPreferences.Key, default);
        Assert.DoesNotContain(FakePortal.Token, stored!, StringComparison.Ordinal);
        Assert.DoesNotContain(FakePortal.Code, stored!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoredPlanAndCopiesServeThroughAnOutageAndARestart()
    {
        portal.Publish(portal.Screen(portal.AddSound(Sound(1))));
        var (first, _, _) = await StartAsync();
        await first.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(first);

        portal.Online = false;
        var (service, cache, _) = await StartAsync();
        await SyncAsync(service);

        Assert.NotNull(cache.PlayablePath(Assert.Single(service.Plan!.Items).Media[0]));
        Assert.Equal(PortalStatus.Offline, service.Snapshot.Status);
        Assert.Equal(0, service.Snapshot.Missing);
    }

    [Fact]
    public async Task InterruptedDownloadResumesWithRange()
    {
        var id = portal.AddSound(Sound(1));
        portal.Publish(portal.Screen(id));
        var (service, cache, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        portal.CutAfter = 70_000;
        await SyncAsync(service);
        var media = service.Plan!.Items[0].Media[0];
        Assert.Null(cache.PlayablePath(media));
        Assert.Equal(1, service.Snapshot.Missing);

        time.Advance(16);
        await service.SynchronizeMediaAsync(default);

        Assert.Equal([null, 70_000L], portal.Ranges);
        Assert.Equal(Sound(1), await File.ReadAllBytesAsync(cache.PlayablePath(media)!));
    }

    [Fact]
    public async Task WrongChecksumIsNeverPlayableAndCountsAsMissing()
    {
        var id = portal.AddSound(Sound(1), actual: Sound(2));
        portal.Publish(portal.Screen(id));
        var (service, cache, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(service);
        await service.SynchronizeMediaAsync(default);

        var media = service.Plan!.Items[0].Media[0];
        Assert.Null(cache.PlayablePath(media));
        Assert.Equal((1, 1), (service.Snapshot.Missing, service.Snapshot.Rejected));
        Assert.Equal(1, portal.MediaRequests(id)); // Pas de nouvel essai avant le délai.
        Assert.Empty(Directory.GetFiles(Path.Combine(directory.FullName, "media")));
        Assert.Equal(LightState.Error, StudioBannerModel.PortalLight(service.Snapshot).Light);

        portal.Repair(id);
        time.Advance(16);
        await service.SynchronizeMediaAsync(default);
        Assert.NotNull(cache.PlayablePath(media));
        Assert.Equal((0, 0), (service.Snapshot.Missing, service.Snapshot.Rejected));
    }

    [Fact]
    public async Task RemovedScreenIsPurgedOnlyOnceItsSoundIsReleased()
    {
        var id = portal.AddSound(Sound(1));
        portal.Publish(portal.Screen(id));
        var (service, cache, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(service);
        var media = service.Plan!.Items[0].Media[0];
        var path = cache.PlayablePath(media)!;

        var playing = cache.Pin([id]);
        portal.Publish();
        await SyncAsync(service);
        Assert.Empty(service.Plan!.Items);
        Assert.True(File.Exists(path));

        playing.Dispose();
        await service.SynchronizeMediaAsync(default);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task RevokedDeviceKeepsPlanAndCopiesUntilPairedAgain()
    {
        portal.Publish(portal.Screen(portal.AddSound(Sound(1))));
        var (service, cache, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(service);

        portal.Revoked = true;
        await SyncAsync(service);
        int requests = portal.Requests.Count;
        await SyncAsync(service);

        Assert.Equal(PortalStatus.Revoked, service.Snapshot.Status);
        Assert.Equal(requests, portal.Requests.Count);
        Assert.NotNull(cache.PlayablePath(service.Plan!.Items[0].Media[0]));

        portal.Revoked = false;
        await service.PairAsync(Address, FakePortal.Code, default);
        Assert.NotNull(service.Plan);
        await SyncAsync(service);
        Assert.Equal(PortalStatus.Connected, service.Snapshot.Status);
    }

    [Fact]
    public async Task UnreadablePlanKeepsThePreviousOne()
    {
        portal.Publish(portal.Screen(portal.AddSound(Sound(1))));
        var (service, _, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(service);

        portal.PlanOverride = """{"version":1,"revision":9,"items":[{"kind":"ad_break"}]}""";
        await SyncAsync(service);

        Assert.Single(service.Plan!.Items);
        Assert.Equal(PortalStatus.InvalidPlan, service.Snapshot.Status);
    }

    [Fact]
    public async Task DissociationForgetsTokenAndPlan()
    {
        portal.Publish(portal.Screen(portal.AddSound(Sound(1))));
        var (service, _, preferences) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await SyncAsync(service);

        await service.DissociateAsync(default);

        Assert.Null(service.Plan);
        Assert.False(preferences.Current.IsPaired);
        Assert.Equal(PortalStatus.NotPaired, service.Snapshot.Status);
        Assert.False(File.Exists(Path.Combine(directory.FullName, "plan.json")));
    }

    [Theory]
    [InlineData("http://portail.example.test", FakePortal.Code, "antenna_live", nameof(PortalPairOutcome.InvalidInput))]
    [InlineData(Address, "XXXX-XXXX", "antenna_live", nameof(PortalPairOutcome.Refused))]
    [InlineData(Address, FakePortal.Code, "encoder", nameof(PortalPairOutcome.WrongKind))]
    public async Task PairingIsRefused(string address, string code, string kind, string expected)
    {
        portal.Kind = kind;
        var (service, _, preferences) = await StartAsync();

        Assert.Equal(expected, (await service.PairAsync(address, code, default)).ToString());
        Assert.False(preferences.Current.IsPaired);
    }

    [Theory]
    [InlineData(-29, nameof(ClockDrift.None))]
    [InlineData(-30, nameof(ClockDrift.Warning))]
    [InlineData(30, nameof(ClockDrift.Warning))]
    [InlineData(-300, nameof(ClockDrift.Alert))]
    [InlineData(300, nameof(ClockDrift.Alert))]
    public async Task ClockDriftWarnsBothWays(int serverAheadSeconds, string expected)
    {
        portal.ServerAhead = TimeSpan.FromSeconds(serverAheadSeconds);
        var (service, _, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        await service.SynchronizePlanAsync(default);

        Assert.Equal(expected, service.Snapshot.Drift.ToString());
    }

    [Fact]
    public async Task ClockIsAskedAgainAfterOneHourOrOnDemand()
    {
        var (service, _, _) = await StartAsync();
        await service.PairAsync(Address, FakePortal.Code, default);
        int Hellos() => portal.Requests.Count(r => r.EndsWith("/hello", StringComparison.Ordinal));

        await service.SynchronizePlanAsync(default);
        time.Advance(3599);
        await service.SynchronizePlanAsync(default);
        Assert.Equal(1, Hellos());
        time.Advance(1);
        await service.SynchronizePlanAsync(default);
        Assert.Equal(2, Hellos());
        service.CheckClock();
        await service.SynchronizePlanAsync(default);
        Assert.Equal(3, Hellos());
    }
}
