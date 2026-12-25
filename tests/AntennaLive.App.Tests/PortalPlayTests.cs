using System.IO;
using System.Net;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Passages réels (POR-05) et état du studio (POR-06), du rendu audio au faux portail.</summary>
public sealed partial class PortalPlayTests : IAsyncLifetime
{
    private const string Address = "https://portail.example.test/";
    private const int Block = 480;

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("antennalive-portal-plays-");
    private readonly ManualTime time = new();
    private readonly FakePortal portal;
    private readonly StudioDatabase database;
    private readonly AdBreakOrigin spot = new(Guid.NewGuid(), Guid.NewGuid(), 1);
    private readonly List<Studio> studios = [];
    private long music;
    private long jingle;

    public PortalPlayTests()
    {
        portal = new FakePortal(time);
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
    }

    public async Task InitializeAsync()
    {
        await database.InitializeAsync(default);
        using var connection = Open();
        // « Variété » est une sous-catégorie : la racine Musiques compte.
        connection.Execute("""
            INSERT INTO category(name, color, parent_id)
            SELECT 'Variété', '#52E1BE', id FROM category WHERE name = 'Musiques' AND parent_id IS NULL
            """);
        music = AddMedia("Variété", "FRZ037400001");
        jingle = AddMedia("Jingles", null);

        long AddMedia(string category, string? isrc) => connection.ExecuteScalar<long>("""
            INSERT INTO media(path, path_key, title, duration_ticks, category_id, isrc)
            SELECT @category, @category, @category, 1, id, @isrc FROM category WHERE name = @category;
            SELECT last_insert_rowid();
            """, new { category, isrc });
    }

    public async Task DisposeAsync()
    {
        foreach (var studio in studios)
            await studio.DisposeAsync();
        SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={Path.Combine(directory.FullName, "studio.db")};Pooling=False");
        connection.Open();
        return connection;
    }

    /// <summary>Une exécution de l'application sur la même base ; la recréer joue un redémarrage.</summary>
    private sealed class Studio : IAsyncDisposable
    {
        private readonly PortalPlayTests test;
        private readonly PortalClient client;
        private readonly byte[] block;

        public Studio(PortalPlayTests test, PortalPreferences preferences)
        {
            this.test = test;
            Preferences = preferences;
            client = new PortalClient(test.portal, test.time);
            Service = new PortalService(preferences, client, new PortalPlanStore(test.directory.FullName),
                new PortalMediaCache(Path.Combine(test.directory.FullName, "media")), test.time, NullLogger<PortalService>.Instance);
            Players = new StudioPlayers(test.time);
            Queue = new PortalPlayRepository(test.database);
            Journal = new AsRunService(Players, new AsRunRepository(test.database), NullLogger<AsRunService>.Instance, Queue)
            {
                PortalAddress = () => preferences.Current is { IsPaired: true, Address: { } address } ? address.AbsoluteUri : null
            };
            Reporter = new PortalReporter(Queue, Journal, Service, preferences, client, test.time, NullLogger<PortalReporter>.Instance);
            block = new byte[Block * Players.WaveFormat.BlockAlign];
        }

        public PortalPreferences Preferences { get; }
        public PortalService Service { get; }
        public StudioPlayers Players { get; }
        public PortalPlayRepository Queue { get; }
        public AsRunService Journal { get; }
        public PortalReporter Reporter { get; }

        public bool Live
        {
            set
            {
                Service.Air.Set(value);
                Players.Starts.OnAir = value;
                Reporter.Publish(new(value));
            }
        }

        public async Task PlayAsync(PlaybackDisplay display, double seconds = 1, PlayerId player = PlayerId.DeckA)
        {
            await Players[player].LoadAsync(test.Wave(seconds), default, FadeSettings.None, display);
            Assert.True(Players[player].TryPlay());
        }

        /// <summary>Rend le son au rythme du décodeur : aucun trou ne fausse la durée attendue.</summary>
        public void Render(double seconds)
        {
            for (int i = 0; i < (int)Math.Round(seconds * Player.SampleRate / Block); i++)
            {
                Players.Read(block);
                Thread.Sleep(1);
            }
        }

        public async Task<int> PendingAsync() => (await Queue.ListPendingAsync(Address, default)).Length;

        public Task SyncAsync() => Reporter.SynchronizeAsync(default);

