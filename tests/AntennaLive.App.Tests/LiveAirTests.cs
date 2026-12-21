using System.Security.Cryptography;
using System.Text;
using AntennaLive.Integrations.AzuraCast;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Prise et rendu d'antenne, heure de reprise du H24 (AZC-05) et titre du direct (AZC-04), ADR-38. Un test par règle de
/// timing, horloge à la main : aucune pause réelle.
/// </summary>
public sealed class LiveAirTests
{
    private const string Address = "https://192.168.1.20";
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 21, 30, 0, TimeSpan.Zero);
    private static readonly LiveMetadata First = new("Premier titre", "Artiste");
    private static readonly LiveMetadata Second = new("Second titre", "Artiste");

    private static AzuraCastScheduleEntry Streamer(double startMinutes, double endMinutes, bool isNow = false) =>
        new(AzuraCastScheduleEntry.StreamerType, "Émission", Now.AddMinutes(startMinutes), Now.AddMinutes(endMinutes), isNow);

    private static AzuraCastScheduleEntry Playlist(double startMinutes, double endMinutes) =>
        new("playlist", "default", Now.AddMinutes(startMinutes), Now.AddMinutes(endMinutes), false);

    // Règles de l'heure de reprise (H24Resume) : une par test.

    [Fact]
    public void ResumeIsTheEndOfTheOngoingDjSlot() =>
        Assert.Equal(Now.AddMinutes(90), H24Resume.Find([Playlist(90, 400), Streamer(-30, 90)], Now));

    [Fact]
    public void ResumeTakesTheLatestEndWhenDjSlotsOverlap() =>
        Assert.Equal(Now.AddMinutes(120), H24Resume.Find([Streamer(-30, 60), Streamer(-10, 120)], Now));

    [Fact]
    public void ResumeTrustsTheOngoingFlagDespiteASmallClockGap() =>
        Assert.Equal(Now.AddMinutes(60), H24Resume.Find([Streamer(1, 60, isNow: true)], Now));

    [Fact]
    public void ResumeIsTheEndOfTheNextDjSlotWithinTwoHours() =>
        Assert.Equal(Now.AddMinutes(180), H24Resume.Find([Streamer(240, 300), Streamer(120, 180), Playlist(0, 120)], Now));

    [Fact]
    public void NoResumeForADjSlotMoreThanTwoHoursAway() =>
        Assert.Null(H24Resume.Find([Streamer(121, 200)], Now));

    [Fact]
    public void NoResumeForPlaylistsOrFinishedSlots()
    {
        Assert.Null(H24Resume.Find([Playlist(-10, 50), Streamer(-60, 0)], Now));
        Assert.Null(H24Resume.Find(null, Now));
        Assert.Null(H24Resume.Find([], Now));
    }

    // Lecture de la grille par le service AzuraCast.

    [Fact]
    public async Task ScheduleIsReadEveryMinuteAndFeedsTheResumeTime()
    {
        var (studio, preferences) = await ConfigureAsync();
        await using var _ = studio;
        var time = new ManualTime(Now);
        var simulator = new AzuraCastSimulator { Schedule = [Streamer(-30, 90)] };
        using var monitor = Monitor(preferences, time, simulator);

        await monitor.TickAsync(default);
        Assert.Equal(1, simulator.ScheduleRequests);
        Assert.Equal(Now.AddMinutes(90), monitor.Snapshot.ResumeAt);
        Assert.False(monitor.Snapshot.ResumeStale);

        for (int i = 0; i < 59; i++)
            await AdvanceAndTick(monitor, time, 1);
        Assert.Equal(1, simulator.ScheduleRequests);
        await AdvanceAndTick(monitor, time, 1);          // 60 s
        Assert.Equal(2, simulator.ScheduleRequests);
    }

    [Fact]
    public async Task ScheduleOutageGreysTheLastResumeTimeWithoutTouchingTheLight()
    {
        var (studio, preferences) = await ConfigureAsync();
        await using var _ = studio;
        var time = new ManualTime(Now);
        var simulator = new AzuraCastSimulator { Schedule = [Streamer(-30, 90)] };
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);

        simulator.ScheduleFailure = AzuraCastFetchStatus.NotFound;   // API publique de la station désactivée
        await AdvanceAndTick(monitor, time, 60);
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status);
        Assert.Equal(Now.AddMinutes(90), monitor.Snapshot.ResumeAt);
        Assert.True(monitor.Snapshot.ResumeStale);

        simulator.ScheduleFailure = AzuraCastFetchStatus.Ok;
        simulator.Schedule = [];
        await AdvanceAndTick(monitor, time, 60);
        Assert.Null(monitor.Snapshot.ResumeAt);
        Assert.False(monitor.Snapshot.ResumeStale);
    }

    [Fact]
    public async Task ResumeTimeDisappearsOnceTheSlotIsOver()
    {
        var (studio, preferences) = await ConfigureAsync();
        await using var _ = studio;
        var time = new ManualTime(Now);
        var simulator = new AzuraCastSimulator { Schedule = [Streamer(-30, 1)] };
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);
        Assert.Equal(Now.AddMinutes(1), monitor.Snapshot.ResumeAt);
        simulator.ScheduleFailure = AzuraCastFetchStatus.Unreachable;
        await AdvanceAndTick(monitor, time, 60);         // fin du créneau, grille muette : plus d'heure
        Assert.Null(monitor.Snapshot.ResumeAt);
    }

    // Envoi du titre du direct.

    [Fact]
    public async Task NothingIsSentBeforeTheAntennaIsTaken()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);

        sender.Publish(First);
        await sender.SendPendingAsync(default);
        Assert.Empty(simulator.Sent);
        Assert.Equal(LiveMetadataStatus.Off, sender.Status);

        monitor.SetLiveExpected(true);                   // prise d'antenne : le titre en cours part
        await sender.SendPendingAsync(default);
        var sent = Assert.Single(simulator.Sent);
        Assert.Equal(("azuracast", First, "cle"), sent);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);
    }

    [Fact]
    public async Task OnlyAChangeOfTitleIsSent()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);

        sender.Publish(First);
        await sender.SendPendingAsync(default);
        sender.Publish(new LiveMetadata("Premier titre", "Artiste"));
        await sender.SendPendingAsync(default);
        sender.Publish(null);                             // plus rien ne joue : le dernier titre reste
        await sender.SendPendingAsync(default);
        sender.Publish(Second);
        await sender.SendPendingAsync(default);
        Assert.Equal([First, Second], simulator.Sent.Select(sent => sent.Metadata));
    }

    [Fact]
    public async Task ReleaseStopsSendingAndANewTakeResendsTheCurrentTitle()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        sender.Publish(First);
        await sender.SendPendingAsync(default);

        monitor.SetLiveExpected(false);                  // rendu d'antenne
        sender.Publish(Second);
        await sender.SendPendingAsync(default);
        Assert.Single(simulator.Sent);
        Assert.Equal(LiveMetadataStatus.Off, sender.Status);

        monitor.SetLiveExpected(true);
        await sender.SendPendingAsync(default);
        Assert.Equal([First, Second], simulator.Sent.Select(sent => sent.Metadata));
    }

    [Fact]
    public async Task NoModeOrDisabledAzuraCastSendsNothing()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.None);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);
        sender.Publish(First);
        await sender.SendPendingAsync(default);

        Assert.True(await preferences.SaveAsync(false, false, "", "", Input(key: "", metadata: LiveMetadataMode.AzuraCast), default));
        await sender.SendPendingAsync(default);
        Assert.Empty(simulator.Sent);
        Assert.Equal(LiveMetadataStatus.Off, sender.Status);
    }

    [Fact]
    public async Task AFailureIsShownAndNotRetriedForTheSameTitle()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator { MetadataFailure = AzuraCastFetchStatus.ServerError };
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);
        sender.Publish(First);
        await sender.SendPendingAsync(default);
        Assert.Equal(LiveMetadataStatus.Failed, sender.Status);

        simulator.MetadataFailure = AzuraCastFetchStatus.Ok;
        await sender.SendPendingAsync(default);          // même titre : pas de nouvel essai avant 5 s
        Assert.Empty(simulator.Sent);
        Assert.Equal(LiveMetadataStatus.Failed, sender.Status);

        sender.Publish(Second);
        await sender.SendPendingAsync(default);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);

        simulator.MetadataFailure = AzuraCastFetchStatus.Unauthorized;
        sender.Publish(First);
        await sender.SendPendingAsync(default);
        Assert.Equal(LiveMetadataStatus.Refused, sender.Status);
    }

    [Fact]
    public async Task AHangingSendGivesUpAfterFiveSeconds()
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator { MetadataHang = true };
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        var timeout = new ControlledTimeout();
        using var sender = Sender(preferences, monitor, timeout, simulator);
        sender.Publish(First);

        var pending = sender.SendPendingAsync(default);
        Assert.False(pending.IsCompleted);
        Assert.Equal(TimeSpan.FromSeconds(5), timeout.DueTime);
        timeout.Expire();
        await pending;
        Assert.Equal(LiveMetadataStatus.Failed, sender.Status);
    }

    [Fact]
    public async Task MissingKeyOrIcecastAccessIsNotConfigured()
    {
        var (studio, preferences) = await ConfigureAsync(key: "", metadata: LiveMetadataMode.AzuraCast);
        await using var _ = studio;
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        using var sender = Sender(preferences, monitor, new ManualTime(Now), simulator);
        sender.Publish(First);
        await sender.SendPendingAsync(default);
        Assert.Equal(LiveMetadataStatus.NotConfigured, sender.Status);

        Assert.True(await preferences.SaveAsync(true, false, "", "", Input(metadata: LiveMetadataMode.Icecast), default));
        await sender.SendPendingAsync(default);          // réglage changé : nouvel essai
        Assert.Equal(LiveMetadataStatus.NotConfigured, sender.Status);
        Assert.Empty(simulator.Sent);
    }

    [Fact]
    public async Task IcecastReceivesTheDecryptedPasswordWhichIsNeverLogged()
    {
        string password = Guid.NewGuid().ToString("N");
        var (studio, preferences) = await ConfigureAsync(Input(metadata: LiveMetadataMode.Icecast,
            icecastAddress: "https://192.168.1.21:8443", icecastPassword: password));
        await using var _ = studio;
        var simulator = new AzuraCastSimulator { MetadataFailure = AzuraCastFetchStatus.Unauthorized };
        using var monitor = Monitor(preferences, new ManualTime(Now), simulator);
        monitor.SetLiveExpected(true);
        var log = new ListLogger();
        using var sender = new LiveMetadataSender(preferences, monitor, new ManualTime(Now), log, simulator, simulator);
        sender.Publish(First);
        await sender.SendPendingAsync(default);
        Assert.Equal(LiveMetadataStatus.Refused, sender.Status);
        Assert.NotEmpty(log.Lines);
        Assert.DoesNotContain(log.Lines, line => line.Contains(password, StringComparison.Ordinal) ||
            line.Contains(First.Title, StringComparison.Ordinal));

        simulator.MetadataFailure = AzuraCastFetchStatus.Ok;
        sender.Publish(Second);
        await sender.SendPendingAsync(default);
        Assert.Equal(("icecast", Second, password), simulator.Sent.Single());
    }

    // Nouvel essai et reprise du titre dans le Now Playing (AZC-08, ADR-77).

    private static AzuraCastNowPlaying Playing(LiveMetadata track) =>
        AzuraCastSimulator.Sample(live: true) with { Current = new AzuraCastSong(track.Title, track.Artist) };

    // Antenne prise et première lecture faite à t0, puis premier titre envoyé ; lecture suivante toutes les 15 s.
    private static async Task<(FaderStudio Studio, ManualTime Time, AzuraCastSimulator Simulator, AzuraCastMonitor Monitor,
        LiveMetadataSender Sender)> OnAirAsync(AzuraCastFetchStatus sending = AzuraCastFetchStatus.Ok)
    {
        var (studio, preferences) = await ConfigureAsync(key: "cle", metadata: LiveMetadataMode.AzuraCast);
        var time = new ManualTime(Now);
        var simulator = new AzuraCastSimulator { MetadataFailure = sending };
        var monitor = Monitor(preferences, time, simulator);
        monitor.SetLiveExpected(true);
        await monitor.TickAsync(default);
        var sender = Sender(preferences, monitor, time, simulator);
        sender.Publish(First);
        await sender.SendPendingAsync(default);
        return (studio, time, simulator, monitor, sender);
    }

    private static async Task ReadAsync(ManualTime time, AzuraCastMonitor monitor, LiveMetadataSender sender, double seconds)
    {
        await AdvanceAndTick(monitor, time, seconds);
        await sender.SendPendingAsync(default);
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    public async Task AFailedSendIsTriedAgainFiveSecondsLater(int seconds, int expected)
    {
        var (studio, time, simulator, monitor, sender) = await OnAirAsync(AzuraCastFetchStatus.ServerError);
        await using var _ = studio;
        using var __ = monitor;
        using var ___ = sender;
        simulator.MetadataFailure = AzuraCastFetchStatus.Ok;
        time.Advance(seconds);
        await sender.SendPendingAsync(default);
        Assert.Equal(expected, simulator.Sent.Count);
    }

    [Theory]
    [InlineData(AzuraCastFetchStatus.ServerError)]
    [InlineData(AzuraCastFetchStatus.Unauthorized)]
    public async Task ThereIsAtMostOneNewAttemptAndNoneAfterARefusal(AzuraCastFetchStatus failure)
    {
        var (studio, time, simulator, monitor, sender) = await OnAirAsync(failure);
        await using var _ = studio;
        using var __ = monitor;
        using var ___ = sender;
        if (failure == AzuraCastFetchStatus.ServerError)
        {
            time.Advance(5);
            await sender.SendPendingAsync(default);      // le seul nouvel essai échoue aussi
        }
        simulator.MetadataFailure = AzuraCastFetchStatus.Ok;
        time.Advance(60);
        await sender.SendPendingAsync(default);
        Assert.Empty(simulator.Sent);
    }

    [Fact]
    public async Task ATitleSeenInNowPlayingIsNeverReported()
    {
        var (studio, time, simulator, monitor, sender) = await OnAirAsync();
        await using var _ = studio;
        using var __ = monitor;
        using var ___ = sender;
        simulator.NowPlaying = Playing(First);
        await ReadAsync(time, monitor, sender, 15);
        simulator.NowPlaying = AzuraCastSimulator.Sample(live: true);   // confirmé une fois, plus rien à contrôler
        await ReadAsync(time, monitor, sender, 15);
        await ReadAsync(time, monitor, sender, 15);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);
    }

    [Fact]
    public async Task ATitleMissingFromNowPlayingIsReportedAfterTwoReadsAndThirtySeconds()
    {
        var (studio, time, simulator, monitor, sender) = await OnAirAsync();
        await using var _ = studio;
        using var __ = monitor;
        using var ___ = sender;
        await ReadAsync(time, monitor, sender, 15);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);
        await ReadAsync(time, monitor, sender, 15);
        Assert.Equal(LiveMetadataStatus.NotTakenUp, sender.Status);

        simulator.NowPlaying = Playing(First);           // repris avec du retard : l'alerte tombe
        await ReadAsync(time, monitor, sender, 15);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);
    }

    [Fact]
    public async Task NoAlertWithoutANowPlayingRead()
    {
        var (studio, time, simulator, monitor, sender) = await OnAirAsync();
        await using var _ = studio;
        using var __ = monitor;
        using var ___ = sender;
        simulator.Failure = AzuraCastFetchStatus.Unreachable;
        for (int i = 0; i < 4; i++)
            await ReadAsync(time, monitor, sender, 60);
        Assert.Equal(LiveMetadataStatus.Sent, sender.Status);
    }

    // Grille H24 (AZC-11).

    private static readonly TimeZoneInfo PlusOne = TimeZoneInfo.CreateCustomTimeZone("UTC+1", TimeSpan.FromHours(1), "UTC+1", "UTC+1");

    [Fact]
    public void GridKeepsUnfinishedSlotsInOrderWithTheOngoingOnesMarked()
    {
        var rows = H24Grid.Rows([Playlist(60, 120), Streamer(-30, 60), Playlist(-90, 0), Playlist(-30, 60)], Now, PlusOne);
        Assert.Equal(3, rows.Count);
        Assert.Equal([true, true, false], rows.Select(row => row.IsNow));
        Assert.Equal(AzuraCastText.GridDj, rows[0].Kind);
        Assert.Empty(H24Grid.Rows(null, Now, PlusOne));
    }

    [Fact]
    public void GridDatesASlotOfAnotherDay()
    {
        var row = Assert.Single(H24Grid.Rows([Playlist(1440, 1500)], Now, PlusOne));
        var start = TimeZoneInfo.ConvertTime(Now.AddMinutes(1440), PlusOne);
        Assert.StartsWith(start.ToString("dd/MM HH:mm", System.Globalization.CultureInfo.InvariantCulture), row.Time, StringComparison.Ordinal);
    }

    [Fact]
    public void GridFooterSaysEmptyOrUnavailable()
    {
        Assert.Equal("", H24Grid.Summary(null, false));
        Assert.Equal(AzuraCastText.GridUnavailable, H24Grid.Summary(null, true));
        Assert.Equal(string.Format(AzuraCastText.GridFooter, AzuraCastText.GridEmpty), H24Grid.Summary([], false));
    }

    [Fact]
    public async Task AGridOutageKeepsTheLastGridGreyedWithItsReadTime()
    {
        var (studio, preferences) = await ConfigureAsync();
        await using var _ = studio;
        var time = new ManualTime(Now);
        var simulator = new AzuraCastSimulator { Schedule = [Playlist(-30, 90)] };
        using var monitor = Monitor(preferences, time, simulator);
        var panel = new AzuraCastPanel();
        await monitor.TickAsync(default);
        simulator.ScheduleFailure = AzuraCastFetchStatus.Unreachable;
        await AdvanceAndTick(monitor, time, 60);

        panel.Apply(monitor.Snapshot, TimeZoneInfo.Utc);
        Assert.True(panel.IsGridStale);
        Assert.Single(panel.GridRows);
        Assert.Equal(string.Format(AzuraCastText.GridStale, Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)),
            panel.GridNote);

        await AdvanceAndTick(monitor, time, 90 * 60);    // le créneau est fini : il sort sans nouvelle lecture réussie
        panel.Apply(monitor.Snapshot, TimeZoneInfo.Utc);
        Assert.Empty(panel.GridRows);
    }

    // Réglages Icecast.

    [Fact]
    public async Task IcecastPasswordIsProtectedAndBoundToAddressMountAndUser()
    {
        string password = Guid.NewGuid().ToString("N");
        var (studio, preferences) = await ConfigureAsync(Input(metadata: LiveMetadataMode.Icecast,
            icecastAddress: "https://192.168.1.21:8443", icecastPassword: password));
        await using var _ = studio;
        var stored = await studio.Settings.GetAsync(IntegrationPreferences.Key, default);
        Assert.DoesNotContain(password, stored);
        var icecast = preferences.Current.AzuraCast!.Icecast!;
        Assert.Equal(password, Encoding.UTF8.GetString(
            ProtectedData.Unprotect(icecast.ProtectedPassword!, null, DataProtectionScope.LocalMachine)));
        Assert.Equal(password, preferences.ReadIcecastPassword(icecast));

        var reloaded = new IntegrationPreferences(studio.Settings, new SecretProtector());
        await reloaded.LoadAsync(default);
        Assert.False(reloaded.LoadFailed);
        Assert.Equal(LiveMetadataMode.Icecast, reloaded.Current.AzuraCastOrDefault.Metadata);
        Assert.Equal("/radio.mp3", reloaded.Current.AzuraCastOrDefault.IcecastOrDefault.Mount);

        var keep = Input(metadata: LiveMetadataMode.Icecast, icecastAddress: "https://192.168.1.21:8443");
        Assert.True(await preferences.SaveAsync(true, false, "", "", keep, default));
        Assert.NotNull(preferences.Current.AzuraCast!.Icecast!.ProtectedPassword);
        Assert.True(await preferences.SaveAsync(true, false, "", "", keep with { IcecastUser = "admin" }, default));
        Assert.Null(preferences.Current.AzuraCast!.Icecast!.ProtectedPassword);
        Assert.True(await preferences.SaveAsync(true, false, "", "", keep with { IcecastAddress = "" }, default));
        Assert.Null(preferences.Current.AzuraCast!.Icecast);
    }

    [Theory]
    [InlineData("http://192.168.1.21:8000", "/radio.mp3", "source", "")]
    [InlineData("https://8.8.8.8", "/radio.mp3", "source", "")]
    [InlineData("https://192.168.1.21", "radio.mp3", "source", "")]
    [InlineData("https://192.168.1.21", "/radio.mp3", "a:b", "")]
    [InlineData("https://192.168.1.21", "/radio.mp3", "source", "avec espace")]
    [InlineData("", "", "", "secret")]
    public async Task OddIcecastSettingsAreRefused(string address, string mount, string user, string password)
    {
        var (studio, preferences) = await ConfigureAsync();
        await using var _ = studio;
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(metadata: LiveMetadataMode.Icecast,
            icecastAddress: address, icecastMount: mount, icecastUser: user, icecastPassword: password), default));
    }

    [Fact]
    public async Task SettingsFrom13aLoadWithoutMetadata()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        await studio.Settings.SetAsync(IntegrationPreferences.Key, """
            {"AzuraCastEnabled":true,"OnAirDeskEnabled":false,"AzuraCast":{"Endpoint":"https://192.168.1.20","Station":"radio",
             "PollSeconds":15,"DegradedFailures":3,"DegradedSeconds":45,"LiveAlertSeconds":20}}
            """, default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        await preferences.LoadAsync(default);
        Assert.False(preferences.LoadFailed);
        Assert.Equal(LiveMetadataMode.None, preferences.Current.AzuraCastOrDefault.Metadata);
        Assert.Null(preferences.Current.AzuraCastOrDefault.Icecast);
    }

    // Bandeau et pied.

    [Fact]
    public void AirButtonTakesAtOnceAndReleasesOnlyAfterConfirmation()
    {
        var panel = new AzuraCastPanel();
        var relayed = new List<bool>();
        panel.ExpectedChanged = relayed.Add;
        bool answer = false;
        panel.ConfirmRelease = () => answer;
        Assert.Equal(AzuraCastText.AirTake, panel.AirLabel);

        panel.ToggleAirCommand.Execute(null);
        Assert.Equal([true], relayed);
        Assert.Equal(AzuraCastText.AirRelease, panel.AirLabel);

        panel.ToggleAirCommand.Execute(null);            // rendu refusé à la confirmation
        Assert.Equal([true], relayed);
        Assert.True(panel.LiveExpected);

        answer = true;
        panel.ToggleAirCommand.Execute(null);
        Assert.Equal([true, false], relayed);
        Assert.Equal(AzuraCastText.AirTake, panel.AirLabel);
    }

    [Fact]
    public void FooterShowsTheResumeTimeOrSaysItIsNotScheduled()
    {
        var panel = new AzuraCastPanel();
        var playing = AzuraCastSimulator.Sample(live: true);
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+1", TimeSpan.FromHours(1), "UTC+1", "UTC+1");

        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Online, playing, Now, LiveCheck.Live, true,
            new DateTimeOffset(2026, 12, 18, 22, 0, 0, TimeSpan.Zero)), zone);
        Assert.Equal(string.Format(AzuraCastText.ResumeAt, "23:00"), panel.Resume);
        Assert.False(panel.IsResumeStale);

        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Degraded, playing, Now, LiveCheck.Unverified, true,
            new DateTimeOffset(2026, 12, 18, 22, 0, 0, TimeSpan.Zero), ResumeStale: true), zone);
        Assert.True(panel.IsResumeStale);

        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Online, playing, Now, LiveCheck.Live, true), zone);
        Assert.Equal(AzuraCastText.ResumeUnknown, panel.Resume);
        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Online, playing, Now, LiveCheck.None, false), zone);
        Assert.Equal("", panel.Resume);
        panel.Apply(AzuraCastSnapshot.Off with { LiveExpected = true }, zone);
        Assert.Equal("", panel.Resume);
    }

    [Fact]
    public void MetadataBadgeShowsOnlyProblems()
    {
        var panel = new AzuraCastPanel();
        panel.ApplyMetadata(LiveMetadataStatus.Sent);
        Assert.Equal((LightState.Off, ""), (panel.MetadataAlertLevel, panel.MetadataAlert));
        panel.ApplyMetadata(LiveMetadataStatus.Failed);
        Assert.Equal((LightState.Error, AzuraCastText.MetadataFailed), (panel.MetadataAlertLevel, panel.MetadataAlert));
        panel.ApplyMetadata(LiveMetadataStatus.Refused);
        Assert.Equal(AzuraCastText.MetadataRefused, panel.MetadataAlert);
        panel.ApplyMetadata(LiveMetadataStatus.NotConfigured);
        Assert.Equal((LightState.Warning, AzuraCastText.MetadataNotConfigured), (panel.MetadataAlertLevel, panel.MetadataAlert));
        panel.ApplyMetadata(LiveMetadataStatus.Waiting);
        Assert.Equal("", panel.MetadataAlert);
    }

    private static AzuraCastInput Input(string key = "", LiveMetadataMode metadata = LiveMetadataMode.None,
        string icecastAddress = "", string icecastMount = "/radio.mp3", string icecastUser = "source", string icecastPassword = "") =>
        new(Address, "radio", key, 15, 3, 45, 20, metadata, icecastAddress, icecastAddress.Length == 0 ? "" : icecastMount,
            icecastAddress.Length == 0 ? "" : icecastUser, icecastPassword);

    private static Task<(FaderStudio Studio, IntegrationPreferences Preferences)> ConfigureAsync(string key = "",
        LiveMetadataMode metadata = LiveMetadataMode.None) => ConfigureAsync(Input(key, metadata));

    private static async Task<(FaderStudio Studio, IntegrationPreferences Preferences)> ConfigureAsync(AzuraCastInput input)
    {
        var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(true, false, "", "", input, default));
        return (studio, preferences);
    }

    private static AzuraCastMonitor Monitor(IntegrationPreferences preferences, TimeProvider time, IAzuraCastClient client) =>
        new(preferences, time, NullLogger<AzuraCastMonitor>.Instance, client);

    private static LiveMetadataSender Sender(IntegrationPreferences preferences, AzuraCastMonitor monitor, TimeProvider time,
        AzuraCastSimulator simulator) =>
        new(preferences, monitor, time, NullLogger<LiveMetadataSender>.Instance, simulator, simulator);

    private static async Task AdvanceAndTick(AzuraCastMonitor monitor, ManualTime time, double seconds)
    {
        time.Advance(seconds);
        await monitor.TickAsync(default);
    }

    private sealed class ListLogger : ILogger<LiveMetadataSender>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }

    private sealed class ControlledTimeout : TimeProvider
    {
        private readonly Timer timer = new(_ => { });
        private Action? expire;
        public TimeSpan DueTime { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            DueTime = dueTime;
            expire = () => callback(state);
            return timer;
        }

        public void Expire() => expire!();
    }
}
