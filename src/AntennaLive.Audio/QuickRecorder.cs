using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>Raison de la fin d'un enregistrement (CAR-10).</summary>
public enum RecordingEnd
{
    Stopped,
    LimitReached,
    InputLost,
    WriteFailed
}

/// <summary>
/// Fichier produit. <paramref name="Path"/> nul : rien n'a été capté. <paramref name="HasGaps"/> : le disque n'a pas suivi,
/// une partie du son manque.
/// </summary>
public sealed record RecordingResult(string? Path, TimeSpan Duration, RecordingEnd End, bool HasGaps);

/// <summary>
/// Enregistreur rapide (CAR-10). Le thread de capture ne fait que copier dans un tampon préalloué ; un thread dédié
/// convertit en WAV 16 bits et écrit. La sortie antenne n'est jamais touchée. Un seul enregistrement à la fois.
/// </summary>
public sealed class QuickRecorder : IDisposable
{
    private readonly IRecordingInputs inputs;
    private readonly Func<string, Stream> createFile;
    private readonly Lock gate = new();
    private RecordingSession? current;
    private bool disposed;

    [SupportedOSPlatform("windows")]
    public QuickRecorder() : this(new WindowsRecordingInputs()) { }

    internal QuickRecorder(IRecordingInputs inputs, Func<string, Stream>? createFile = null)
    {
        this.inputs = inputs;
        this.createFile = createFile ??
            (path => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
    }

    public IReadOnlyList<RecordingDevice> ListDevices() => inputs.List();

    /// <summary>Ouvre l'entrée et démarre. Bloquant : à appeler hors du thread de l'interface.</summary>
    public RecordingSession Start(string? deviceId, string path, TimeSpan limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(limit, TimeSpan.Zero);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current is { Completion.IsCompleted: false })
                throw new InvalidOperationException("A recording is already running.");

            var input = inputs.Open(deviceId);
            try
            {
                return current = new RecordingSession(input, createFile, path, limit);
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }
    }

    /// <summary>Fermeture du studio : le fichier en cours est refermé proprement.</summary>
    public void Dispose()
    {
        RecordingSession? running;
        lock (gate)
        {
            disposed = true;
            running = current;
        }
        running?.Stop();
        running?.Completion.Wait(TimeSpan.FromSeconds(3));
    }
}

public sealed class RecordingSession
{
    private readonly IRecordingInput input;
    private readonly string path;
    private readonly long limitFrames;
    private readonly CaptureRing ring;
    private readonly AutoResetEvent wake = new(false);
    private readonly TaskCompletionSource<RecordingResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long frames;
    private int peak;
    private volatile bool stop;
    private volatile bool lost;

    internal RecordingSession(IRecordingInput input, Func<string, Stream> createFile, string path, TimeSpan limit)
    {
        this.input = input;
        this.path = path;
        ring = new CaptureRing(input.Format, wake);
        limitFrames = (long)(limit.TotalSeconds * ring.Format.SampleRate);

        // Le flux reste à nous : WaveFileWriter le laisse ouvert.
        var file = createFile(path);
        var writer = new WaveFileWriter(file, ring.Format);
        try
        {
            input.Start(ring.Push, () =>
            {
                lost = true;
                wake.Set();
            });
        }
        catch
        {
            writer.Dispose();
            file.Dispose();
            Delete();
            throw;
        }
        new Thread(() => Write(writer, file)) { IsBackground = true, Name = "Quick recorder" }.Start();
    }

    public Task<RecordingResult> Completion => completion.Task;

    public TimeSpan Duration => TimeSpan.FromSeconds((double)Volatile.Read(ref frames) / ring.Format.SampleRate);

    /// <summary>Crête du dernier bloc écrit, de 0 à 1.</summary>
    public float Peak => Volatile.Read(ref peak) / 32768f;

    public void Stop()
    {
        stop = true;
        wake.Set();
    }

    private void Write(WaveFileWriter writer, Stream file)
    {
        var end = RecordingEnd.Stopped;
        try
        {
            var (block, converted) = ring.Scratch();
            long flushed = 0;
            while (true)
            {
                wake.WaitOne(TimeSpan.FromMilliseconds(50));
                bool stopping = stop || lost;
                int count;
                while ((count = ring.Take(block, limitFrames - frames)) > 0)
                {
                    int size = ring.Convert(block, converted, count, out int loudest);
                    Volatile.Write(ref peak, loudest);
                    writer.Write(converted.AsSpan(0, size));
                    Volatile.Write(ref frames, frames + count);
                }

                if (frames >= limitFrames)
                {
                    end = RecordingEnd.LimitReached;
                    break;
                }
                if (stopping)
                {
                    end = lost && !stop ? RecordingEnd.InputLost : RecordingEnd.Stopped;
                    break;
                }
                // En-tête à jour chaque seconde : le fichier reste lisible après un plantage.
                if (frames - flushed >= ring.Format.SampleRate)
                {
                    writer.Flush();
                    flushed = frames;
                }
            }
        }
        catch (Exception)
        {
            end = RecordingEnd.WriteFailed;
        }
        finally
        {
            Close(input);
            bool finalized = Close(writer);
            if (!Close(file) || !finalized)
                end = RecordingEnd.WriteFailed;
            if (frames == 0)
                Delete();
            completion.TrySetResult(new RecordingResult(frames == 0 ? null : path, Duration, end, ring.HasGaps));
        }
    }

    private static bool Close(IDisposable resource)
    {
        try
        {
            resource.Dispose();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void Delete()
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Un fichier vide resté sur le disque ne gêne pas.
        }
    }
}
