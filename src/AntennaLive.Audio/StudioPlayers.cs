using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AntennaLive.Audio;

public sealed class StudioPlayers : IWaveProvider, IAsyncDisposable
{
    private readonly Player[] players = Enumerable.Range(0, RoutingMatrix.PlayerCount).Select(_ => new Player()).ToArray();
    private readonly float[] scratch = new float[4096 * 2];
    private RoutingMatrix routing = RoutingMatrix.Default;

    public Player this[PlayerId id] => players[(int)id];
    public FadeSettings DefaultFades
    {
        get => players[0].DefaultFades;
        set
        {
            foreach (var player in players)
                player.DefaultFades = value;
        }
    }

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, RoutingMatrix.ChannelCount);

    public RoutingMatrix Routing
    {
        get => Volatile.Read(ref routing);
        set => Volatile.Write(ref routing, value ?? throw new ArgumentNullException(nameof(value)));
    }

    // One consumer, one immutable routing snapshot per driver callback.
    public int Read(Span<byte> buffer)
    {
        const int stride = RoutingMatrix.ChannelCount;
        var routes = Routing;
        buffer.Clear();
        var output = MemoryMarshal.Cast<byte, float>(buffer);
        while (output.Length >= stride)
        {
            int frames = Math.Min(output.Length / stride, scratch.Length / 2);
            var stereo = scratch.AsSpan(0, frames * 2);
            for (int i = 0; i < players.Length; i++)
            {
                players[i].Read(MemoryMarshal.AsBytes(stereo));
                int offset = routes[(PlayerId)i] - 1;
                for (int sample = 0; sample < stereo.Length; sample += 2, offset += stride)
                {
                    output[offset] = stereo[sample];
                    output[offset + 1] = stereo[sample + 1];
                }
            }
            output = output[(frames * stride)..];
        }
        return buffer.Length;
    }

    // Only after the device has drained its callbacks. Drain pending Play commands
    // before pausing so even a previously full queue cannot resume on a new device.
    internal void PauseAll()
    {
        foreach (var player in players)
        {
            player.Read([]);
            player.TryPause();
            player.Read([]);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var player in players)
            await player.DisposeAsync().ConfigureAwait(false);
    }
}