        public async ValueTask DisposeAsync()
        {
            Reporter.Dispose();
            await Service.Air.FlushAsync(default); // Plus rien n'écrit dans le dossier supprimé.
            Journal.Dispose();
            Service.Dispose();
            client.Dispose();
            await Players.DisposeAsync();
        }
    }

    private async Task<Studio> StartAsync(bool pair = true)
    {
        var preferences = new PortalPreferences(new SettingRepository(database), new SecretProtector());
        await preferences.LoadAsync(default);
        var studio = new Studio(this, preferences);
        studios.Add(studio);
        if (pair && !preferences.Current.IsPaired)
            Assert.Equal(PortalPairOutcome.Paired, await studio.Service.PairAsync(Address, FakePortal.Code, default));
        return studio;
    }

    private string Wave(double seconds)
    {
        string path = Path.Combine(directory.FullName, Guid.NewGuid() + ".wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        float[] samples = [.. Enumerable.Repeat(.25f, (int)(seconds * Player.SampleRate) * 2)];
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    private PlaybackDisplay Spot => new("Spot") { FixedSpeed = true, AdBreak = spot };
    private PlaybackDisplay Song => new("Été indien", "Joe Dassin") { MediaId = music };

    private static double Heard(string body)
    {
        var play = JsonDocument.Parse(body).RootElement;
        return (play.GetProperty("endedAt").GetDateTimeOffset() - play.GetProperty("startedAt").GetDateTimeOffset()).TotalSeconds;
    }

    /// <summary>Chronique lancée depuis le cart wall : un seul passage, avec son origine (POR-09).</summary>
    [Fact]
    public async Task ChronicleKeepsItsOriginWhereverItStarts()
    {
        var studio = await StartAsync();
        var origin = new AdBreakOrigin(Guid.NewGuid(), Guid.NewGuid(), 2);
        studio.Players.SetPortalSounds(new Dictionary<long, PortalGate> { [jingle] = new(origin, null, true) });
        studio.Live = true;
        await studio.PlayAsync(new("Chronique") { MediaId = jingle }, .1, PlayerId.WallA);
        studio.Render(.2);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();

        var play = JsonDocument.Parse(Assert.Single(portal.Plays.Values)).RootElement;
        Assert.Equal((origin.ItemId, origin.MediaId, 2), (play.GetProperty("planItemId").GetGuid(),
            play.GetProperty("mediaId").GetGuid(), play.GetProperty("mediaPosition").GetInt32()));
    }

    [Fact]
    public async Task OnlyScreensAndMusicStartedOnAirAreSent()
    {
        var studio = await StartAsync();
        await studio.PlayAsync(Song, .1);
        studio.Render(.2); // Antenne pas encore prise.
        studio.Live = true;
        await studio.PlayAsync(Song, .1);
        await studio.PlayAsync(Spot, .1, PlayerId.DeckB);
        await studio.PlayAsync(new("Jingle") { MediaId = jingle }, .1, PlayerId.Cartridge1);
        await studio.PlayAsync(new("Fichier libre"), .1, PlayerId.WallA);
        studio.Render(.2);
        studio.Players.Starts.Rehearsal = true;
        await studio.PlayAsync(Song, .1);
        studio.Render(.2);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();

        Assert.Equal(2, portal.Plays.Count);
        var plays = portal.Plays.Values.Select(body => JsonDocument.Parse(body).RootElement).ToArray();
        var song = Assert.Single(plays, play => play.GetProperty("source").GetString() == "deck_a");
        Assert.Equal(("Été indien", "Joe Dassin", "FRZ037400001"), (song.GetProperty("title").GetString(),
            song.GetProperty("artist").GetString(), song.GetProperty("isrc").GetString()));
        Assert.Equal(JsonValueKind.Null, song.GetProperty("planItemId").ValueKind);
        var ad = Assert.Single(plays, play => play.GetProperty("source").GetString() == "deck_b");
        Assert.Equal((spot.ItemId, spot.MediaId, 1), (ad.GetProperty("planItemId").GetGuid(),
            ad.GetProperty("mediaId").GetGuid(), ad.GetProperty("mediaPosition").GetInt32()));
        Assert.Equal(JsonValueKind.Null, ad.GetProperty("title").ValueKind);
        Assert.Equal(0, await studio.PendingAsync());
        // Le journal local garde tout, sauf la répétition.
        Assert.Equal(5, (await new AsRunRepository(database).ReadAsync(time.GetUtcNow().AddDays(-1), time.GetUtcNow().AddDays(1), default)).Length);
    }

    [Fact]
    public async Task APauseIsNotHeard()
    {
        var studio = await StartAsync();
        studio.Live = true;
        await studio.PlayAsync(Spot, .5);
        studio.Render(.2);
        Assert.True(studio.Players[PlayerId.DeckA].TryPause());
        studio.Render(.3);
        await studio.Journal.DrainAsync(default);
        Assert.Equal(0, await studio.PendingAsync());
        Assert.True(studio.Players[PlayerId.DeckA].TryPlay());
        studio.Render(.5);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();

        Assert.Equal(.5, Heard(Assert.Single(portal.Plays).Value), 2);
    }

    [Fact]
    public async Task ACrashKeepsTheLastWrittenPositionAndForgetsAPassageWithoutAny()
    {
        var studio = await StartAsync();
        studio.Live = true;
        await studio.PlayAsync(Spot, 3);
        studio.Render(.2);
        await studio.Journal.DrainAsync(default); // Le départ, puis sa première position.
        await studio.Journal.DrainAsync(default);
        studio.Render(1.2);
        await studio.Journal.DrainAsync(default); // Une seconde de plus entendue : position écrite.
        studio.Render(.4);
        await studio.Journal.DrainAsync(default); // Pas encore une seconde : rien d'écrit.
        await studio.PlayAsync(Song, 3, PlayerId.DeckB);
        studio.Render(.1);
        await studio.Journal.DrainAsync(default); // Départ écrit, aucune position.

        var restarted = await StartAsync();
        portal.Online = false;
        await restarted.SyncAsync();
        Assert.Empty(portal.States);
        portal.Online = true;
        time.Advance(6);
        await restarted.SyncAsync();

        Assert.Equal(["play", "state"], portal.Order);
        Assert.Equal(1.4, Heard(Assert.Single(portal.Plays).Value), 2);
        Assert.Equal(0, portal.States[0].GetProperty("pendingPlays").GetInt32());
    }

    [Fact]
    public async Task ACleanStopKeepsTheExactHeardLength()
    {
        var studio = await StartAsync();
        studio.Live = true;
        await studio.Journal.StartAsync(default);
        await studio.PlayAsync(Spot, 2);
        studio.Render(.3);
        await studio.Journal.StopAsync(default);

        var restarted = await StartAsync();
        await restarted.SyncAsync();
        Assert.Equal(.3, Heard(Assert.Single(portal.Plays).Value), 2);
    }

    private async Task<Studio> WithPlaysAsync(int count = 1)
    {
        var studio = await StartAsync();
        studio.Live = true;
        for (int i = 0; i < count; i++)
        {
            await studio.PlayAsync(Spot, .1);
            studio.Render(.2);
            await studio.Journal.DrainAsync(default);
            time.Advance(1);
        }
        Assert.Equal(count, await studio.PendingAsync());
        return studio;
    }

    [Fact]
    public async Task ALostAnswerIsSentAgainWithTheSameBody()
    {
        var studio = await WithPlaysAsync();
        portal.LoseNextAnswer = true;
        await studio.SyncAsync();
        Assert.Equal(1, await studio.PendingAsync());
        time.Advance(6);
        await studio.SyncAsync();

        Assert.Single(portal.Plays);
        Assert.Equal(2, portal.Order.Count(item => item == "play"));
        Assert.Equal((0, 0), (await studio.PendingAsync(), studio.Service.Snapshot.Plays.Rejected));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.Conflict, true)]
    [InlineData(HttpStatusCode.UnprocessableEntity, false)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task OnlyInvalidAndConflictAreFinal(HttpStatusCode answer, bool final)
    {
        var studio = await WithPlaysAsync();
        portal.PlayAnswer = _ => answer;
        await studio.SyncAsync();
        Assert.Equal(final ? 0 : 1, portal.States[^1].GetProperty("pendingPlays").GetInt32());
        Assert.Equal(final ? 1 : 0, studio.Service.Snapshot.Plays.Rejected);
        Assert.Equal(final, studio.Service.Snapshot.PlayRefused);

        portal.PlayAnswer = null;
        time.Advance(6);
        await studio.SyncAsync();
        Assert.Equal(final ? 0 : 1, portal.Plays.Count);
    }

    [Fact]
    public async Task OneFailingPlayNeverBlocksTheOthers()
    {
        var studio = await WithPlaysAsync(3);
        var first = Guid.Parse((await studio.Queue.ListPendingAsync(Address, default))[0].EventId);
        portal.PlayAnswer = id => id == first ? HttpStatusCode.InternalServerError : null;
        await studio.SyncAsync();
        Assert.Equal(2, portal.Plays.Count);
        Assert.Equal(1, await studio.PendingAsync());
    }

    [Fact]
    public async Task AFutureStartAsksForThePortalTimeAgain()
    {
        var studio = await WithPlaysAsync();
        await studio.Service.SynchronizePlanAsync(default);
        portal.PlayAnswer = _ => HttpStatusCode.UnprocessableEntity;
        await studio.SyncAsync();
        portal.ServerAhead = TimeSpan.FromMinutes(-6);
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal(ClockDrift.Alert, studio.Service.Snapshot.Drift);
        Assert.Equal(2, portal.Requests.Count(request => request.EndsWith("/hello", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ARevokedDeviceKeepsItsPlaysUntilPairedAgain()
    {
        var studio = await WithPlaysAsync();
        portal.Revoked = true;
        await studio.SyncAsync();
        Assert.Equal(PortalStatus.Revoked, studio.Service.Snapshot.Status);
        int requests = portal.Requests.Count;
        time.Advance(60);
        await studio.SyncAsync();
        Assert.Equal(requests, portal.Requests.Count);

        portal.Revoked = false;
        await studio.Service.PairAsync(Address, FakePortal.Code, default);
        await studio.SyncAsync();
        Assert.Single(portal.Plays);
    }

    [Fact]
    public async Task AnotherAddressNeedsAConfirmation()
    {
        var studio = await WithPlaysAsync();
        await studio.Service.PairAsync("https://autre.example.test/", FakePortal.Code, default);
        await studio.SyncAsync();
        Assert.Empty(portal.Plays);
        Assert.Equal(new PortalPlayCounts(0, 0, 1), studio.Service.Snapshot.Plays);
        Assert.Equal(0, portal.States[^1].GetProperty("pendingPlays").GetInt32());

        await studio.Reporter.RedirectAsync(default);
        await studio.SyncAsync();
        Assert.Single(portal.Plays);
        Assert.Equal(default, studio.Service.Snapshot.Plays);
    }

    [Fact]
    public async Task ADissociatedStudioQueuesNothingNewButKeepsWhatWaits()
    {
        var studio = await WithPlaysAsync();
        await studio.Service.DissociateAsync(default);
        await studio.PlayAsync(Song, .1);
        studio.Render(.2);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();
        Assert.Equal(1, await studio.PendingAsync());
        Assert.Empty(portal.Order);
    }

    [Fact]
    public async Task ALockedDatabaseLosesNothingAndSendsNoState()
    {
        var studio = await StartAsync();
        studio.Live = true;
        await studio.PlayAsync(Spot, .1);
        studio.Render(.2);
        using (var other = Open())
        {
            other.Execute("BEGIN IMMEDIATE");
            Assert.False(await studio.Journal.DrainAsync(default));
            Assert.Equal((true, 1), (studio.Journal.HasWriteError, studio.Journal.UnsavedPortalPlays));
            await Assert.ThrowsAsync<SqliteException>(studio.SyncAsync); // La reprise n'a pas pu se faire.
            Assert.Empty(portal.States);
            other.Execute("ROLLBACK");
        }
        Assert.True(await studio.Journal.DrainAsync(default));
        await studio.SyncAsync();
        Assert.Equal((false, 0), (studio.Journal.HasWriteError, studio.Journal.UnsavedPortalPlays));
        Assert.Equal(.1, Heard(Assert.Single(portal.Plays).Value), 2);
    }

    [Fact]
    public async Task StateIsSentOnChangeAndOtherwiseEveryTenSeconds()
    {
        var studio = await StartAsync();
        await studio.SyncAsync();
        await studio.SyncAsync();
        Assert.False(Assert.Single(portal.States).GetProperty("live").GetBoolean());
        var started = time.GetUtcNow();
        studio.Reporter.Publish(new(true, true, new("Été indien", "", started)));
        await studio.SyncAsync();
        var state = portal.States[^1];
        Assert.Equal(2, portal.States.Count);
        Assert.True(state.GetProperty("live").GetBoolean() && state.GetProperty("micOpen").GetBoolean());
        Assert.Equal(started, state.GetProperty("nowPlaying").GetProperty("startedAt").GetDateTimeOffset());
        time.Advance(9);
        await studio.SyncAsync();
        Assert.Equal(2, portal.States.Count);
        time.Advance(1);
        await studio.SyncAsync();
        Assert.Equal(3, portal.States.Count);
    }

    [Fact]
    public async Task PlanRevisionAndMissingSoundsAreReported()
    {
        var studio = await StartAsync();
        portal.Publish(portal.Screen(portal.AddSound([1, 2, 3])));
        await studio.Service.SynchronizePlanAsync(default);
        await studio.SyncAsync();
        // Lu, pas encore appliqué : la révision n'est pas annoncée (POR-14).
        Assert.Equal((0, 1), Reported());
        await studio.Service.SynchronizeMediaAsync(default);
        studio.Service.RundownApplied(studio.Service.Plan!, 1);
        await studio.SyncAsync();
        Assert.Equal((1, 1), Reported());

        (int, int) Reported() => (portal.States[^1].GetProperty("planRevision").GetInt32(),
            portal.States[^1].GetProperty("missingMedia").GetInt32());
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("withdrawn")]
    [InlineData("same")]
    public async Task AStartedScreenKeepingItsOldVersionIsReported(string after)
    {
        var studio = await StartAsync();
        var sound = portal.AddSound(File.ReadAllBytes(Wave(1)));
        var other = portal.AddSound(File.ReadAllBytes(Wave(2)));
        var id = Guid.NewGuid();
        var due = time.GetUtcNow().AddMinutes(10);
        portal.Publish(portal.Screen(id, due, "soft", (sound, "spot", 1)));
        await ApplyAsync([]);
        studio.Service.ScreenPlaced(studio.Service.Plan!.Items[0]);
        await studio.Service.ScreensSaved;

        // Redémarrage : la version posée est relue, l'écran a commencé.
        studio = await StartAsync();
        await studio.Service.LoadAsync(default);
        object[] screens = after switch
        {
            "changed" => [portal.Screen(id, due, "soft", (other, "spot", 1))],
            "withdrawn" => [],
            _ => [portal.Screen(id, due, "soft", (sound, "spot", 1)), portal.Screen(other)]
        };
        portal.Publish(screens);
        await ApplyAsync([id]);
        await studio.SyncAsync();

        var state = portal.States[^1];
        Assert.Equal(studio.Service.Plan!.Revision, state.GetProperty("planRevision").GetInt64());
        Assert.Equal(after == "same" ? [] : [id], state.GetProperty("keptItems").EnumerateArray().Select(item => item.GetGuid()));

        async Task ApplyAsync(Guid[] started)
        {
            await studio.Service.SynchronizePlanAsync(default);
            await studio.Service.SynchronizeMediaAsync(default);
            studio.Service.RundownApplied(studio.Service.Plan!, 0, started);
        }
    }

    /// <summary>
    /// Antenne rendue pendant un son d'écran : ses passages partent avant <c>live: false</c>. Un son qui ne finit jamais est
    /// annoncé en attente : le portail ne rend alors pas l'écran au H24.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReleasingTheAirDuringASpotWaitsForItsEnd(bool stuck)
    {
        var studio = await StartAsync();
        studio.Live = true;
        await studio.PlayAsync(Spot, .5);
        studio.Render(.2);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();
        studio.Live = false;
        time.Advance(20);
        await studio.SyncAsync();
        await studio.Journal.DrainAsync(default);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();
        Assert.True(Assert.Single(portal.States).GetProperty("live").GetBoolean());

        if (stuck)
            time.Advance(45);
        else
        {
            studio.Render(.5);
            await studio.Journal.DrainAsync(default);
        }
        await studio.SyncAsync();
        Assert.Equal(stuck ? ["state", "state"] : ["state", "play", "state"], portal.Order);
        Assert.False(portal.States[^1].GetProperty("live").GetBoolean());
        Assert.Equal(stuck ? 1 : 0, portal.States[^1].GetProperty("pendingPlays").GetInt32());
    }
}
