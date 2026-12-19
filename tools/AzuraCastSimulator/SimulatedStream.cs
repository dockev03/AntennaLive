namespace AntennaLive.Tools.AzuraCast;

/// <summary>
/// Flux public du H24 (AZC-12) : une boucle MP3 envoyée sans fin au rythme du débit, comme Icecast, après une première
/// seconde d'avance. Un démarrage lent se simule par un délai avant le premier octet ; une coupure ferme les écoutes en
/// cours et refuse les suivantes jusqu'à la reprise.
/// </summary>
public sealed class SimulatedStream(byte[] loop, int bytesPerSecond)
{
    private static readonly TimeSpan Chunk = TimeSpan.FromMilliseconds(250);
    private readonly Lock gate = new();
    private int generation;
    private bool cut;
    private TimeSpan delay;
    private int listeners;

    public bool IsAvailable => loop.Length > 0;
    public bool IsCut { get { lock (gate) return cut; } }
    public TimeSpan Delay { get { lock (gate) return delay; } }
    public int Listeners => Volatile.Read(ref listeners);

    /// <summary>Ferme les écoutes en cours ; les suivantes sont refusées (503) jusqu'à <see cref="Restore"/>.</summary>
    public void Cut()
    {
        lock (gate)
        {
            cut = true;
            generation++;
        }
    }

    public void Restore()
    {
        lock (gate)
        {
            cut = false;
            delay = TimeSpan.Zero;
        }
    }

    /// <summary>Attente avant le premier octet de chaque nouvelle écoute.</summary>
    public void SetDelay(TimeSpan value)
    {
        lock (gate)
            delay = value;
    }

    /// <summary>Faux si le flux est coupé ou absent : l'appelant répond 503.</summary>
    public bool TryOpen(out int session, out TimeSpan wait)
    {
        lock (gate)
        {
            session = generation;
            wait = delay;
            return !cut && IsAvailable;
        }
    }

    /// <summary>Écrit jusqu'à la coupure ou au départ de l'auditeur. Rend le nombre d'octets envoyés.</summary>
    public async Task<long> ServeAsync(Stream body, int session, TimeSpan wait, TimeProvider time, CancellationToken token)
    {
        Interlocked.Increment(ref listeners);
        try
        {
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, token).ConfigureAwait(false);
            long sent = 0;
            int position = 0;
            int burst = bytesPerSecond;
            int chunk = Math.Max(1, (int)(bytesPerSecond * Chunk.TotalSeconds));
            while (!token.IsCancellationRequested && Current(session))
            {
                int count = burst > 0 ? burst : chunk;
                burst = 0;
                while (count > 0)
                {
                    int part = Math.Min(count, loop.Length - position);
                    await body.WriteAsync(loop.AsMemory(position, part), token).ConfigureAwait(false);
                    position = (position + part) % loop.Length;
                    count -= part;
                    sent += part;
                }
                await body.FlushAsync(token).ConfigureAwait(false);
                await Task.Delay(Chunk, time, token).ConfigureAwait(false);
            }
            return sent;
        }
        finally
        {
            Interlocked.Decrement(ref listeners);
        }
    }

    private bool Current(int session)
    {
        lock (gate)
            return !cut && generation == session;
    }
}
