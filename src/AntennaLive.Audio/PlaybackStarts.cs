namespace AntennaLive.Audio;

/// <param name="Rehearsal">Parti pendant une répétition (CON-26) : jamais journalisé.</param>
public readonly record struct PlaybackStart(PlayerId Player, PlaybackDisplay Display, DateTimeOffset At, long? RundownId,
    bool Rehearsal = false);

// One render producer and one background consumer. A full buffer never stalls the renderer.
public sealed class PlaybackStarts
{
    private readonly PlaybackStart[] entries = new PlaybackStart[4096];
    private int read;
    private int write;
    private long dropped;
    private volatile bool rehearsal;

    /// <summary>
    /// Mode répétition (CON-26, ADR-66) : chaque départ est marqué au moment de la trame, dans le rendu, par une simple lecture
    /// volatile. Le consommateur du journal écarte les départs marqués. À lever seulement quand plus aucun lecteur ne joue.
    /// </summary>
    public bool Rehearsal
    {
        get => rehearsal;
        set => rehearsal = value;
    }

    public long Dropped => Interlocked.Read(ref dropped);

    internal void Record(PlaybackStart start)
    {
        int next = (write + 1) % entries.Length;
        if (next == Volatile.Read(ref read))
        {
            Interlocked.Increment(ref dropped);
            return;
        }

        entries[write] = rehearsal ? start with { Rehearsal = true } : start;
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
