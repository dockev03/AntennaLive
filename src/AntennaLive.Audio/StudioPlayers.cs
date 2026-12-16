using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

public sealed class StudioPlayers : IWaveProvider, IAsyncDisposable
{
    private readonly Player[] players = Enumerable.Range(0, RoutingMatrix.PlayerCount).Select(_ => new Player()).ToArray();
    private readonly float[] scratch = new float[4096 * 2];
    private RoutingMatrix routing = RoutingMatrix.Default;
    private readonly RundownPlayback rundown;
    internal IWaveProvider FallbackProgram { get; }

    public StudioPlayers()
    {
        rundown = new RundownPlayback(players);
        FallbackProgram = new StereoProgram(this);
    }

    public Player this[PlayerId id] => players[(int)id];

    public async Task<RundownAudio> PrepareRundownAsync(PlayerId deck, MediaItem media, PlaybackDisplay display,
        CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)deck, (uint)PlayerId.DeckB);
        var track = await this[deck].PrepareRundownAsync(media, display, token).ConfigureAwait(false);
        return new RundownAudio(deck, track);
    }

    public void SetRundownLaunch(RundownLaunch? launch) => rundown.Publish(launch);

    /// <summary>
    /// Départ au fader (X32-02), depuis n'importe quel thread sauf celui du rendu. Le départ préparé par
    /// <see cref="SetRundownLaunch"/> reste en place. Un départ impossible au prochain bloc est abandonné, jamais différé.
    /// </summary>
    public void StartRundownNow(RundownLaunch launch) => rundown.PublishImmediate(launch);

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
        foreach (var player in players)
            player.ApplyCommands();
        rundown.StartImmediate(stereoOnly: false);
        var launch = rundown.Request;
        while (output.Length >= stride)
        {
            int frames = Math.Min(output.Length / stride, scratch.Length / 2);
            frames = rundown.LimitFrames(ref launch, frames, stereoOnly: false);
            var stereo = scratch.AsSpan(0, frames * 2);
            for (int i = 0; i < players.Length; i++)
            {
                players[i].Render(MemoryMarshal.AsBytes(stereo));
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

    private sealed class StereoProgram(StudioPlayers studio) : IWaveProvider
    {
        public WaveFormat WaveFormat => studio[PlayerId.DeckA].WaveFormat;

        public int Read(Span<byte> buffer)
        {
            var player = studio[PlayerId.DeckA];
            player.ApplyCommands();
            studio.rundown.StartImmediate(stereoOnly: true);
            var launch = studio.rundown.Request;
            var output = buffer;
            int align = WaveFormat.BlockAlign;
            while (output.Length >= align)
            {
                int frames = studio.rundown.LimitFrames(ref launch, output.Length / align, stereoOnly: true);
                int bytes = frames * align;
                player.Render(output[..bytes]);
                output = output[bytes..];
            }
            output.Clear();
            return buffer.Length;
        }
    }

    // Only after the device has drained its callbacks. Drain pending Play commands
    // before pausing so even a previously full queue cannot resume on a new device.
    internal void PauseAll()
    {
        SetRundownLaunch(null);
        rundown.PublishImmediate(null);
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
