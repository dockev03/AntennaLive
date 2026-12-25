using System.IO;
using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Un écran n'a qu'un détenteur (POR-16) et ses preuves partent avant l'antenne (POR-18, ADR-91).</summary>
public sealed partial class PortalPlayTests
{
    private readonly Guid screen = Guid.NewGuid();

    /// <summary>Écran du portail dans l'heure, tenu par le H24 jusqu'à la prise d'antenne.</summary>
    private async Task<Studio> WithScreenAsync()
    {
        portal.SharesAir = true;
        portal.Publish(portal.Screen(screen, time.GetUtcNow().AddMinutes(30), "soft", (portal.AddSound([1, 2, 3]), "spot", 1)));
        var studio = await StartAsync();
        await studio.Service.SynchronizePlanAsync(default);
        return studio;
    }

    private static string? AirOf(Studio studio) => studio.Service.Plan!.Items.Single().Air;

    /// <summary>Redémarrage de l'application : prise d'antenne et plan relus sur disque, avant tout envoi.</summary>
    private async Task<Studio> RestartAsync()
    {
        var studio = await StartAsync();
        await studio.Service.Air.LoadAsync(default);
        await studio.Service.LoadAsync(default);
        if (studio.Service.Air.IsTaken)
            studio.Live = true;
        return studio;
    }

    private static async Task TakeAirAsync(Studio studio)
    {
        studio.Live = true;
        await studio.SyncAsync();
        await studio.Service.SynchronizePlanAsync(default);
        Assert.True(studio.Service.Air.CanLaunch);
    }

    [Fact]
    public async Task ScreensBelongToTheStudioOnlyAfterAnAckAndAPlanReadNext()
    {
        var studio = await WithScreenAsync();
        Assert.Equal("h24", AirOf(studio));
        Assert.Equal(PortalService.Interval, studio.Service.PlanInterval);

        studio.Live = true;
        await studio.Service.SynchronizePlanAsync(default); // Demandé avant l'accusé : il ne prouve rien.
        Assert.False(studio.Service.Air.CanLaunch);
        await studio.SyncAsync();
        Assert.False(studio.Service.Air.CanLaunch);
        Assert.True(studio.Service.IsPlanRequested); // Relu tout de suite, puis toutes les 5 s pendant une minute.
        Assert.Equal(TimeSpan.FromSeconds(5), studio.Service.PlanInterval);
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal((true, "studio"), (studio.Service.Air.CanLaunch, AirOf(studio)));
        time.Advance(61);
        Assert.Equal(TimeSpan.FromSeconds(15), studio.Service.PlanInterval);

        // Rendue : plus rien ne part, sans attendre le portail.
        portal.Online = false;
        studio.Live = false;
        Assert.False(studio.Service.Air.CanLaunch);
    }

    /// <summary>Un écran déjà parti dans AzuraCast reste au H24 ; rendu plus tard au studio, il lui revient au plan suivant.</summary>
    [Fact]
    public async Task AScreenKeptByH24ComesBackWithTheNextPlan()
    {
        portal.KeptByH24.Add(screen);
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        Assert.Equal("h24", AirOf(studio));
        portal.KeptByH24.Clear();
        time.Advance(11);
        await studio.SyncAsync();
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal("studio", AirOf(studio));
    }

