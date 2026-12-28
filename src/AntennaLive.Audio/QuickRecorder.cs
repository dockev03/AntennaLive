using System.Buffers.Binary;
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
    private const int BufferedSeconds = 4;

    private readonly IRecordingInput input;
    private readonly string path;
    private readonly WaveFormat source;
    private readonly bool isFloat;
    private readonly int channels;
    private readonly long limitFrames;
    private readonly byte[] ring;
    private readonly AutoResetEvent wake = new(false);
    private readonly TaskCompletionSource<RecordingResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long received; // octets copiés dans le tampon, écrit par le seul thread de capture
    private long consumed; // octets repris, écrit par le seul thread d'écriture
    private long frames;
    private int peak;
    private volatile bool stop;
    private volatile bool lost;
    private volatile bool gaps;

    internal RecordingSession(IRecordingInput input, Func<string, Stream> createFile, string path, TimeSpan limit)
    {
        this.input = input;
        this.path = path;
        source = input.Format;
        isFloat = IsFloat(source);
        if (source.BlockAlign <= 0 || (isFloat ? source.BitsPerSample != 32 : source.BitsPerSample is not (16 or 24 or 32)))
            throw new NotSupportedException("Unsupported input format.");

        channels = Math.Min(source.Channels, 2);
        limitFrames = (long)(limit.TotalSeconds * source.SampleRate);
        ring = new byte[source.BlockAlign * source.SampleRate * BufferedSeconds];

        // Le flux reste à nous : WaveFileWriter le laisse ouvert.
        var file = createFile(path);
        var writer = new WaveFileWriter(file, new WaveFormat(source.SampleRate, 16, channels));
        try
        {
            input.Start(Capture, () =>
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

    public TimeSpan Duration => TimeSpan.FromSeconds((double)Volatile.Read(ref frames) / source.SampleRate);

    /// <summary>Crête du dernier bloc écrit, de 0 à 1.</summary>
    public float Peak => Volatile.Read(ref peak) / 32768f;

    public void Stop()
    {
        stop = true;
        wake.Set();
    }

    // Thread de capture : ni allocation, ni écriture disque, ni verrou.
    private void Capture(ReadOnlySpan<byte> data)
    {
        long written = received;
        if (data.Length > ring.Length - (written - Volatile.Read(ref consumed)))
        {
            gaps = true;
            return;
        }
        int offset = (int)(written % ring.Length);
        int first = Math.Min(data.Length, ring.Length - offset);
        data[..first].CopyTo(ring.AsSpan(offset));
        data[first..].CopyTo(ring);
        Volatile.Write(ref received, written + data.Length);
        wake.Set();
    }

    private void Write(WaveFileWriter writer, Stream file)
    {
        var end = RecordingEnd.Stopped;
        try
        {
            var block = new byte[source.BlockAlign * 1024];
            var converted = new byte[1024 * channels * sizeof(short)];
            long flushed = 0;
            while (true)
            {
                wake.WaitOne(TimeSpan.FromMilliseconds(50));
                bool stopping = stop || lost;
                long count;
                while ((count = Math.Min((Volatile.Read(ref received) - consumed) / source.BlockAlign,
                    Math.Min(1024, limitFrames - frames))) > 0)
                {
                    int length = (int)count * source.BlockAlign;
                    int offset = (int)(consumed % ring.Length);
                    int first = Math.Min(length, ring.Length - offset);
                    ring.AsSpan(offset, first).CopyTo(block);
                    ring.AsSpan(0, length - first).CopyTo(block.AsSpan(first));
                    Volatile.Write(ref consumed, consumed + length);

                    int size = Convert(block, converted, (int)count);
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
                if (frames - flushed >= source.SampleRate)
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
            completion.TrySetResult(new RecordingResult(frames == 0 ? null : path, Duration, end, gaps));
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

    private static bool IsFloat(WaveFormat format) =>
        format.Encoding == WaveFormatEncoding.IeeeFloat ||
        (format is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubFormat);

    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private int Convert(byte[] from, byte[] to, int count)
    {
        int width = source.BitsPerSample / 8, max = 0, written = 0;
        for (int frame = 0; frame < count; frame++)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                var sample = from.AsSpan(frame * source.BlockAlign + channel * width, width);
                short value = isFloat
                    ? (short)(Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(sample), -1f, 1f) * short.MaxValue)
                    // PCM entier : les deux octets de poids fort suffisent au 16 bits.
                    : BinaryPrimitives.ReadInt16LittleEndian(sample[^2..]);
                BinaryPrimitives.WriteInt16LittleEndian(to.AsSpan(written), value);
                written += sizeof(short);
                max = Math.Max(max, Math.Abs((int)value));
            }
        }
        Volatile.Write(ref peak, max);
        return written;
    }
}
