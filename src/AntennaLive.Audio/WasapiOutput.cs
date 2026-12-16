using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

[SupportedOSPlatform("windows")]
public sealed class WasapiOutput : IDisposable
{
    private readonly IWaveProvider player;
    private readonly Func<IWavePlayer> createDevice;
    private readonly Lock lifecycle = new();
    private IWavePlayer? device;
    private IWavePlayer? active;
    private bool disposed;

    public WasapiOutput(Player player) : this((IWaveProvider)player) { }

    internal WasapiOutput(IWaveProvider player) : this(player, () => new WasapiPlayerBuilder()
        .WithSharedMode()
        .WithEventSync()
        .WithLatency(20)
        .WithMmcssThreadPriority("Pro Audio")
        .Build())
    {
    }

    internal WasapiOutput(IWaveProvider player, Func<IWavePlayer> createDevice)
    {
        this.player = player;
        this.createDevice = createDevice;
    }

    public bool IsOnline => Volatile.Read(ref active) != null;

    // Device activation must not capture the WPF synchronization context.
    // NAudio owns the dedicated event-driven MMCSS thread that calls Player.Read.
    public Task StartAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        lock (lifecycle)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (IsOnline)
                return;

            CloseDevice();
            device = createDevice();
            try
            {
                device.Init(player);
                cancellationToken.ThrowIfCancellationRequested();
                device.PlaybackStopped += OnPlaybackStopped;
                Volatile.Write(ref active, device);
                device.Play();
            }
            catch
            {
                CloseDevice();
                throw;
            }
        }
    }, cancellationToken);

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        if (sender is IWavePlayer stopped)
            Interlocked.CompareExchange(ref active, null, stopped);
    }

    private void CloseDevice()
    {
        Volatile.Write(ref active, null);
        if (device == null)
            return;
        device.PlaybackStopped -= OnPlaybackStopped;
        device.Dispose();
        device = null;
    }

    public void Dispose()
    {
        lock (lifecycle)
        {
            disposed = true;
            CloseDevice();
        }
    }
}
