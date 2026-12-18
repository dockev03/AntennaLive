namespace AntennaLive.Audio;

public readonly record struct PlaybackStart(PlayerId Player, PlaybackDisplay Display, DateTimeOffset At, long? RundownId);

// One render producer and one background consumer. A full buffer never stalls the renderer.
public sealed class PlaybackStarts
{
    private readonly PlaybackStart[] entries = new PlaybackStart[4096];
    private int read;
    private int write;
    private long dropped;

    public long Dropped => Interlocked.Read(ref dropped);

    internal void Record(PlaybackStart start)
    {
        int next = (write + 1) % entries.Length;
        if (next == Volatile.Read(ref read))
        {
            Interlocked.Increment(ref dropped);
            return;
        }

        entries[write] = start;
        Volatile.Write(ref write, next);
    }

    public bool TryRead(out PlaybackStart start)
    {
        if (read == Volatile.Read(ref write))
        {
            start = default;
            return false;
        }

        start = entries[read];
        entries[read] = default;
        Volatile.Write(ref read, (read + 1) % entries.Length);
        return true;
    }
}
