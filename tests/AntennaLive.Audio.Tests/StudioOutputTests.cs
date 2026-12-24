using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;
using FakeDevice = AntennaLive.Audio.Tests.WasapiOutputTests.FakeDevice;

namespace AntennaLive.Audio.Tests;

[Collection(nameof(RenderProbe))]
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
        await using (var output = new StudioOutput(players, drivers.Dequeue, new FakeAudioDevices()))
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

    [Fact]
    public async Task XUsbMonitorsOnlyTheSelectedInputPairAndDisarmsOnLoss()
    {
        await using var players = new StudioPlayers();
        var driver = new SimulatedDriver { InputChannels = 32 };
        await using var output = new StudioOutput(players, () => driver, new FakeAudioDevices());
        output.ConfigureSilence(new(Enabled: true, UsbPair: 31));
        await output.StartAsync(false, default);

        Assert.Equal(31, driver.FirstInput);
        players.ObserveXUsbProgram(1, [.5f], [.5f]);
        Assert.Equal(ProgramSilence.Unavailable, output.ReadSilence());
        players.ObserveXUsbProgram(31, [.5f], [0]);
        Assert.Equal(ProgramSilence.Monitoring, output.ReadSilence());

        output.ConfigureSilence(new(Enabled: true, UsbPair: 29));
        players.ObserveXUsbProgram(31, [.5f], [0]);
        Assert.Equal(ProgramSilence.Unavailable, output.ReadSilence());
        output.ConfigureSilence(new(Enabled: true, UsbPair: 31));
        players.ObserveXUsbProgram(31, [.5f], [0]);
        driver.IsOnline = false;
        Assert.Equal(ProgramSilence.Unavailable, output.ReadSilence());
    }

    [Fact]
    public async Task FailedCaptureKeepsAsioPlaybackAvailable()
    {
        await using var players = new StudioPlayers();
        var duplex = new SimulatedDriver { InputChannels = 32, FailDuplex = true };
        var playback = new SimulatedDriver();
        var drivers = new Queue<SimulatedDriver>([duplex, playback]);
        await using var output = new StudioOutput(players, drivers.Dequeue, new FakeAudioDevices());
        output.ConfigureSilence(new(Enabled: true));

        await output.StartAsync(false, default);

        Assert.True(duplex.Disposed);
        Assert.Same(players, playback.Source);
        Assert.Equal(OutputMode.XUsb, output.Mode);
        Assert.Equal(ProgramSilence.Unavailable, output.ReadSilence());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(16)]
    [InlineData(32)]
    public async Task MissingReducedOrFailingDriverFallsBackToTheInternalMix(int channels)
    {
        await using var players = new StudioPlayers();
        var driver = new SimulatedDriver { OutputChannels = channels, Fail = true };
        var device = new FakeDevice();
        await using var output = new StudioOutput(players,
            () => channels == 0 ? throw new IOException() : driver,
            new FakeAudioDevices(("program", device)));
        await output.StartAsync(false, default);
        Assert.Equal(channels != 0, driver.Disposed);
        Assert.Equal(channels == 32, driver.Source != null);
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Same(players.MixProgram, device.Provider);
        Assert.True(output.IsFallback);
        Assert.True(output.IsAudible(PlayerId.Cartridge8));
        Assert.False(output.IsAudible(PlayerId.Preview));
        device.Stop();
        Assert.Equal(OutputMode.Offline, output.Mode);
        await output.StopAsync(default);
        Assert.True(device.Disposed);
    }

    [Fact]
    public async Task ExplicitMixIsNotAFallbackAndCanBeStoppedBeforeRetryingAsio()
    {
        await using var players = new StudioPlayers();
        var device = new FakeDevice();
        var driver = new SimulatedDriver();
        await using var output = new StudioOutput(players, () => driver,
            new FakeAudioDevices(("program", device)));
        await output.StartAsync(true, default);
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Null(driver.Source);
        Assert.False(output.IsFallback);
        await output.StopAsync(default);
        Assert.True(device.Disposed);
        await output.StartAsync(false, default);
        Assert.Equal(OutputMode.XUsb, output.Mode);
        Assert.False(output.IsFallback);
        Assert.True(output.IsAudible(PlayerId.Preview));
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
        }, new FakeAudioDevices());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => output.StartAsync(false, cancellation.Token));
        Assert.True(driver.Disposed);
        Assert.Null(driver.Source);
        Assert.Equal(OutputMode.Offline, output.Mode);
    }

    [Theory]
    [InlineData(false, 0.25f)]
    [InlineData(true, 0.75f)]
    public async Task ExcerptUsesOnlyPreviewPairAndStartsAtRequestedEnd(bool fromEnd, float expected)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "preview.wav");
            using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
            {
                var samples = new float[48000 * 2];
                for (int second = 0; second < 12; second++)
                {
                    Array.Fill(samples, second < 2 ? 0.25f : 0.75f);
                    writer.WriteSamples(samples, 0, samples.Length);
                }
            }

            await using var players = new StudioPlayers();
            var driver = new SimulatedDriver();
            await using var output = new StudioOutput(players, () => driver, new FakeAudioDevices());
            await output.StartAsync(false, default);
            await players[PlayerId.DeckA].LoadAsync(path, default);
            Assert.True(players[PlayerId.DeckA].TryPlay());
            await output.PreviewAsync(path, fromEnd, default);
            var frame = new float[32];
            players.Read(MemoryMarshal.AsBytes(frame.AsSpan()));
            Assert.Equal(0.25f, frame[0]);
            Assert.Equal(0.25f, frame[1]);
            Assert.All(frame[2..30], sample => Assert.Equal(0, sample));
            Assert.Equal(expected, frame[30]);
            Assert.Equal(expected, frame[31]);
            Assert.Equal(TimeSpan.FromSeconds(10), players[PlayerId.Preview].Snapshot.Duration);
            Assert.Equal(1, players[PlayerId.Preview].Snapshot.Frames);

            if (!fromEnd)
            {
                var preview = players[PlayerId.Preview];
                var block = new float[4096 * 2];
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (preview.Snapshot.State != PlayerState.Played)
                {
                    if (preview.Snapshot.Frames > 10 * Player.SampleRate)
                        Assert.Fail("Preview played beyond the excerpt.");
                    timeout.Token.ThrowIfCancellationRequested();
                    preview.Read(MemoryMarshal.AsBytes(block.AsSpan()));
                    await Task.Delay(1, timeout.Token);
                }

                Assert.Equal(10 * Player.SampleRate, preview.Snapshot.Frames);
                Assert.All(block, sample => Assert.True(sample is 0 or 0.75f));
            }

            await output.StopPreviewAsync();
            players.Read(MemoryMarshal.AsBytes(frame.AsSpan()));
            Assert.Equal(0.25f, frame[0]);
            Assert.Equal(0.25f, frame[1]);
            Assert.All(frame[2..], sample => Assert.Equal(0, sample));
            Assert.Equal(2, players[PlayerId.DeckA].Snapshot.Frames);
            Assert.Equal(PlayerState.Empty, players[PlayerId.Preview].Snapshot.State);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task IntroPreviewWithoutMarkerDoesNotReplaceCurrentPreview()
    {
        await using var players = new StudioPlayers();
        await using var output = new StudioOutput(players, () => new SimulatedDriver(), new FakeAudioDevices());
        await output.StartAsync(false, default);
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = WritePreviewTrack(directory);
            await output.PreviewAsync(path, default, PreviewPoint.Start, default);
            var preview = players[PlayerId.Preview];
            var frame = new float[2];
            preview.Read(MemoryMarshal.AsBytes(frame.AsSpan()));

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                output.PreviewAsync(path, default, PreviewPoint.IntroEnd, default));
            preview.Read(MemoryMarshal.AsBytes(frame.AsSpan()));
            Assert.Equal(2, preview.Snapshot.Frames);
            Assert.Equal(1f / 16, frame[0]);
        }
        finally
        {
            await output.StopPreviewAsync();
            directory.Delete(true);
        }
    }

    [Theory]
    [InlineData(PreviewPoint.Start, 2, 14, 2, 10)]
    [InlineData(PreviewPoint.End, 2, 14, 4, 10)]
    [InlineData(PreviewPoint.End, 8, 14, 8, 6)]
    [InlineData(PreviewPoint.IntroEnd, 2, 14, 3, 10)]
    [InlineData(PreviewPoint.IntroEnd, 2, 12, 3, 9)]
    [InlineData(PreviewPoint.Full, 2, 14, 2, 12)]
    public async Task MarkedPreviewUsesItsOwnPairAndPlaysOnlyTheRequestedWindow(PreviewPoint point,
        int cueIn, int cueOut, int firstSecond, int length)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = WritePreviewTrack(directory);
            await using var players = new StudioPlayers();
            await using var output = new StudioOutput(players, () => new SimulatedDriver(), new FakeAudioDevices());
            await output.StartAsync(false, default);
            await players[PlayerId.DeckA].LoadAsync(path, default);
            Assert.True(players[PlayerId.DeckA].TryPlay());
            var introEnd = point == PreviewPoint.IntroEnd ? TimeSpan.FromSeconds(3) : (TimeSpan?)null;
            var markers = new PlaybackMarkers(TimeSpan.FromSeconds(cueIn), introEnd, CueOut: TimeSpan.FromSeconds(cueOut));

            await output.PreviewAsync(path, markers, point, default);
            var block = new float[32];
            players.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            Assert.Equal((firstSecond + 1f) / 16, block[30]);
            Assert.Equal(block[30], block[31]);
            Assert.All(block[2..30], sample => Assert.Equal(0, sample));
            Assert.Equal(1f / 16, block[0]);
            Assert.Equal(block[0], block[1]);
            players.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            Assert.Equal(2, players[PlayerId.DeckA].Snapshot.Frames);

            var preview = players[PlayerId.Preview];
            Assert.Equal(TimeSpan.FromSeconds(length), preview.Snapshot.Duration);
            var stereo = new float[4096 * 2];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (preview.Snapshot.State != PlayerState.Played)
            {
                timeout.Token.ThrowIfCancellationRequested();
                long before = preview.Snapshot.Frames;
                preview.Read(MemoryMarshal.AsBytes(stereo.AsSpan()));
                long after = preview.Snapshot.Frames;
                if (before == after && preview.Snapshot.State != PlayerState.Played)
                {
                    await Task.Delay(1, timeout.Token);
                    continue;
                }
                for (int i = 0; i < (after - before) * 2; i++)
                    Assert.Equal((firstSecond + (before + i / 2) / Player.SampleRate + 1f) / 16, stereo[i]);
                Assert.InRange(after, 2, length * Player.SampleRate);
            }
            Assert.Equal(length * Player.SampleRate, preview.Snapshot.Frames);
        }
        finally { directory.Delete(true); }
    }

    private static string WritePreviewTrack(DirectoryInfo directory)
    {
        string path = Path.Combine(directory.FullName, "markers.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        var samples = new float[Player.SampleRate * 2];
        for (int second = 0; second < 16; second++)
        {
            Array.Fill(samples, (second + 1f) / 16);
            writer.WriteSamples(samples, 0, samples.Length);
        }
        return path;
    }

    [Fact]
    public async Task PreviewCannotPlayOnTheInternalMixWithoutHeadphones()
    {
        await using var players = new StudioPlayers();
        var device = new FakeDevice();
        await using var output = new StudioOutput(players, () => throw new InvalidOperationException(),
            new FakeAudioDevices(("program", device)));
        await output.StartAsync(true, default);

        await Assert.ThrowsAsync<InvalidOperationException>(() => output.PreviewAsync("unused.wav", false, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            output.PreviewAsync("unused.wav", default, PreviewPoint.Full, default));
        Assert.Same(players.MixProgram, device.Provider);
        Assert.Equal(PlayerState.Empty, players[PlayerId.Preview].Snapshot.State);
    }

    [Theory]
    [InlineData(false, 28)]
    [InlineData(true, 29)]
    public async Task OutputTestRendersOneSecondOnOnlyTheRoutedChannel(bool right, int channel)
    {
        await using var players = new StudioPlayers();
        var routes = RoutingMatrix.Default.ToArray();
        routes[0] = 29;
        players.Routing = new RoutingMatrix(routes);
        var driver = new SimulatedDriver();
        await using var output = new StudioOutput(players, () => driver, new FakeAudioDevices());
        Assert.False(output.TryStartOutputTest(players.Routing, PlayerId.DeckA, right));
        await output.StartAsync(false, default);
        Assert.False(output.TryStartOutputTest(RoutingMatrix.Default, PlayerId.DeckA, right));

        const int stride = RoutingMatrix.ChannelCount;
        var samples = new float[(Player.SampleRate + 128) * stride];
        var warmUp = new float[128 * stride];
        long allocations = await RenderProbe.MeasureAsync(
            () =>
            {
                Assert.True(output.TryStartOutputTest(players.Routing, PlayerId.DeckA, right));
                driver.Source!.Read(MemoryMarshal.AsBytes(warmUp.AsSpan()));
                output.StopOutputTest();
                Assert.True(output.TryStartOutputTest(players.Routing, PlayerId.DeckA, right));
            },
            () => driver.Source!.Read(MemoryMarshal.AsBytes(samples.AsSpan())));

        Assert.Equal(0, allocations);
        for (int frame = 0; frame < samples.Length / stride; frame++)
        {
            for (int side = 0; side < stride; side++)
                if (side != channel || frame >= Player.SampleRate)
                    Assert.Equal(0f, samples[frame * stride + side]);
        }
        Assert.Equal(0.063095734f, samples[252 * stride + channel], precision: 7);
        Assert.NotEqual(0f, samples[(Player.SampleRate - 2) * stride + channel]);
        Assert.True(output.TryStartOutputTest(players.Routing, PlayerId.DeckA, right));
        output.StopOutputTest();
        driver.Source!.Read(MemoryMarshal.AsBytes(warmUp.AsSpan()));
        Assert.All(warmUp, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public async Task ConsoleLatencyIsTheDriverFigurePlusTheLimiterDelay()
    {
        await using var players = new StudioPlayers();
        var driver = new SimulatedDriver { OutputLatencyFrames = 528 };
        await using var output = new StudioOutput(players, () => driver, new FakeAudioDevices());
        Assert.Null(output.ProgramLatency);
        await output.StartAsync(false, default);
        Assert.Equal(new OutputLatency(TimeSpan.FromMilliseconds(11), TimeSpan.Zero), output.ProgramLatency);

        output.ConfigureLimiter(new LimiterSettings(Enabled: false));
        Assert.Equal(TimeSpan.FromMilliseconds(12), output.ProgramLatency?.Total); // Coupé, il retarde encore.
        Assert.Null(output.HeadphoneLatency);
        await output.StopAsync(default);
        Assert.Null(output.ProgramLatency);
    }

    [Fact]
    public async Task AnUnreportedLatencyStaysUnknownInsteadOfBeingGuessed()
    {
        await using var players = new StudioPlayers();
        players.ConfigureLimiter(new LimiterSettings());
        await using (var output = new StudioOutput(players, () => new SimulatedDriver(), new FakeAudioDevices()))
        {
            await output.StartAsync(false, default);
            Assert.Equal(new OutputLatency(null, TimeSpan.FromMilliseconds(1)), output.ProgramLatency);
            Assert.Null(output.ProgramLatency?.Total);
        }
        await using (var output = new StudioOutput(players, () => throw new IOException(), new FakeAudioDevices(("p", new FakeDevice()))))
        {
            await output.StartAsync(true, default);
            Assert.Equal(OutputMode.Mix, output.Mode);
            Assert.Null(output.ProgramLatency?.Total);
        }
    }

    [Fact]
    public async Task MixLatencyComesFromEachOpenedDevice()
    {
        await using var players = new StudioPlayers();
        players.ConfigureLimiter(new LimiterSettings());
        var devices = new FakeAudioDevices(
            ("p", new FakeDevice { Latency = TimeSpan.FromMilliseconds(20) }),
            ("h", new FakeDevice { Latency = TimeSpan.FromMilliseconds(30) }));
        await using var output = new StudioOutput(players, () => throw new IOException(), devices);
        await output.SelectDevicesAsync(new MixDevices(Headphones: FakeAudioDevices.Describe("h")), default);
        await output.StartAsync(true, default);
        Assert.Equal(TimeSpan.FromMilliseconds(21), output.ProgramLatency?.Total);
        Assert.Equal(new OutputLatency(TimeSpan.FromMilliseconds(30), TimeSpan.Zero), output.HeadphoneLatency);
    }

    private sealed class SimulatedDriver : IXUsbDriver
    {
        public int OutputChannels { get; init; } = 32;
        public int InputChannels { get; init; }
        public int? FirstInput { get; private set; }
        public int? OutputLatencyFrames { get; init; }
        public bool FailDuplex { get; init; }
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

        public void StartDuplex(StudioPlayers players, int firstInput)
        {
            FirstInput = firstInput;
            if (FailDuplex)
                throw new IOException();
            Start(players);
        }

        public void Dispose()
        {
            Disposed = true;
            IsOnline = false;
        }
    }
}
