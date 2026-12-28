using AntennaLive.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

/// <summary>Étendue réécoutable d'une source, en heure UTC.</summary>
public sealed record AirRange(DateTime OldestUtc, DateTime NewestUtc);

/// <summary>Partie sans son d'un passage, en temps depuis son début.</summary>
public sealed record AirGap(TimeSpan Start, TimeSpan End);

/// <summary>Source d'antenne à réécouter (ANI-13) : le tampon local, puis l'archive du portail (ANI-14).</summary>
public interface IAirSource
{
    /// <summary>Nul quand il n'y a rien à réécouter.</summary>
    Task<AirRange?> GetRangeAsync(CancellationToken token);

    Task<IAirPassage> OpenAsync(DateTime fromUtc, DateTime toUtc, CancellationToken token);
}

/// <summary>Passage ouvert : sa forme d'onde, ses trous et l'export d'un extrait placé exactement comme à l'écran.</summary>
public interface IAirPassage
{
    DateTime StartUtc { get; }
    TimeSpan Duration { get; }

    /// <summary>Nul si le passage ne contient aucun son.</summary>
    WaveformPeaks? Peaks { get; }

    IReadOnlyList<AirGap> Gaps { get; }

    /// <summary>Écrit l'extrait en WAV 16 bits, les trous en silence. Temps comptés depuis le début du passage.</summary>
    Task ExportAsync(TimeSpan from, TimeSpan to, string path, CancellationToken token);
}

/// <summary>
/// Lit les fichiers du tampon antenne (ANI-12) sans le gêner : ouverture brève, qui laisse le tampon continuer d'écrire
/// le fichier en cours et purger les anciens. Un écart de moins d'une demi-seconde entre deux fichiers est collé ;
/// au-delà, c'est un trou.
/// </summary>
public sealed class LocalAirSource(string folder) : IAirSource
{
    internal static readonly TimeSpan PeakBin = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan Join = TimeSpan.FromMilliseconds(500);

    /// <summary>Plus long qu'un fichier du tampon : au-delà, il ne peut plus toucher le passage.</summary>
    private static readonly TimeSpan LongestFile = TimeSpan.FromMinutes(2);

    public Task<AirRange?> GetRangeAsync(CancellationToken token) => Task.Run(() => Range(token), token);

    public Task<IAirPassage> OpenAsync(DateTime fromUtc, DateTime toUtc, CancellationToken token) =>
        Task.Run<IAirPassage>(() => Open(fromUtc, toUtc, token), token);

    private AirRange? Range(CancellationToken token)
    {
        DateTime? oldest = null, newest = null;
        var files = AirBuffer.Segments(folder).ToList();
        foreach (var (path, start) in files)
        {
            token.ThrowIfCancellationRequested();
            if (Duration(path) is not { } length)
                continue;
            oldest = start;
            newest = start + length;
            break;
        }
        for (int i = files.Count - 1; i >= 0; i--)
        {
            if (Duration(files[i].Path) is not { } length)
                continue;
            newest = files[i].Start + length;
            break;
        }
        return oldest is { } first && newest is { } last ? new(first, last) : null;
    }

    private Passage Open(DateTime fromUtc, DateTime toUtc, CancellationToken token)
    {
        if (toUtc <= fromUtc)
            throw new ArgumentException("The end must follow the start.", nameof(toUtc));
        var duration = toUtc - fromUtc;
        List<Piece> pieces = [];
        List<AirGap> gaps = [];
        var min = new sbyte[(int)Math.Ceiling(duration / PeakBin)];
        var max = new sbyte[min.Length];
        WaveFormat? format = null;
        long total = 0, cursor = 0, join = 0;

        foreach (var (path, start) in AirBuffer.Segments(folder))
        {
            token.ThrowIfCancellationRequested();
            if (start >= toUtc)
                break;
            if (start < fromUtc - LongestFile || Read(path, format) is not { } sound)
                continue;
            if (format is null)
            {
                format = sound.Format;
                total = Frames(duration, format);
                join = Frames(Join, format);
            }

            int channels = format.Channels;
            long count = sound.Samples.Length / channels;
            long position = Frames(start - fromUtc, format);
            if (pieces.Count > 0 && Math.Abs(position - cursor) < join)
                position = cursor; // collés : le nom du fichier n'a que la précision de la capture
            long skip = Math.Max(0, cursor - position);
            long at = position + skip;
            long frames = Math.Min(count - skip, total - at);
            if (frames <= 0)
                continue;

            if (at - cursor >= join)
                gaps.Add(new(Time(cursor, format), Time(at, format)));
            pieces.Add(new(path, skip, at, frames));
            AddPeaks(sound.Samples.AsSpan((int)(skip * channels), (int)(frames * channels)), at, format, min, max);
            cursor = at + frames;
        }

        if (format is null || pieces.Count == 0)
            return new Passage(fromUtc, duration, null, [new(TimeSpan.Zero, duration)], null, []);
        if (total - cursor >= join)
            gaps.Add(new(Time(cursor, format), duration));
        return new Passage(fromUtc, duration, new WaveformPeaks(min, max, PeakBin), gaps, format, pieces);
    }

    private static void AddPeaks(ReadOnlySpan<short> samples, long at, WaveFormat format, sbyte[] min, sbyte[] max)
    {
        int channels = format.Channels;
        long binFrames = Math.Max(1, Frames(PeakBin, format));
        for (int i = 0; i < samples.Length; i++)
        {
            long bin = (at + i / channels) / binFrames;
            if (bin >= min.Length)
                break;
            var value = (sbyte)(samples[i] >> 8);
            min[bin] = Math.Min(min[bin], value);
            max[bin] = Math.Max(max[bin], value);
        }
    }

