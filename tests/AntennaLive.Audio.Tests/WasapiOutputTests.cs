using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class WasapiOutputTests
{
    [Fact]
    public async Task FailedInitializationAndDeviceLossCanBeRetried()
    {
        await using var player = new Player();
        var missing = new FakeDevice { FailInit = true };
        var first = new FakeDevice();
        var replacement = new FakeDevice();
        var devices = new Queue<FakeDevice>([missing, first, replacement]);
        using (var output = new WasapiOutput(player, devices.Dequeue))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => output.StartAsync(CancellationToken.None));
            Assert.True(missing.Disposed);
            Assert.False(output.IsOnline);
            await output.StartAsync(CancellationToken.None);
            await output.StartAsync(CancellationToken.None);
            Assert.Same(player, first.Provider);
            Assert.True(output.IsOnline);
            Assert.Equal(PlaybackState.Playing, first.PlaybackState);
            first.Stop();
            Assert.False(output.IsOnline);
            await output.StartAsync(CancellationToken.None);
            Assert.True(first.Disposed);
            Assert.True(output.IsOnline);
            Assert.Same(player, replacement.Provider);
        }
        Assert.True(replacement.Disposed);
    }

    [Fact]
    public async Task OutputSuppliesFullSilentBlocksBeforeFirstLoad()
    {
        await using var player = new Player();
        using var output = new WasapiOutput(player, () => new FakeDevice());
        await output.StartAsync(CancellationToken.None);
        Assert.True(output.IsOnline);
        Assert.Equal(PlayerState.Empty, player.Snapshot.State);
    }

    internal sealed class FakeDevice : IWavePlayer, IWaveLatency
    {
        public bool FailInit { get; init; }

        /// <summary>Latence annoncée par la carte simulée ; zéro = non communiquée (AUD-15).</summary>
        public TimeSpan Latency { get; init; }
        public TimeSpan AverageLatency => Latency;
        public TimeSpan CurrentLatency => Latency;
        public bool Disposed { get; private set; }
        public IWaveProvider? Provider { get; private set; }
        public PlaybackState PlaybackState { get; private set; }
        public WaveFormat OutputWaveFormat => Provider!.WaveFormat;
        public float Volume { get; set; }
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            if (FailInit)
                throw new InvalidOperationException();
            Provider = waveProvider;
        }

        public void Play()
        {
            PlaybackState = PlaybackState.Playing;
            var block = new byte[3840];
            Array.Fill(block, (byte)255);
            Assert.Equal(block.Length, Provider!.Read(block));
            Assert.All(block, sample => Assert.Equal(0, sample));
        }

        public void Pause() => PlaybackState = PlaybackState.Paused;

        public void Stop()
        {
            PlaybackState = PlaybackState.Stopped;
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(new IOException()));
        }

        public void Dispose() => Disposed = true;
    }
}
