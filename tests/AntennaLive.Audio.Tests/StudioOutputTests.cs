using NAudio.Wave;
using Xunit;
using FakeDevice = AntennaLive.Audio.Tests.WasapiOutputTests.FakeDevice;

namespace AntennaLive.Audio.Tests;

public sealed class StudioOutputTests
{
    [Fact]
    public void NeverSelectsAnUnrelatedAsioDevice()
    {
        Assert.Null(XUsbDriver.FindDriver(["ASIO4ALL", "USB Audio"]));
        Assert.Equal("BEHRINGER X-USB ASIO Driver",
            XUsbDriver.FindDriver(["Other", "BEHRINGER X-USB ASIO Driver"]));
        Assert.Equal("x-usb", XUsbDriver.FindDriver(["x-usb"]));
    }

    [Fact]
    public async Task ReconnectReleasesFailedDriverAndNeverRunsTwoConsumers()
    {
        await using var players = new StudioPlayers();
        var first = new SimulatedDriver();
        var second = new SimulatedDriver();
        var drivers = new Queue<SimulatedDriver>([first, second]);
        await using (var output = new StudioOutput(players, drivers.Dequeue, () => throw new InvalidOperationException()))
        {
            await Task.WhenAll(output.StartAsync(false, default), output.StartAsync(false, default));
            Assert.Equal(OutputMode.XUsb, output.Mode);
            Assert.Same(players, first.Source);
            Assert.Single(drivers);
            first.IsOnline = false;
            Assert.Equal(OutputMode.Offline, output.Mode);
            await output.StartAsync(false, default);
            Assert.True(first.Disposed);
            Assert.Equal(OutputMode.XUsb, output.Mode);
            Assert.Same(players, second.Source);
        }
        Assert.True(second.Disposed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(32)]
    public async Task MissingReducedOrFailingDriverFallsBackToDeckAOnly(int channels)
    {
        await using var players = new StudioPlayers();
        var driver = new SimulatedDriver { OutputChannels = channels, Fail = true };
        var device = new FakeDevice();
        await using var output = new StudioOutput(players,
            () => channels == 0 ? throw new IOException() : driver,
            () => new WasapiOutput(players[PlayerId.DeckA], () => device));
        await output.StartAsync(false, default);
        Assert.Equal(channels != 0, driver.Disposed);
        Assert.Equal(channels == 32, driver.Source != null);
        Assert.Equal(OutputMode.Wasapi, output.Mode);
        Assert.Same(players[PlayerId.DeckA], device.Provider);
        device.Stop();
        Assert.Equal(OutputMode.Offline, output.Mode);
        await output.StopAsync(default);
        Assert.True(device.Disposed);
    }

    [Fact]
    public async Task ExplicitWasapiCanBeStoppedBeforeRetryingAsio()
    {
        await using var players = new StudioPlayers();
        var device = new FakeDevice();
        var driver = new SimulatedDriver();
        await using var output = new StudioOutput(players, () => driver,
            () => new WasapiOutput(players[PlayerId.DeckA], () => device));
        await output.StartAsync(true, default);
        Assert.Equal(OutputMode.Wasapi, output.Mode);
        Assert.Null(driver.Source);
        await output.StopAsync(default);
        Assert.True(device.Disposed);
        await output.StartAsync(false, default);
        Assert.Equal(OutputMode.XUsb, output.Mode);
    }

    [Fact]
    public async Task CancellationWhileOpeningReleasesDriverWithoutStartingFallback()
    {
        using var cancellation = new CancellationTokenSource();
        await using var players = new StudioPlayers();
        var driver = new SimulatedDriver();
        await using var output = new StudioOutput(players, () =>
        {
            cancellation.Cancel();
            return driver;
        }, () => throw new InvalidOperationException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => output.StartAsync(false, cancellation.Token));
        Assert.True(driver.Disposed);
        Assert.Null(driver.Source);
        Assert.Equal(OutputMode.Offline, output.Mode);
    }

    private sealed class SimulatedDriver : IXUsbDriver
    {
        public int OutputChannels { get; init; } = 32;
        public bool IsOnline { get; set; }
        public bool Fail { get; init; }
        public bool Disposed { get; private set; }
        public IWaveProvider? Source { get; private set; }

        public void Start(IWaveProvider source)
        {
            Source = source;
            if (Fail)
                throw new IOException();
            IsOnline = true;
        }

        public void Dispose()
        {
            Disposed = true;
            IsOnline = false;
        }
    }
}
