using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class OnAirDeskRegieSyncTests
{
    private static readonly OnAirDeskRegieMessage Order = new("m1", "order", "Conclus", true, "Paul",
        new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero), 10_000, false);

    [Fact]
    public async Task NothingIsReadWhileOnAirDeskIsDisabled()
    {
        await using var studio = new FaderStudio();
        var (service, simulator, _, _) = await CreateAsync(studio, enabled: false);
        simulator.Regie = new(1, Order, true, []);

        await service.SynchronizeAsync(default);

        Assert.Equal(RegieSnapshot.Empty, service.Current);
    }

    [Fact]
    public async Task MessageExpiresOnItsOwnClockEvenWhenTheLinkIsLost()
    {
        await using var studio = new FaderStudio();
        var (service, simulator, clock, _) = await CreateAsync(studio);
        simulator.Regie = new(1, Order, true, [new("station", "Radio Test")]);
        await service.SynchronizeAsync(default);

        simulator.Online = false;
        clock.Advance(9);
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskRegieStatus.Offline, service.Current.Status);
        Assert.Equal("Conclus", service.Current.Message?.Text);
        Assert.Single(service.Current.Liners);

        clock.Advance(1);
        Assert.Null(service.Current.Message);
    }

    [Fact]
    public async Task AcknowledgementIsKeptUntilTheServerReceivesIt()
    {
        await using var studio = new FaderStudio();
        var (service, simulator, _, _) = await CreateAsync(studio);
        simulator.Regie = new(1, Order, true, []);
        await service.SynchronizeAsync(default);

        simulator.SeenResult = OnAirDeskSeenResult.Retry;
        service.Acknowledge();
        await service.SynchronizeAsync(default);
        Assert.True(service.Current.SeenPending);
        Assert.Empty(simulator.Seen);

        simulator.SeenResult = OnAirDeskSeenResult.Accepted;
        await service.SynchronizeAsync(default);
        Assert.Equal(["m1"], simulator.Seen);
        Assert.False(service.Current.SeenPending);
        Assert.True(service.Current.Message!.Seen);
    }

    [Fact]
    public async Task AcknowledgementOfAReplacedMessageIsDropped()
    {
        await using var studio = new FaderStudio();
        var (service, simulator, _, _) = await CreateAsync(studio);
        simulator.Regie = new(1, Order, true, []);
        await service.SynchronizeAsync(default);

        simulator.SeenResult = OnAirDeskSeenResult.Retry;
        service.Acknowledge();
        simulator.Regie = new(1, Order with { Id = "m2" }, true, []);
        await service.SynchronizeAsync(default);

        Assert.False(service.Current.SeenPending);
        Assert.Equal("m2", service.Current.Message?.Id);
    }

    [Fact]
    public async Task OlderServerIsAskedAgainOnlyAfterAMinute()
    {
        await using var studio = new FaderStudio();
        var (service, simulator, clock, _) = await CreateAsync(studio);
        simulator.Regie = null;
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskRegieStatus.Unsupported, service.Current.Status);

        simulator.Regie = new(1, null, true, []);
        clock.Advance(59);
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskRegieStatus.Unsupported, service.Current.Status);

        clock.Advance(1);
        await service.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskRegieStatus.Connected, service.Current.Status);
    }

    private static async Task<(OnAirDeskRegieSync, OnAirDeskSimulator, ManualTime, IntegrationPreferences)> CreateAsync(
        FaderStudio studio, bool enabled = true)
    {
        await studio.StartAsync();
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(false, enabled, "https://192.168.1.12", "test-token", default));
        var simulator = new OnAirDeskSimulator();
        var clock = new ManualTime();
        return (new OnAirDeskRegieSync(preferences, clock, NullLogger<OnAirDeskRegieSync>.Instance, simulator), simulator,
            clock, preferences);
    }
}
