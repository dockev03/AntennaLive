using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

internal interface IXUsbDriver : IDisposable
{
    int OutputChannels { get; }
    int InputChannels { get; }
    bool IsOnline { get; }

    /// <summary>Latence de sortie annoncée par le pilote, en trames ; nul si elle n'est pas communiquée (AUD-15).</summary>
    int? OutputLatencyFrames { get; }
    void Start(IWaveProvider source);
    void StartDuplex(StudioPlayers players, int firstInput);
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
    public int InputChannels => device.Capabilities.NbInputChannels;
    public bool IsOnline => !lost && device.State == AsioDeviceState.Running;

    // La norme ASIO demande d'y inclure le tampon. Une valeur nulle ou négative vient d'un pilote qui ne la donne pas.
    public int? OutputLatencyFrames => device.OutputLatencySamples is var frames and > 0 ? frames : null;

    public void Start(IWaveProvider source)
    {
        // InitPlayback validates 48 kHz and maps the 32 interleaved channels
        // in order. NAudio allocates its conversion buffer before Start.
        device.InitPlayback(new AsioPlaybackOptions { Source = source });
        device.Start();
    }

    public void StartDuplex(StudioPlayers players, int firstInput)
    {
        const int channels = RoutingMatrix.ChannelCount;
        int frames = device.Capabilities.BufferPreferredSize;
        float[] interleaved = new float[checked(frames * channels)];
        device.InitDuplex(new AsioDuplexOptions
        {
            InputChannels = [firstInput - 1, firstInput],
            OutputChannels = Enumerable.Range(0, channels).ToArray(),
            SampleRate = Player.SampleRate,
            BufferSize = frames,
            Processor = Process
        });
        device.Start();

        void Process(in AsioProcessBuffers buffers)
        {
            var samples = interleaved.AsSpan(0, buffers.Frames * channels);
            players.Read(MemoryMarshal.AsBytes(samples));
            for (int channel = 0; channel < channels; channel++)
            {
                var destination = buffers.GetOutput(channel);
                for (int frame = 0, index = channel; frame < destination.Length; frame++, index += channels)
                    destination[frame] = samples[index];
            }
            if (buffers.InputChannelCount == 2 && buffers.SampleRate == Player.SampleRate)
                players.ObserveXUsbProgram(firstInput, buffers.GetInput(0), buffers.GetInput(1));
        }
    }

    private void OnLost(object? sender, EventArgs args) => lost = true;

    public void Dispose()
    {
        device.Stopped -= OnLost;
        device.DriverResetRequest -= OnLost;
        device.Dispose();
    }
}
