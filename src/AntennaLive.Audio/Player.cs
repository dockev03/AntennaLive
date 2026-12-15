using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AntennaLive.Audio;

public enum PlayerState { Empty, Loaded, Playing, Paused, Ending, Played }

public readonly record struct PlayerSnapshot(PlayerState State, long Frames, TimeSpan Duration,
    long Underruns, bool DecodeFailed)
{
    public TimeSpan Position => TimeSpan.FromSeconds((double)Frames / Player.SampleRate);
}

public sealed class Player : IWaveProvider, IAsyncDisposable
{
    public const int SampleRate = 48_000;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

    private readonly EngineCommandQueue commands = new();
    private readonly Lock control = new();
    private DecodedTrack? requestedTrack;
    private bool disposed;

    // Render-thread ownership starts here. Only the snapshot crosses back.
    private DecodedTrack? track;
    private PlayerState state;
    private long frames;
    private long underruns;
    private int version;
    private PlayerSnapshot snapshot;

    public PlayerSnapshot Snapshot
    {
        get
        {
            while (true)
            {
                int before = Volatile.Read(ref version);
                var value = snapshot;
                Thread.MemoryBarrier();
                if ((before & 1) == 0 && before == Volatile.Read(ref version))
                    return value;
            }
        }
    }

    public async Task LoadAsync(string path, CancellationToken cancellationToken)
    {
        var next = await DecodedTrack.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ReplaceAsync(next).ConfigureAwait(false);
        }
        catch
        {
            await next.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public ValueTask UnloadAsync() => ReplaceAsync(null);

    private ValueTask ReplaceAsync(DecodedTrack? next)
    {
        DecodedTrack? previous;
        lock (control)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var kind = next == null ? CommandKind.Unload : CommandKind.Load;
            if (!commands.TryEnqueue(new EngineCommand(kind, next)))
                throw new InvalidOperationException("Audio command queue full.");
            previous = requestedTrack;
            requestedTrack = next;
        }
        return previous?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    public bool TryPlay() => Send(CommandKind.Play);
    public bool TryPause() => Send(CommandKind.Pause);
    public bool TryStop() => Send(CommandKind.Stop);

    private bool Send(CommandKind kind)
    {
        lock (control)
            return !disposed && commands.TryEnqueue(new EngineCommand(kind));
    }

    // WASAPI calls this on its dedicated thread. Always return a full block,
    // including silence while paused, starved or between tracks.
    public int Read(Span<byte> buffer)
    {
        for (int pending = commands.Pending; pending > 0; pending--)
            Apply(commands.Dequeue());

        int bytes = 0;
        bool failed = track?.Failed == true;
        if (failed)
            state = PlayerState.Empty;
        else if (state is PlayerState.Playing or PlayerState.Ending && track?.Buffer is { } pcm)
        {
            int aligned = buffer.Length - buffer.Length % WaveFormat.BlockAlign;
            int samples = pcm.Read(MemoryMarshal.Cast<byte, float>(buffer[..aligned]));
            frames += samples / 2;
            bytes = samples * sizeof(float);
            if (pcm.Drained)
                state = PlayerState.Played;
            else if (pcm.Complete)
                state = PlayerState.Ending;
            else if (bytes < aligned)
                underruns++;
        }

        buffer[bytes..].Clear();
        Interlocked.Increment(ref version);
        snapshot = new(state, frames, track?.Duration ?? TimeSpan.Zero, underruns, failed);
        Volatile.Write(ref version, unchecked(version + 1));
        return buffer.Length;
    }

    private void Apply(EngineCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.Load:
            case CommandKind.Unload:
                track = command.Track;
                state = track == null ? PlayerState.Empty : PlayerState.Loaded;
                frames = underruns = 0;
                break;
            case CommandKind.Play when track != null:
                if (state == PlayerState.Played)
                    Reset();
                state = PlayerState.Playing;
                break;
            case CommandKind.Pause when state is PlayerState.Playing or PlayerState.Ending:
                state = PlayerState.Paused;
                break;
            case CommandKind.Stop when track != null:
                Reset();
                state = PlayerState.Loaded;
                break;
        }
    }

    private void Reset()
    {
        if (frames > 0)
            track?.Rewind();
        frames = 0;
    }

    public ValueTask DisposeAsync()
    {
        DecodedTrack? previous;
        lock (control)
        {
            disposed = true;
            previous = requestedTrack;
            requestedTrack = null;
        }
        return previous?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
