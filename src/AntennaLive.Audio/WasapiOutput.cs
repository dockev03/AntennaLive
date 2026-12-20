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

    internal WasapiOutput(IWaveProvider player, Func<IWavePlayer> createDevice)
    {
        this.player = player;
        this.createDevice = createDevice;
    }

    public bool IsOnline => Volatile.Read(ref active) != null;

    /// <summary>Latence négociée avec le moteur audio de Windows à l'ouverture ; nulle si inconnue (AUD-15).</summary>
    public TimeSpan? Latency { get; private set; }

    /// <summary>La carte s'est arrêtée d'elle-même. Levé sur le thread de rendu : ne pas fermer la sortie depuis ce rappel.</summary>
    internal event Action<WasapiOutput>? Lost;

    // Device activation must not capture the WPF synchronization context.
    // NAudio owns the dedicated event-driven MMCSS thread that calls Player.Read.
    public Task StartAsync(CancellationToken cancellationToken) => Task.Run(() => Start(cancellationToken), cancellationToken);

    internal void Start(CancellationToken cancellationToken)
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
                Latency = device is IWaveLatency measured && measured.AverageLatency > TimeSpan.Zero ? measured.AverageLatency : null;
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
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        if (sender is IWavePlayer stopped && Interlocked.CompareExchange(ref active, null, stopped) == stopped)
            Lost?.Invoke(this);
    }

    private void CloseDevice()
    {
        Volatile.Write(ref active, null);
        Latency = null;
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
