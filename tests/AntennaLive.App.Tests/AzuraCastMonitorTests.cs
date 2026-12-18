using System.Security.Cryptography;
using System.Text;
using AntennaLive.Audio;
using AntennaLive.Integrations.AzuraCast;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Lecture du Now Playing (AZC-02) et contrôle de prise d'antenne (AZC-06), ADR-37. Un test par règle de timing, horloge à
/// la main : aucune pause réelle.
/// </summary>
public sealed class AzuraCastMonitorTests
{
    private const string Address = "https://192.168.1.20";

    private static AzuraCastInput Input(string station = "radio", string key = "", int poll = 15, int failures = 3,
        int degraded = 45, int liveAlert = 20, string address = Address) =>
        new(address, station, key, poll, failures, degraded, liveAlert);

    private static async Task<(FaderStudio Studio, IntegrationPreferences Preferences)> ConfigureAsync(AzuraCastInput? input,
        bool enabled = true)
    {
        var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(enabled, false, "", "", input ?? Input(), default));
        return (studio, preferences);
    }

    private static AzuraCastMonitor Monitor(IntegrationPreferences preferences, TimeProvider time, IAzuraCastClient client) =>
        new(preferences, time, NullLogger<AzuraCastMonitor>.Instance, client);

    [Fact]
    public async Task DisabledByDefaultAndNotConfiguredWithoutAddress()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, new ManualTime(), simulator);
        await monitor.TickAsync(default);
        Assert.Equal(AzuraCastStatus.Disabled, monitor.Snapshot.Status);

        Assert.True(await preferences.SaveAsync(true, false, "", "", default));
        await monitor.TickAsync(default);
        Assert.Equal(AzuraCastStatus.NotConfigured, monitor.Snapshot.Status);
        Assert.Equal(0, simulator.Requests);
    }

    [Fact]
    public async Task PollsAtTheConfiguredIntervalOnly()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 12));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, time, simulator);

        await monitor.TickAsync(default);
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status);
        Assert.Equal("Titre H24", monitor.Snapshot.NowPlaying?.Current?.Title);
        Assert.Equal(1, simulator.Requests);

        time.Advance(11);
        await monitor.TickAsync(default);
        Assert.Equal(1, simulator.Requests);
        time.Advance(1);
        await monitor.TickAsync(default);
        Assert.Equal(2, simulator.Requests);
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public async Task PollIntervalIsBounded(int seconds, bool accepted)
    {
        var (studio, preferences) = await ConfigureAsync(Input());
        await using var _ = studio;
        Assert.Equal(accepted, await preferences.SaveAsync(true, false, "", "", Input(poll: seconds), default));
    }

    [Theory]
    [InlineData(0, 45, 20)]
    [InlineData(11, 45, 20)]
    [InlineData(3, 14, 20)]
    [InlineData(3, 601, 20)]
    [InlineData(3, 45, 4)]
    [InlineData(3, 45, 301)]
    public async Task ToleranceAndAlertDelaysAreBounded(int failures, int degraded, int liveAlert)
    {
        var (studio, preferences) = await ConfigureAsync(Input());
        await using var _ = studio;
        Assert.False(await preferences.SaveAsync(true, false, "", "",
            Input(failures: failures, degraded: degraded, liveAlert: liveAlert), default));
    }

    [Fact]
    public async Task FailureDoublesTheDelayUpToSixtySeconds()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 15, failures: 10, degraded: 600));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator { Failure = AzuraCastFetchStatus.ServerError };
        using var monitor = Monitor(preferences, time, simulator);

        await monitor.TickAsync(default);                // échec 1 : prochain essai à 30 s
        await AdvanceAndTick(monitor, time, 29);
        Assert.Equal(1, simulator.Requests);
        await AdvanceAndTick(monitor, time, 1);
        Assert.Equal(2, simulator.Requests);             // échec 2 : 60 s
        await AdvanceAndTick(monitor, time, 59);
        Assert.Equal(2, simulator.Requests);
        await AdvanceAndTick(monitor, time, 1);
        Assert.Equal(3, simulator.Requests);             // échec 3 : 120 s plafonnés à 60 s
        await AdvanceAndTick(monitor, time, 60);
        Assert.Equal(4, simulator.Requests);
    }

    [Fact]
    public async Task DegradedAfterConsecutiveFailuresKeepsLastNowPlayingThenRecovers()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 10, failures: 3, degraded: 600));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);
        var received = monitor.Snapshot.Received;

        simulator.Failure = AzuraCastFetchStatus.InvalidResponse;
        await AdvanceAndTick(monitor, time, 10);
        await AdvanceAndTick(monitor, time, 20);
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status); // 2 échecs : toléré
        await AdvanceAndTick(monitor, time, 40);
        Assert.Equal(AzuraCastStatus.Degraded, monitor.Snapshot.Status);
        Assert.Equal("Titre H24", monitor.Snapshot.NowPlaying?.Current?.Title);
        Assert.Equal(received, monitor.Snapshot.Received);

        simulator.Failure = AzuraCastFetchStatus.Ok;
        await AdvanceAndTick(monitor, time, 60);
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status);
        Assert.Equal(time.GetUtcNow(), monitor.Snapshot.Received);
    }

    [Fact]
    public async Task DegradedAfterToleranceDurationEvenWithFewFailures()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 15, failures: 10, degraded: 45));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);

        simulator.Failure = AzuraCastFetchStatus.Unreachable;
        await AdvanceAndTick(monitor, time, 15);         // 15 s sans succès
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status);
        await AdvanceAndTick(monitor, time, 29);         // 44 s : pas d'essai avant 45 s
        Assert.Equal(AzuraCastStatus.Online, monitor.Snapshot.Status);
        await AdvanceAndTick(monitor, time, 1);          // 45 s, 2e échec seulement
        Assert.Equal(AzuraCastStatus.Degraded, monitor.Snapshot.Status);
    }

    [Fact]
    public async Task RefusedKeyAndUnknownStationShowAtOnceAndSlowDown()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 10));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator { Failure = AzuraCastFetchStatus.Unauthorized };
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);
        Assert.Equal(AzuraCastStatus.Unauthorized, monitor.Snapshot.Status);
        await AdvanceAndTick(monitor, time, 59);
        Assert.Equal(1, simulator.Requests);

        simulator.Failure = AzuraCastFetchStatus.NotFound;
        await AdvanceAndTick(monitor, time, 1);
        Assert.Equal(AzuraCastStatus.StationNotFound, monitor.Snapshot.Status);
    }

    [Fact]
    public async Task SlowServerIsCancelledAfterTheTimeoutAndCountsAsFailure()
    {
        var (studio, preferences) = await ConfigureAsync(Input(failures: 1));
        await using var _ = studio;
        var time = new ControlledTimeout();
        var simulator = new AzuraCastSimulator { Hang = true };
        using var monitor = Monitor(preferences, time, simulator);
        var tick = monitor.TickAsync(default);
        Assert.False(tick.IsCompleted);
        Assert.Equal(AzuraCastMonitor.Timeout, time.DueTime);

        time.Expire();
        await tick;
        Assert.Equal(AzuraCastStatus.Degraded, monitor.Snapshot.Status);
    }

    [Fact]
    public async Task ExpectedLiveNotSeenRaisesTheAlertAfterTheDelayBetweenPolls()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 15, liveAlert: 20));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator();
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);
        Assert.Equal(LiveCheck.None, monitor.Snapshot.Live);

        monitor.SetLiveExpected(true);
        Assert.Equal(LiveCheck.Waiting, monitor.Snapshot.Live);
        await AdvanceAndTick(monitor, time, 19);
        Assert.Equal(LiveCheck.Waiting, monitor.Snapshot.Live);
        await AdvanceAndTick(monitor, time, 1);          // 20 s : entre deux lectures, l'alerte tombe à l'heure
        Assert.Equal(LiveCheck.Missing, monitor.Snapshot.Live);
        Assert.Equal(2, simulator.Requests);

        simulator.IsLive = true;
        await AdvanceAndTick(monitor, time, 14);         // lecture suivante à 34 s
        Assert.Equal(LiveCheck.Live, monitor.Snapshot.Live);

        monitor.SetLiveExpected(false);
        Assert.Equal(LiveCheck.None, monitor.Snapshot.Live);
        Assert.False(monitor.Snapshot.LiveExpected);
    }

    [Fact]
    public async Task DjDropDuringExpectedLiveAlertsAfterTheDelay()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 10, liveAlert: 5));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator { IsLive = true };
        using var monitor = Monitor(preferences, time, simulator);
        await monitor.TickAsync(default);
        monitor.SetLiveExpected(true);
        Assert.Equal(LiveCheck.Live, monitor.Snapshot.Live);

        simulator.IsLive = false;
        await AdvanceAndTick(monitor, time, 10);         // décrochage vu à 10 s
        Assert.Equal(LiveCheck.Waiting, monitor.Snapshot.Live);
        await AdvanceAndTick(monitor, time, 4);
        Assert.Equal(LiveCheck.Waiting, monitor.Snapshot.Live);
        await AdvanceAndTick(monitor, time, 1);
        Assert.Equal(LiveCheck.Missing, monitor.Snapshot.Live);
    }

    [Fact]
    public async Task ExpectedLiveWithAzuraCastDownIsUnverifiedNotMissing()
    {
        var (studio, preferences) = await ConfigureAsync(Input(poll: 10, liveAlert: 20));
        await using var _ = studio;
        var time = new ManualTime();
        var simulator = new AzuraCastSimulator { Failure = AzuraCastFetchStatus.ServerError };
        using var monitor = Monitor(preferences, time, simulator);
        monitor.SetLiveExpected(true);
        await monitor.TickAsync(default);
        await AdvanceAndTick(monitor, time, 20);
        Assert.Equal(LiveCheck.Unverified, monitor.Snapshot.Live);
    }

    [Fact]
    public async Task ApiKeyIsStoredProtectedSentDecryptedAndBoundToAddressAndStation()
    {
        string key = Guid.NewGuid().ToString("N");
        var (studio, preferences) = await ConfigureAsync(Input(key: key));
        await using var _ = studio;
        var stored = await studio.Settings.GetAsync(IntegrationPreferences.Key, default);
        Assert.DoesNotContain(key, stored);
        var cipher = preferences.Current.AzuraCast!.ProtectedKey!;
        Assert.Equal(key, Encoding.UTF8.GetString(ProtectedData.Unprotect(cipher, null, DataProtectionScope.LocalMachine)));

        var simulator = new AzuraCastSimulator();
        using (var monitor = Monitor(preferences, new ManualTime(), simulator))
            await monitor.TickAsync(default);
        Assert.Equal(key, simulator.LastApiKey);

        Assert.True(await preferences.SaveAsync(true, false, "", "", Input(key: ""), default));
        Assert.NotNull(preferences.Current.AzuraCast!.ProtectedKey);
        Assert.True(await preferences.SaveAsync(true, false, "", "", Input(station: "autre"), default));
        Assert.Null(preferences.Current.AzuraCast!.ProtectedKey);
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(address: "https://8.8.8.8"), default));
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(address: "http://192.168.1.20"), default));
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(station: "../x"), default));
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(key: "avec espace"), default));
        Assert.False(await preferences.SaveAsync(true, false, "", "", Input(address: "", station: "radio"), default));
    }

    [Fact]
    public async Task SettingsFromBeforeThisStepStillLoad()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        await studio.Settings.SetAsync(IntegrationPreferences.Key, """{"AzuraCastEnabled":true,"OnAirDeskEnabled":false}""", default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        await preferences.LoadAsync(default);
        Assert.False(preferences.LoadFailed);
        Assert.True(preferences.Current.AzuraCastEnabled);
        Assert.Equal(AzuraCastSettings.DefaultPoll, preferences.Current.AzuraCastOrDefault.PollSeconds);

        var reloaded = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await reloaded.SaveAsync(true, false, "", "", Input(poll: 30), default));
        var again = new IntegrationPreferences(studio.Settings, new SecretProtector());
        await again.LoadAsync(default);
        Assert.Equal(30, again.Current.AzuraCastOrDefault.PollSeconds);
        Assert.Equal("radio", again.Current.AzuraCastOrDefault.Station);
    }

    [Fact]
    public async Task HangingAzuraCastNeverHoldsTheAudio()
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync();
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(true, false, "", "", Input(), default));
        var simulator = new AzuraCastSimulator { Hang = true };
        using var monitor = Monitor(preferences, TimeProvider.System, simulator);
        var deck = studio.Players[PlayerId.DeckA];
        await deck.LoadAsync(studio.WriteWave(30), default);
        Assert.True(deck.TryPlay());
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Playing);

        await monitor.StartAsync(default);
        try
        {
            await FaderStudio.UntilAsync(() => simulator.Requests > 0, "requête AzuraCast en attente");
            var position = deck.Snapshot.Position;
            await FaderStudio.UntilAsync(() => deck.Snapshot.Position > position, "lecture pendant l'attente");
            Assert.NotEqual(AzuraCastStatus.Online, monitor.Snapshot.Status);
        }
        finally { await monitor.StopAsync(default); }
    }

    [Fact]
    public void PanelShowsFooterLiveAlertAndRelaysOnlyOperatorToggles()
    {
        var panel = new AzuraCastPanel();
        var relayed = new List<bool>();
        panel.ExpectedChanged = relayed.Add;
        var playing = AzuraCastSimulator.Sample(live: false);
        var received = new DateTimeOffset(2026, 12, 18, 20, 15, 30, TimeSpan.Zero);

        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Online, playing, received, LiveCheck.None, false), TimeZoneInfo.Utc);
        Assert.True(panel.IsActive);
        Assert.Equal(string.Format(AzuraCastText.Footer, AzuraCastText.OnlineH24), panel.Header);
        Assert.Contains("Artiste H24", panel.Current);
        Assert.Contains("Titre suivant", panel.Next);
        Assert.Contains("12", panel.Listeners);
        Assert.False(panel.IsStale);
        Assert.Equal(LightState.Off, panel.LiveAlertLevel);

        panel.Apply(new AzuraCastSnapshot(AzuraCastStatus.Degraded, playing, received, LiveCheck.Missing, true), TimeZoneInfo.Utc);
        Assert.True(panel.IsStale);
        Assert.Contains("20:15:30", panel.Stale);
        Assert.Equal(AzuraCastText.LiveMissing, panel.LiveAlert);
        Assert.Equal(LightState.Error, panel.LiveAlertLevel);
        Assert.Empty(relayed);                           // l'état venu du service n'est pas renvoyé

        panel.LiveExpected = false;
        Assert.Equal(new[] { false }, relayed);

        panel.Apply(AzuraCastSnapshot.Off, TimeZoneInfo.Utc);
        Assert.False(panel.IsActive);
    }

    [Fact]
    public void BannerLightSaysH24OrLiveAndDegradedInText()
    {
        var live = AzuraCastSimulator.Sample(live: true);
        Assert.Equal(AzuraCastText.OnlineLive,
            AzuraCastPanel.Light(new(AzuraCastStatus.Online, live, null, LiveCheck.None, false)).Text);
        var (state, text, _) = AzuraCastPanel.Light(new(AzuraCastStatus.Degraded, live, null, LiveCheck.None, false));
        Assert.Equal((LightState.Error, AzuraCastText.Degraded), (state, text));
        Assert.Equal(IntegrationText.Standalone, AzuraCastPanel.Light(AzuraCastSnapshot.Off).Text);
    }

    private static async Task AdvanceAndTick(AzuraCastMonitor monitor, ManualTime time, double seconds)
    {
        time.Advance(seconds);
        await monitor.TickAsync(default);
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
