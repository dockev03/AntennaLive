using System.Security.Cryptography;
using System.Text;
using AntennaLive.Audio;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class OnAirDeskSyncTests
{
    [Fact]
    public async Task HostedWorkerResendsOnlyCurrentStateAfterCutWhileAudioContinues()
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync();
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        var simulator = new OnAirDeskSimulator();
        using var service = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, simulator);
        Assert.True(await preferences.SaveAsync(false, true, "https://192.168.1.12", "test-token", default));
        var started = DateTimeOffset.UnixEpoch;
        var first = new StudioTrack("Premier", "Artiste", TimeSpan.FromSeconds(30), started, null, null);
        var current = first with { Title = "En cours", Intro = TimeSpan.FromSeconds(3) };
        var next = first with { Title = "Suivant", Started = null };
        service.Publish(new(first, null, true));

        var deck = studio.Players[PlayerId.DeckA];
        await deck.LoadAsync(studio.WriteWave(30), default);
        Assert.True(deck.TryPlay());
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Playing);
        await service.StartAsync(default);
        try
        {
            await FaderStudio.UntilAsync(() => service.Status == OnAirDeskStatus.Connected, "connexion");
            Assert.Equal(first, simulator.Latest?.Current);
            simulator.Online = false;
            await FaderStudio.UntilAsync(() => service.Status == OnAirDeskStatus.Offline, "coupure");
            var position = deck.Snapshot.Position;
            service.Publish(new(current, next, true));
            var finalState = new StudioState(current, next, false);
            service.Publish(finalState);
            await FaderStudio.UntilAsync(() => deck.Snapshot.Position > position, "lecture pendant la coupure");
            Assert.Equal(first, simulator.Latest?.Current);
            Assert.Equal(1, simulator.Sends);

            simulator.Online = true;
            await FaderStudio.UntilAsync(() => service.Status == OnAirDeskStatus.Connected, "reconnexion");
            Assert.Equal(finalState, simulator.Latest);
            Assert.Equal(2, simulator.Sends);
            Assert.True(simulator.Probes > 0);
        }
        finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task ReconnectResendsEvenIfStateDidNotChange()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(false, true, "https://desk.studio", "test-token", default));
        var simulator = new OnAirDeskSimulator();
        using var service = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, simulator);
        await service.SynchronizeAsync(default);
        simulator.Online = false;
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskStatus.Offline, service.Status);

        simulator.Online = true;
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskStatus.Connected, service.Status);
        Assert.Equal(new StudioState(null, null, null), simulator.Latest);
        Assert.Equal(2, simulator.Sends);
    }

    [Fact]
    public async Task UnchangedStateIsProbedThenResentPeriodically()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(false, true, "https://desk.studio", "test-token", default));
        var simulator = new OnAirDeskSimulator();
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        using var service = new OnAirDeskSync(preferences, time, NullLogger<OnAirDeskSync>.Instance, simulator);
        await service.SynchronizeAsync(default);
        Assert.Equal(1, simulator.Sends);

        time.Now += OnAirDeskSync.Refresh - TimeSpan.FromSeconds(1);
        await service.SynchronizeAsync(default);
        Assert.Equal(1, simulator.Sends);
        Assert.Equal(1, simulator.Probes);

        time.Now += TimeSpan.FromSeconds(1);
        await service.SynchronizeAsync(default);
        Assert.Equal(2, simulator.Sends);
        Assert.Equal(1, simulator.Probes);
        Assert.Equal(OnAirDeskStatus.Connected, service.Status);

        time.Now += TimeSpan.FromSeconds(2);
        await service.SynchronizeAsync(default);
        Assert.Equal(2, simulator.Sends);
        Assert.Equal(2, simulator.Probes);
    }

    [Fact]
    public async Task SlowTransportIsCancelledAndMarkedOffline()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(false, true, "https://desk.studio", "test-token", default));
        var time = new ControlledTimeout();
        using var service = new OnAirDeskSync(preferences, time, NullLogger<OnAirDeskSync>.Instance, new SlowTransport());
        var sync = service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskStatus.Connecting, service.Status);
        Assert.False(sync.IsCompleted);
        Assert.Equal(TimeSpan.FromSeconds(2), time.DueTime);

        time.Expire();
        await sync.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(OnAirDeskStatus.Offline, service.Status);
    }

    [Fact]
    public async Task DisabledIntegrationAndMissingWireAdapterLeaveStudioUsable()
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync();
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        var simulator = new OnAirDeskSimulator();
        using var service = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, simulator);
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskStatus.Disabled, service.Status);
        Assert.False(preferences.Current.AzuraCastEnabled);
        Assert.Equal(0, simulator.Sends);
        Assert.Equal(0, simulator.Probes);
        var deck = studio.Players[PlayerId.DeckA];
        await deck.LoadAsync(studio.WriteWave(5), default);
        Assert.True(deck.TryPlay());
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Playing);

        Assert.True(await preferences.SaveAsync(true, true, "https://desk.studio", "test-token", default));
        using var pending = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance);
        await pending.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskStatus.Pending, pending.Status);
    }

    [Fact]
    public async Task StoresMachineProtectedTokenAndRequiresNewTokenWhenEndpointChanges()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var protector = new SecretProtector();
        var preferences = new IntegrationPreferences(studio.Settings, protector);
        string token = Guid.NewGuid().ToString();
        const string endpoint = "https://192.168.1.12";
        Assert.True(await preferences.SaveAsync(false, true, endpoint, token, default));
        var stored = await studio.Settings.GetAsync(IntegrationPreferences.Key, default);
        Assert.DoesNotContain(token, stored);
        var reloaded = new IntegrationPreferences(studio.Settings, protector);
        await reloaded.LoadAsync(default);
        var cipher = Assert.IsType<byte[]>(reloaded.Current.ProtectedToken);
        Assert.Equal(token, Encoding.UTF8.GetString(ProtectedData.Unprotect(cipher, null, DataProtectionScope.LocalMachine)));
        Assert.True(await reloaded.SaveAsync(true, true, endpoint, "", default));
        Assert.False(await reloaded.SaveAsync(true, true, "https://192.168.1.13", "", default));
        Assert.False(await reloaded.SaveAsync(true, true, "http://192.168.1.12", token, default));
        Assert.False(await reloaded.SaveAsync(true, true, "https://8.8.8.8", token, default));
        Assert.Equal(new Uri(endpoint), reloaded.Current.Endpoint);

        await studio.Settings.SetAsync(IntegrationPreferences.Key,
            """{"OnAirDeskEnabled":true,"Endpoint":"https://desk.studio","ProtectedToken":"YmFk"}""", default);
        var invalid = new IntegrationPreferences(studio.Settings, protector);
        await invalid.LoadAsync(default);
        Assert.True(invalid.LoadFailed);
        Assert.False(invalid.Current.OnAirDeskEnabled);
    }

    private sealed class SlowTransport : IOnAirDeskTransport
    {
        public async Task<bool> SendAsync(Uri endpoint, string token, StudioState state, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return true;
        }

        public Task<bool> ProbeAsync(Uri endpoint, string token, CancellationToken cancellationToken) =>
            throw new InvalidOperationException();
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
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
