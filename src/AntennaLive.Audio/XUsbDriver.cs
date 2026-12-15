using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

internal interface IXUsbDriver : IDisposable
{
    int OutputChannels { get; }
    bool IsOnline { get; }
    void Start(IWaveProvider source);
}

[SupportedOSPlatform("windows")]
internal sealed class XUsbDriver : IXUsbDriver
{
    private readonly AsioDevice device;
    private volatile bool lost;

    public XUsbDriver()
    {
        string name = FindDriver(AsioDevice.GetDriverNames())
            ?? throw new InvalidOperationException("X-USB ASIO driver unavailable.");
        device = AsioDevice.Open(name);
        device.Stopped += OnLost;
        device.DriverResetRequest += OnLost;
    }

    internal static string? FindDriver(IEnumerable<string> names) =>
        names.FirstOrDefault(name => name.Contains("X-USB", StringComparison.OrdinalIgnoreCase));

    public int OutputChannels => device.Capabilities.NbOutputChannels;
    public bool IsOnline => !lost && device.State == AsioDeviceState.Running;

    public void Start(IWaveProvider source)
    {
        // InitPlayback validates 48 kHz and maps the 32 interleaved channels
        // in order. NAudio allocates its conversion buffer before Start.
        device.InitPlayback(new AsioPlaybackOptions { Source = source });
        device.Start();
    }

    private void OnLost(object? sender, EventArgs args) => lost = true;

    public void Dispose()
    {
        device.Stopped -= OnLost;
        device.DriverResetRequest -= OnLost;
        device.Dispose();
    }
}
