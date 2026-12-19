namespace AntennaLive.Audio;

/// <summary>
/// Une connexion au flux public du H24 (AZC-12, ADR-48). Un thread de fond ouvre et décode le flux dans un tampon que
/// seul le moteur lit. Chaque nouvel essai crée une nouvelle instance : un thread abandonné, encore bloqué sur le réseau,
/// n'écrit jamais dans le tampon d'une autre connexion.
/// </summary>
public sealed class H24Stream : IDisposable
{
    /// <summary>Son tenu en réserve avant d'être rendu audible, et après chaque manque.</summary>
    public static readonly TimeSpan Prebuffer = TimeSpan.FromSeconds(1);
    internal const int PrebufferFrames = Player.SampleRate;
    private const int CapacityFrames = 3 * Player.SampleRate;
    private const int BlockFrames = 2048;

    private readonly StreamDecoderFactory open;
    private readonly TimeProvider time;
    private readonly CancellationTokenSource stop = new();
    private readonly PcmBuffer buffer = new(2 * CapacityFrames);
    private long lastAudio = -1;
    private volatile bool ended;
    private volatile bool openFailed;
    private int started;
    private bool primed; // Thread de rendu seulement.

    public H24Stream(Uri source, StreamDecoderFactory open, TimeProvider time)
    {
        Source = source;
        this.open = open;
        this.time = time;
        StartedAt = time.GetTimestamp();
    }

    public Uri Source { get; }

    /// <summary>Horodatage <see cref="TimeProvider"/> de la demande de connexion.</summary>
    public long StartedAt { get; }

    /// <summary>Horodatage du dernier bloc décodé ; null tant qu'aucun son n'est arrivé.</summary>
    public long? LastAudio => Volatile.Read(ref lastAudio) is >= 0 and var stamp ? stamp : null;

    /// <summary>Connexion refusée, flux terminé ou illisible : cette instance ne recevra plus rien.</summary>
    public bool Ended => ended;

    /// <summary>Son décodé en attente de rendu.</summary>
    internal long BufferedFrames => buffer.UnreadFrames;

    /// <summary>La connexion n'a jamais abouti.</summary>
    public bool OpenFailed => openFailed;

    public void Start()
    {
        if (Interlocked.Exchange(ref started, 1) != 0)
            return;
        new Thread(Run) { IsBackground = true, Name = "H24 return" }.Start();
    }

    private void Run()
    {
        IStreamDecoder? decoder = null;
        try
        {
            try
            {
                decoder = open(Source, stop.Token);
            }
            catch (Exception)
            {
                openFailed = true;
                return;
            }

            var block = new float[2 * BlockFrames];
            while (!stop.IsCancellationRequested)
            {
                int read = decoder.Read(block);
                if (read <= 0 || stop.IsCancellationRequested)
                    break;
                read -= read & 1;
                // Tampon plein (personne n'écoute, ou horloges qui dérivent) : le bloc est perdu, le flux reste reçu.
                if (buffer.Free >= read)
                    buffer.Write(block.AsSpan(0, read));
                Volatile.Write(ref lastAudio, time.GetTimestamp());
            }
        }
        catch (Exception)
        {
            // Flux coupé ou corrompu : le service le voit par Ended et relance une autre connexion.
        }
        finally
        {
            ended = true;
            decoder?.Dispose();
        }
    }

    /// <summary>
    /// Thread de rendu : remplit au plus <paramref name="stereo"/> et rend le nombre d'échantillons écrits. Rien tant que
    /// la réserve n'est pas constituée ; un manque la fait reconstituer. Ni verrou ni allocation.
    /// </summary>
    internal int Render(Span<float> stereo)
    {
        if (!primed)
        {
            if (buffer.UnreadFrames < PrebufferFrames)
                return 0;
            primed = true;
        }
        int samples = buffer.Read(stereo);
        if (samples < stereo.Length)
            primed = false;
        return samples;
    }

    /// <summary>Arrête la lecture. Un thread bloqué sur le réseau se termine de lui-même, sans jamais bloquer l'appelant.</summary>
    public void Dispose()
    {
        ended = true;
        stop.Cancel();
    }
}
