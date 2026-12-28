using System.Globalization;
using System.Runtime.Versioning;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>État du tampon antenne (ANI-12).</summary>
public enum AirBufferState
{
    Off,
    Starting,
    Active,
    /// <summary>Actif, mais les sons les plus anciens sont effacés plus tôt faute de place.</summary>
    Reduced,
    InputLost,
    DiskError
}

/// <summary>
/// Tampon antenne (ANI-12) : garde en continu les dernières heures d'une entrée audio, un fichier WAV par minute. La
/// capture ne fait que copier dans <see cref="CaptureRing"/> ; un seul thread dédié écrit, purge et reprend après panne.
/// Indépendant de <see cref="QuickRecorder"/> et de la sortie antenne.
/// </summary>
public sealed class AirBuffer : IDisposable
{
    public static readonly TimeSpan MinimumRetention = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaximumRetention = TimeSpan.FromHours(24);
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(4);

    /// <summary>Place laissée libre sur le disque.</summary>
    public const long MinimumFreeBytes = 5_000_000_000;

    private const string NameFormat = "yyyyMMdd-HHmmss-fff";

    private readonly IRecordingInputs inputs;
    private readonly string folder;
    private readonly IClock clock;
    private readonly Func<long> freeBytes;
    private readonly Func<string, Stream> createFile;
    private readonly TimeSpan segmentLength;
    private readonly TimeSpan retryDelay;
    private readonly Lock gate = new();
    private readonly AutoResetEvent wake = new(false);
    private Thread? worker;
    private string? device;
    private TimeSpan retention = DefaultRetention;
    private int generation; // change avec l'entrée
    private volatile bool stop;
    private volatile AirBufferState state;

    [SupportedOSPlatform("windows")]
    public AirBuffer(string folder, IClock clock) : this(new WindowsRecordingInputs(), folder, clock) { }

