using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

public enum PlayerState { Empty, Loaded, Playing, Paused, Ending, Played }

public sealed record PlaybackDisplay(string Title, string? Artist = null, string? CategoryColor = null);

public readonly record struct PlayerSnapshot(PlayerState State, long Frames, TimeSpan Duration,
    long Underruns, bool DecodeFailed)
{
    public TimeSpan Position => TimeSpan.FromSeconds((double)Frames / Player.SampleRate);
    public PlaybackDisplay? Display { get; init; }
    public long StartOrder { get; init; }
    public TimeSpan? IntroLength { get; init; }
    public TimeSpan? IntroRemaining => IntroLength is { } length && Position < length ? length - Position : null;
    public TimeSpan Remaining => Position < Duration ? Duration - Position : TimeSpan.Zero;
}

public sealed class Player : IWaveProvider, IAsyncDisposable
{
    public const int SampleRate = 48_000;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

    private readonly EngineCommandQueue commands = new();
    private readonly Lock control = new();
    private readonly List<DecodedTrack> owned = [];
    private DecodedTrack? prepared;
    private FadeSettings defaultFades = FadeSettings.None;
    private bool disposed;

    public FadeSettings DefaultFades
    {
        get => Volatile.Read(ref defaultFades);
        set => Volatile.Write(ref defaultFades, value ?? throw new ArgumentNullException(nameof(value)));
    }

    public bool HasNext
    {
        get { lock (control) return prepared != null; }
    }

    // Render-thread ownership starts here. Only the snapshot crosses back.
    private DecodedTrack? track;
    private readonly Transition transition = new();
    private PlayerState state;
    private long frames;
    private long underruns;
    private int version;
    private PlayerSnapshot snapshot;
    private static long playbackOrder;
    private long startOrder;
    private bool starting;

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

    public Task LoadAsync(string path, CancellationToken cancellationToken, FadeSettings? fades = null,
        PlaybackDisplay? display = null) => OpenAsync(path, false, fades, cancellationToken, display: display);

    public Task PreloadAsync(string path, CancellationToken cancellationToken, FadeSettings? fades = null,
        PlaybackMarkers markers = default, PlaybackDisplay? display = null) =>
        OpenAsync(path, true, fades, cancellationToken, markers, display: display);

    internal Task PlayExcerptAsync(string path, PlaybackMarkers markers, PreviewPoint point,
        Func<bool> canPlay, CancellationToken token) => OpenAsync(path, false, FadeSettings.None, token, markers, point, canPlay);

    private async Task OpenAsync(string path, bool preload, FadeSettings? fades, CancellationToken token,
        PlaybackMarkers markers = default, PreviewPoint? preview = null, Func<bool>? canPlay = null,
        PlaybackDisplay? display = null)
    {
        var next = await DecodedTrack.OpenAsync(path, fades ?? DefaultFades, token, markers, preview, display).ConfigureAwait(false);
        DecodedTrack[] previous;
        try
        {
            lock (control)
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(disposed, this);
                if (canPlay?.Invoke() == false)
                    throw new InvalidOperationException("The selected audio output is no longer active.");
                if (preload)
                {
                    owned.RemoveAll(item => item.Closed);
                    previous = prepared == null ? [] : [prepared];
                    if (prepared != null)
                        owned.Remove(prepared);
                    prepared = next;
                }
                else
                {
                    var kind = preview.HasValue ? CommandKind.PlayExcerpt : CommandKind.Load;
                    if (!commands.TryEnqueue(new EngineCommand(kind, next)))
                        throw new InvalidOperationException("Audio command queue full.");
                    previous = DetachAll();
                }
                owned.Add(next);
            }
        }
        catch
        {
            await next.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        await CloseAsync(previous).ConfigureAwait(false);
    }

    public bool TryStartNext()
    {
        lock (control)
        {
            if (prepared == null || !commands.TryEnqueue(new EngineCommand(CommandKind.StartNext, prepared)))
                return false;
            prepared = null;
            return true;
        }
    }

    public ValueTask UnloadAsync()
    {
        DecodedTrack[] previous;
        lock (control)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!commands.TryEnqueue(new EngineCommand(CommandKind.Unload)))
                throw new InvalidOperationException("Audio command queue full.");
            previous = DetachAll();
        }
        return CloseAsync(previous);
    }

    private DecodedTrack[] DetachAll()
    {
        var previous = owned.ToArray();
        owned.Clear();
        prepared = null;
        return previous;
    }

    private static async ValueTask CloseAsync(DecodedTrack[] tracks)
    {
        foreach (var item in tracks)
            item.Retire();
        foreach (var item in tracks)
            await item.DisposeAsync().ConfigureAwait(false);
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
        {
            transition.Reset();
            state = PlayerState.Empty;
        }
        else if (state is PlayerState.Playing or PlayerState.Ending && track?.Buffer is { } pcm)
        {
            int aligned = buffer.Length - buffer.Length % WaveFormat.BlockAlign;
            var output = MemoryMarshal.Cast<byte, float>(buffer[..aligned]);
            int samples = pcm.Read(output);
            if (starting && samples > 0)
            {
                startOrder = Interlocked.Increment(ref playbackOrder);
                starting = false;
            }
            bool supplied = transition.Apply(track, frames, output[..samples]);
            frames += samples / 2;
            bytes = samples * sizeof(float);
            if (pcm.Drained)
            {
                transition.Reset();
                state = PlayerState.Played;
            }
            else if (pcm.Complete)
                state = PlayerState.Ending;
            if (!supplied || (bytes < aligned && !pcm.Complete))
                underruns++;
        }

        buffer[bytes..].Clear();
        Interlocked.Increment(ref version);
        snapshot = new(state, frames, track?.Duration ?? TimeSpan.Zero, underruns, failed)
        {
            Display = track?.Display,
            IntroLength = track?.IntroLength,
            StartOrder = startOrder
        };
        Volatile.Write(ref version, unchecked(version + 1));
        return buffer.Length;
    }

    private void Apply(EngineCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.PlayExcerpt:
            case CommandKind.Load:
            case CommandKind.Unload:
                transition.Reset();
                track = command.Track;
                state = command.Kind switch
                {
                    CommandKind.PlayExcerpt => PlayerState.Playing,
                    CommandKind.Load => PlayerState.Loaded,
                    _ => PlayerState.Empty
                };
                frames = underruns = 0;
                startOrder = 0;
                starting = command.Kind == CommandKind.PlayExcerpt;
                break;
            case CommandKind.StartNext:
                var next = command.Track!;
                transition.Start(track, frames, next, state is PlayerState.Playing or PlayerState.Ending);
                track = next;
                state = PlayerState.Playing;
                frames = underruns = 0;
                startOrder = 0;
                starting = true;
                break;
            case CommandKind.Play when track != null:
                if (state == PlayerState.Played)
                    Reset();
                if (state is not (PlayerState.Playing or PlayerState.Ending))
                    starting = true;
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
        transition.Reset();
        if (frames > 0)
            track?.Rewind();
        frames = 0;
        startOrder = 0;
        starting = false;
    }

    public ValueTask DisposeAsync()
    {
        DecodedTrack[] previous;
        lock (control)
        {
            disposed = true;
            previous = DetachAll();
        }
        return CloseAsync(previous);
    }
}