    private static long Frames(TimeSpan time, WaveFormat format) => (long)Math.Round(time.TotalSeconds * format.SampleRate);

    private static TimeSpan Time(long frames, WaveFormat format) => TimeSpan.FromSeconds(frames / (double)format.SampleRate);

    private static FileStream Share(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static TimeSpan? Duration(string path)
    {
        try
        {
            using var file = Share(path);
            return Header(file) is { } header && header.Length >= header.Format.BlockAlign
                ? Time(header.Length / header.Format.BlockAlign, header.Format)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Format et début des données ; laisse le flux au premier échantillon. La longueur vient de la taille du fichier :
    /// l'en-tête d'un fichier en cours d'écriture est en retard.
    /// </summary>
    private static (WaveFormat Format, long Length)? Header(Stream file)
    {
        using var reader = new BinaryReader(file, System.Text.Encoding.ASCII, true);
        if (file.Length < 12 || new string(reader.ReadChars(4)) != "RIFF")
            return null;
        file.Position = 12;
        WaveFormat? format = null;
        while (file.Position + 8 <= file.Length)
        {
            string id = new(reader.ReadChars(4));
            int size = reader.ReadInt32();
            if (id == "data")
                return format is null ? null : (format, file.Length - file.Position);
            long next = file.Position + size + (size & 1);
            if (size < 0 || next > file.Length)
                return null;
            if (id == "fmt " && size >= 16)
            {
                reader.ReadInt16();
                int channels = reader.ReadInt16();
                int rate = reader.ReadInt32();
                reader.ReadInt32();
                reader.ReadInt16();
                int bits = reader.ReadInt16();
                if (bits != 16 || channels is not (1 or 2) || rate <= 0)
                    return null;
                format = new WaveFormat(rate, bits, channels);
            }
            file.Position = next;
        }
        return null;
    }

    /// <summary>Échantillons d'un fichier, convertis au format voulu (l'entrée a pu changer en route). Nul si illisible.</summary>
    private static (WaveFormat Format, short[] Samples)? Read(string path, WaveFormat? wanted)
    {
        byte[] bytes;
        WaveFormat format;
        try
        {
            using var file = Share(path);
            if (Header(file) is not { } header)
                return null;
            format = header.Format;
            bytes = new byte[header.Length - header.Length % format.BlockAlign];
            int read = file.ReadAtLeast(bytes, bytes.Length, false);
            if (read < bytes.Length)
                Array.Resize(ref bytes, read - read % format.BlockAlign);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // purgé entre la liste et la lecture : un trou
        }
        if (bytes.Length == 0)
            return null;

        if (wanted is not null && (wanted.SampleRate != format.SampleRate || wanted.Channels != format.Channels))
            return (wanted, Convert(bytes, format, wanted));

        var samples = new short[bytes.Length / sizeof(short)];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return (format, samples);
    }

    private static short[] Convert(byte[] bytes, WaveFormat from, WaveFormat to)
    {
        using var stream = new RawSourceWaveStream(new MemoryStream(bytes), from);
        var source = stream.ToSampleProvider();
        if (from.Channels != to.Channels)
            source = to.Channels == 2 ? new MonoToStereoSampleProvider(source) : new StereoToMonoSampleProvider(source);
        if (from.SampleRate != to.SampleRate)
            source = new WdlResamplingSampleProvider(source, to.SampleRate);

        List<short> samples = [];
        var block = new float[4096];
        int read;
        while ((read = source.Read(block)) > 0)
        {
            for (int i = 0; i < read; i++)
                samples.Add((short)(Math.Clamp(block[i], -1f, 1f) * short.MaxValue));
        }
        return [.. samples];
    }

    private sealed record Piece(string Path, long Skip, long At, long Frames);

    private sealed class Passage(DateTime start, TimeSpan duration, WaveformPeaks? peaks, IReadOnlyList<AirGap> gaps,
        WaveFormat? format, IReadOnlyList<Piece> pieces) : IAirPassage
    {
        public DateTime StartUtc => start;
        public TimeSpan Duration => duration;
        public WaveformPeaks? Peaks => peaks;
        public IReadOnlyList<AirGap> Gaps => gaps;

        public Task ExportAsync(TimeSpan from, TimeSpan to, string path, CancellationToken token) =>
            Task.Run(() => Export(from, to, path, token), token);

        private void Export(TimeSpan from, TimeSpan to, string path, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(from, TimeSpan.Zero);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(to, duration);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(to, from);
            if (format is null)
                throw new InvalidOperationException("No sound in this passage.");

            long cursor = Frames(from, format);
            long end = Frames(to, format);
            using var writer = new WaveFileWriter(path, format);
            foreach (var piece in pieces)
            {
                token.ThrowIfCancellationRequested();
                long first = Math.Max(cursor, piece.At);
                long last = Math.Min(end, piece.At + piece.Frames);
                if (first >= last || Read(piece.Path, format) is not { } sound)
                    continue;
                long offset = piece.Skip + first - piece.At;
                long count = Math.Min(last - first, sound.Samples.Length / format.Channels - offset);
                if (count <= 0)
                    continue;
                Silence(writer, first - cursor);
                writer.WriteSamples(sound.Samples, (int)(offset * format.Channels), (int)(count * format.Channels));
                cursor = first + count;
            }
            Silence(writer, end - cursor);
        }

        private void Silence(WaveFileWriter writer, long frames)
        {
            var zeros = new byte[4096 * format!.BlockAlign];
            while (frames > 0)
            {
                int count = (int)Math.Min(frames, 4096);
                writer.Write(zeros, 0, count * format.BlockAlign);
                frames -= count;
            }
        }
    }
}