    internal AirBuffer(IRecordingInputs inputs, string folder, IClock clock, Func<long>? freeBytes = null,
        Func<string, Stream>? createFile = null, TimeSpan? segmentLength = null, TimeSpan? retryDelay = null)
    {
        this.inputs = inputs;
        this.folder = folder;
        this.clock = clock;
        this.freeBytes = freeBytes ?? DiskFreeBytes;
        this.createFile = createFile ??
            (path => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        this.segmentLength = segmentLength ?? TimeSpan.FromMinutes(1);
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(5);
    }

    public AirBufferState State => state;

    /// <summary>Levé sur le thread du tampon.</summary>
    public event Action<AirBufferState>? StateChanged;

    public IReadOnlyList<RecordingDevice> ListDevices() => inputs.List();

    /// <summary>
    /// Entrée et durée gardée. Sans entrée, rien n'est enregistré : jamais l'entrée par défaut de Windows. Rien n'est
    /// purgé avant le premier appel, pour ne pas effacer selon une durée qui n'est pas celle du studio.
    /// </summary>
    public void Configure(string? deviceId, TimeSpan keep)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, MinimumRetention);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(keep, MaximumRetention);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(stop, this);
            retention = keep;
            if (device != deviceId)
            {
                device = deviceId;
                generation++;
            }
            if (worker is null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "Air buffer" };
                worker.Start();
            }
        }
        wake.Set();
    }

    public void Dispose()
    {
        Thread? running;
        lock (gate)
        {
            stop = true;
            running = worker;
        }
        wake.Set();
        running?.Join(TimeSpan.FromSeconds(3));
    }

    private (string? Device, TimeSpan Keep, int Generation) Snapshot()
    {
        lock (gate)
            return (device, retention, generation);
    }

    private void Run()
    {
        int started = 0;
        while (!stop)
        {
            var (id, keep, current) = Snapshot();
            AirBufferState? failure = null;
            try
            {
                if (id is null)
                {
                    SetState(AirBufferState.Off);
                    Purge(keep);
                    wake.WaitOne(TimeSpan.FromMinutes(1)); // les anciens fichiers vieillissent aussi à l'arrêt
                    continue;
                }
                if (current != started)
                {
                    started = current;
                    SetState(AirBufferState.Starting);
                }
                Purge(keep);
                failure = Record(id, current);
            }
            catch (Exception)
            {
                failure = AirBufferState.DiskError; // le thread ne doit jamais mourir
            }
            if (failure is { } reason && !stop)
            {
                SetState(reason);
                wake.WaitOne(retryDelay);
            }
        }
    }

    /// <summary>Enregistre jusqu'à l'arrêt ou au changement d'entrée (nul), ou rend la panne.</summary>
    private AirBufferState? Record(string id, int current)
    {
        IRecordingInput input;
        try
        {
            input = inputs.Open(id);
        }
        catch (Exception)
        {
            return AirBufferState.InputLost;
        }

        Segment? segment = null;
        bool lost = false;
        try
        {
            CaptureRing ring;
            try
            {
                ring = new CaptureRing(input.Format, wake);
                input.Start(ring.Push, () =>
                {
                    Volatile.Write(ref lost, true);
                    wake.Set();
                });
            }
            catch (Exception)
            {
                return AirBufferState.InputLost;
            }

            var (block, converted) = ring.Scratch();
            long segmentFrames = (long)(segmentLength.TotalSeconds * ring.Format.SampleRate);
            long flushed = 0;
            while (true)
            {
                wake.WaitOne(TimeSpan.FromMilliseconds(50));
                bool gone = Volatile.Read(ref lost);
                bool ending = stop || gone || Snapshot().Generation != current;
                int count;
                while ((count = ring.Take(block, segmentFrames - (segment?.Frames ?? 0))) > 0)
                {
                    if (segment is null)
                    {
                        if (!MakeRoom(out bool reduced))
                            return AirBufferState.DiskError;
                        segment = Open(ring.Format);
                        flushed = 0;
                        SetState(reduced ? AirBufferState.Reduced : AirBufferState.Active);
                    }
                    int size = ring.Convert(block, converted, count, out _);
                    segment.Writer.Write(converted.AsSpan(0, size));
                    segment.Frames += count;
                    if (segment.Frames >= segmentFrames)
                    {
                        segment.Finish();
                        segment = null;
                    }
                }
                if (ending)
                    return gone ? AirBufferState.InputLost : null;
                // En-tête à jour chaque seconde : le fichier reste lisible après un plantage.
                if (segment is not null && segment.Frames - flushed >= ring.Format.SampleRate)
                {
                    segment.Writer.Flush();
                    flushed = segment.Frames;
                }
            }
        }
        catch (Exception)
        {
            return AirBufferState.DiskError;
        }
        finally
        {
            Quietly(input.Dispose);
            if (segment is not null)
                Quietly(segment.Finish);
        }
    }

    private Segment Open(WaveFormat format)
    {
        Directory.CreateDirectory(folder);
        var start = clock.UtcNow.UtcDateTime;
        string path = PathOf(start);
        while (File.Exists(path))
            path = PathOf(start = start.AddMilliseconds(1));

        var file = createFile(path);
        try
        {
            return new Segment(file, new WaveFileWriter(file, format));
        }
        catch
        {
            Quietly(file.Dispose);
            Quietly(() => File.Delete(path));
            throw;
        }
    }

    private string PathOf(DateTime startUtc) => PathOf(folder, startUtc);

    private static string PathOf(string folder, DateTime startUtc) =>
        Path.Combine(folder, startUtc.ToString(NameFormat, CultureInfo.InvariantCulture) + ".wav");

    /// <summary>
    /// Range un son venu d'ailleurs (archive du portail, ANI-14) comme le tampon : un WAV 16 bits par minute, nommé par
    /// son heure, pour que <see cref="LocalAirSource"/> le relise.
    /// </summary>
    public static void Import(string sourcePath, DateTime startUtc, string folder, CancellationToken token)
    {
        using var reader = DecodedTrack.OpenReader(sourcePath);
        var format = new WaveFormat(reader.WaveFormat.SampleRate, 16, reader.WaveFormat.Channels);
        if (format.Channels is not (1 or 2))
            throw new InvalidDataException("Expected mono or stereo.");
        var source = reader.ToSampleProvider();
        Directory.CreateDirectory(folder);
        var block = new float[format.SampleRate * format.Channels];
        long frames = 0, minute = format.SampleRate * 60L;
        WaveFileWriter? writer = null;
        try
        {
            int read;
            while ((read = source.Read(block)) > 0)
            {
                token.ThrowIfCancellationRequested();
                for (int offset = 0; offset < read;)
                {
                    long inside = frames % minute;
                    if (writer is null || inside == 0)
                    {
                        writer?.Dispose();
                        writer = new WaveFileWriter(
                            PathOf(folder, startUtc.AddSeconds(frames / (double)format.SampleRate)), format);
                    }
                    int count = (int)Math.Min((read - offset) / format.Channels, minute - inside);
                    writer.WriteSamples(block, offset, count * format.Channels);
                    offset += count * format.Channels;
                    frames += count;
                }
            }
        }
        finally
        {
            writer?.Dispose();
        }
    }

    /// <summary>Fichiers du tampon, du plus ancien au plus récent. Tout autre fichier du dossier est ignoré.</summary>
    internal static IEnumerable<(string Path, DateTime Start)> Segments(string folder)
    {
        if (!Directory.Exists(folder))
            return [];
        var found = new List<(string Path, DateTime Start)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.wav"))
        {
            if (DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(path), NameFormat,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var start))
                found.Add((path, start));
        }
        return found.OrderBy(segment => segment.Start);
    }

    private bool IsOlderThan(DateTime startUtc, TimeSpan age) => clock.UtcNow.UtcDateTime - startUtc - segmentLength >= age;

    private void Purge(TimeSpan keep)
    {
        foreach (var segment in Segments(folder))
        {
            if (!IsOlderThan(segment.Start, keep))
                break;
            Quietly(() => File.Delete(segment.Path));
        }
    }

    /// <summary>
    /// Avant un nouveau fichier : purge selon la durée, puis selon la place. Les 30 dernières minutes ne sont jamais
    /// sacrifiées ; faux si la place manque encore.
    /// </summary>
    private bool MakeRoom(out bool reduced)
    {
        reduced = false;
        Purge(Snapshot().Keep);
        if (freeBytes() >= MinimumFreeBytes)
            return true;
        foreach (var segment in Segments(folder))
        {
            if (!IsOlderThan(segment.Start, MinimumRetention))
                break;
            Quietly(() => File.Delete(segment.Path));
            reduced = true;
            if (freeBytes() >= MinimumFreeBytes)
                return true;
        }
        return false;
    }

    private long DiskFreeBytes()
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return long.MaxValue; // partage réseau : place inconnue, l'écriture signalera un disque plein
        }
    }

    private void SetState(AirBufferState value)
    {
        if (state == value)
            return;
        state = value;
        Quietly(() => StateChanged?.Invoke(value));
    }

    private static void Quietly(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // Entrée déjà retirée, fichier occupé ou disque absent : rien à faire de plus ici.
        }
    }

    private sealed class Segment(Stream file, WaveFileWriter writer)
    {
        public WaveFileWriter Writer => writer;
        public long Frames { get; set; }

        /// <summary>Le flux reste à nous : WaveFileWriter le laisse ouvert.</summary>
        public void Finish()
        {
            try
            {
                writer.Dispose();
            }
            finally
            {
                file.Dispose();
            }
        }
    }
}
