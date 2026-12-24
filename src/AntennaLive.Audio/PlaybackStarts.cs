namespace AntennaLive.Audio;

/// <param name="Rehearsal">Parti pendant une répétition (CON-26) : jamais journalisé.</param>
public readonly record struct PlaybackStart(PlayerId Player, PlaybackDisplay Display, DateTimeOffset At, long? RundownId,
    bool Rehearsal = false)
{
    /// <summary>Numéro unique du passage, repris par sa fin et par <see cref="PlayerSnapshot.Passage"/>.</summary>
    public long Passage { get; init; }
    /// <summary>Parti pendant une prise d'antenne (POR-05).</summary>
    public bool OnAir { get; init; }
}

/// <param name="Heard">Trames réellement sorties : pauses et trous non comptés.</param>
public readonly record struct PlaybackEnd(long Passage, long Heard);

// One render producer and one background consumer. A full buffer never stalls the renderer.
public sealed class PlaybackStarts
{
    private readonly Ring<PlaybackStart> starts = new();
    private readonly Ring<PlaybackEnd> ends = new();
    private volatile bool rehearsal;
    private volatile bool onAir;

    /// <summary>
    /// Mode répétition (CON-26, ADR-66) : chaque départ est marqué au moment de la trame, dans le rendu, par une simple lecture
    /// volatile. Le consommateur du journal écarte les départs marqués. À lever seulement quand plus aucun lecteur ne joue.
    /// </summary>
    public bool Rehearsal
    {
        get => rehearsal;
        set => rehearsal = value;
    }

    /// <summary>Antenne prise (AZC-05) : marquée sur chaque départ dans le rendu, comme la répétition.</summary>
    public bool OnAir
    {
        get => onAir;
        set => onAir = value;
    }

    public long Dropped => starts.Dropped;

    internal void Record(PlaybackStart start) => starts.Write(start with { Rehearsal = rehearsal, OnAir = onAir });

    internal void RecordEnd(PlaybackEnd end) => ends.Write(end);

    public bool TryRead(out PlaybackStart start) => starts.TryRead(out start);

    public bool TryReadEnd(out PlaybackEnd end) => ends.TryRead(out end);

    private sealed class Ring<T> where T : struct
    {
        private readonly T[] entries = new T[4096];
        private int read;
        private int write;
        private long dropped;

        public long Dropped => Interlocked.Read(ref dropped);

        public void Write(T entry)
        {
            int next = (write + 1) % entries.Length;
            if (next == Volatile.Read(ref read))
            {
                Interlocked.Increment(ref dropped);
                return;
            }

            entries[write] = entry;
            Volatile.Write(ref write, next);
        }

        public bool TryRead(out T entry)
        {
            if (read == Volatile.Read(ref write))
            {
                entry = default;
                return false;
            }

            entry = entries[read];
            entries[read] = default;
            Volatile.Write(ref read, (read + 1) % entries.Length);
            return true;
        }
    }
}