    /// <summary>Un plan inchangé (304) confirme aussi la prise.</summary>
    [Fact]
    public async Task AnUnchangedPlanConfirmsTheTake()
    {
        var studio = await StartAsync();
        await studio.Service.SynchronizePlanAsync(default);
        await TakeAirAsync(studio);
        Assert.Equal(1, portal.NotModified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATwoHourOutageKeepsTheScreensAndSendsEachPlayOnce(bool killed)
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        portal.Online = false;
        for (int i = 0; i < 2; i++)
        {
            time.Advance(1800);
            await studio.PlayAsync(Spot, .3, i == 0 ? PlayerId.DeckA : PlayerId.DeckB);
            studio.Render(.2);
            await studio.Journal.DrainAsync(default); // Départ écrit, puis première position.
            await studio.Journal.DrainAsync(default);
            if (i == 0 || !killed)
            {
                studio.Render(.3);
                await studio.Journal.DrainAsync(default);
            }
            await studio.SyncAsync();
            Assert.True(studio.Service.Air.CanLaunch);
        }
        Assert.Equal(killed ? 1 : 2, await studio.PendingAsync());
        if (killed)
        {
            // Tué pendant le second son : rien n'est fermé proprement.
            await studio.Service.Air.FlushAsync(default);
            studio = await RestartAsync();
            Assert.Equal((true, true, "studio"), (studio.Service.Air.CanLaunch, studio.Service.Air.Resumed, AirOf(studio)));
        }
        time.Advance(3600);
        await studio.SyncAsync();
        Assert.Empty(portal.Plays);
        Assert.Single(portal.States); // Celui d'avant la coupure.

        portal.Online = true;
        portal.LoseNextAnswer = true;
        for (int i = 0; i < 3; i++)
        {
            time.Advance(301);
            await studio.SyncAsync(); // Un corps différent au renvoi vaudrait un 409.
        }
        Assert.Equal(2, portal.Plays.Count);
        Assert.Equal((0, 0), (await studio.PendingAsync(), studio.Service.Snapshot.Plays.Rejected));
        Assert.Equal(3, portal.Order.Count(item => item == "play"));
        Assert.All(portal.States, state => Assert.True(state.GetProperty("live").GetBoolean()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AirReleasedThenTakenAgainOfflineEntrustsNothing(bool restarted)
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        portal.Online = false;
        studio.Live = false;
        studio.Live = true;
        if (restarted)
        {
            Assert.True(await studio.Service.Air.FlushAsync(default));
            studio = await RestartAsync();
        }
        time.Advance(60);
        await studio.SyncAsync();
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal((true, false), (studio.Service.Air.IsTaken, studio.Service.Air.CanLaunch));
        Assert.Equal("studio", AirOf(studio)); // Le plan gardé le dit encore : il ne suffit pas.
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(11, false)]
    public async Task ACrashKeepsTheAirForTenMinutes(int minutes, bool kept)
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        await studio.Service.Air.FlushAsync(default);
        time.Advance(minutes * 60);

        var restarted = await StartAsync();
        await restarted.Service.Air.LoadAsync(default);
        Assert.Equal((kept, kept), (restarted.Service.Air.IsTaken, restarted.Service.Air.CanLaunch));
        int before = portal.States.Count;
        await restarted.SyncAsync();
        // Tant que l'interface n'a pas repris l'antenne, ne surtout pas l'annoncer rendue.
        Assert.Equal(kept ? before : before + 1, portal.States.Count);
        if (!kept)
            Assert.False(portal.States[^1].GetProperty("live").GetBoolean());
    }

    /// <summary>Le studio qui tourne date sa présence : un direct de plusieurs heures reste repris après un arrêt brutal.</summary>
    [Fact]
    public async Task ALongShowIsStillResumedAfterACrash()
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        for (int i = 0; i < 4; i++)
        {
            time.Advance(1800);
            await studio.SyncAsync();
        }
        await studio.Service.Air.FlushAsync(default);
        time.Advance(300);
        Assert.True((await RestartAsync()).Service.Air.CanLaunch);
    }

    /// <summary>Rendue mais pas gardée sur disque : l'état attend, un redémarrage croirait encore les écrans au studio.</summary>
    [Fact]
    public async Task TheReleaseIsKeptOnDiskBeforeItIsAnnounced()
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        await studio.Service.Air.FlushAsync(default);
        string blocked = Path.Combine(directory.FullName, "air.json.tmp");
        Directory.CreateDirectory(blocked);
        studio.Live = false;
        await SettleAsync(studio);
        Assert.True(Assert.Single(portal.States).GetProperty("live").GetBoolean());

        Directory.Delete(blocked);
        await studio.SyncAsync();
        Assert.False(portal.States[^1].GetProperty("live").GetBoolean());
        Assert.Contains("\"Taken\":false", await File.ReadAllTextAsync(Path.Combine(directory.FullName, "air.json")), StringComparison.Ordinal);
    }

    /// <summary>Un son parti juste avant le rendu d'antenne n'est pas encore au journal : l'état attend de l'y voir.</summary>
    [Fact]
    public async Task ASpotStartedJustBeforeTheReleaseIsNeverForgotten()
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        await studio.PlayAsync(Spot, .2);
        studio.Render(.3);
        studio.Live = false;
        await studio.SyncAsync();
        Assert.Equal(["state"], portal.Order);
        await SettleAsync(studio);
        Assert.Equal(["state", "play", "state"], portal.Order);
        Assert.Equal(0, portal.States[^1].GetProperty("pendingPlays").GetInt32());
        await studio.Service.SynchronizePlanAsync(default);
        Assert.Equal("h24", AirOf(studio)); // Pas commencé : rendu.
    }

    /// <summary>Même si le portail n'a rien su du direct depuis un redémarrage, les passages partent d'abord.</summary>
    [Fact]
    public async Task ReleasingAfterAnOutageAndARestartStillWaitsForTheSpot()
    {
        var studio = await WithScreenAsync();
        await TakeAirAsync(studio);
        await studio.Service.Air.FlushAsync(default);
        portal.Online = false;
        studio = await RestartAsync();
        await studio.PlayAsync(Spot, .3);
        studio.Render(.1);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();
        studio.Live = false;
        portal.Online = true;
        time.Advance(10);
        await SettleAsync(studio);
        Assert.Equal(["state"], portal.Order); // Le son joue encore.
        studio.Render(.3);
        await SettleAsync(studio);
        Assert.Equal(["state", "play", "state"], portal.Order);
        Assert.Equal((false, 0), (portal.States[^1].GetProperty("live").GetBoolean(), portal.States[^1].GetProperty("pendingPlays").GetInt32()));
    }

    /// <summary>Fermeture pendant un son : durée entendue, passage, puis antenne rendue. Portail muet : au démarrage suivant.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingSendsTheCutSpotThenReleasesTheAir(bool online)
    {
        var studio = await WithScreenAsync();
        await studio.Journal.StartAsync(default);
        await TakeAirAsync(studio);
        await studio.PlayAsync(Spot, 2);
        studio.Render(.3);
        portal.Online = online;
        await studio.Journal.StopAsync(default);
        await studio.Reporter.FinishAsync(default);
        if (!online)
        {
            Assert.Equal(["state"], portal.Order);
            portal.Online = true;
            var next = await RestartAsync();
            Assert.False(next.Service.Air.IsTaken);
            await next.SyncAsync();
        }
        Assert.Equal(["state", "play", "state"], portal.Order);
        Assert.Equal(.3, Heard(Assert.Single(portal.Plays).Value), 2);
        Assert.Equal((false, 0), (portal.States[^1].GetProperty("live").GetBoolean(), portal.States[^1].GetProperty("pendingPlays").GetInt32()));
    }

    private static async Task SettleAsync(Studio studio)
    {
        await studio.Journal.DrainAsync(default);
        await studio.Journal.DrainAsync(default);
        await studio.SyncAsync();
    }
}
