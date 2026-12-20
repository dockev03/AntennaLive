using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AntennaLive.Audio;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Library;

public enum ImportFinding
{
    Missing,
    Inaccessible,
    Unreadable,
    Truncated,
    UnsupportedPlayback,
    LowSampleRate,
    LowBitrate,
    /// <summary>Même artiste et même titre qu'un média déjà présent (MED-23) : avertissement, jamais un refus.</summary>
    PossibleDuplicate
}

public sealed record ImportIssue(string Path, ImportFinding Finding, bool IsWarning = false);

internal sealed record CheckedMedia(MediaItem Item, TimeSpan DecodedDuration, IReadOnlyList<ImportIssue> Warnings);

internal static class ImportCheck
{
    internal static CheckedMedia Read(string path, long? categoryId, CancellationToken token)
    {
        // Keep the source stable while the decoder and tag reader open their own read handles.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        CheckContainer(file, extension, token);
        var metadata = AudioMetadata.Read(path, categoryId, token);
        if (extension == ".mp3")
            CheckMp3(file, metadata, token);
        var decoded = AudioFileProbe.Read(path, token);
        var item = metadata.Item;
        if (extension is ".flac" or ".aac" &&
            item.Duration - decoded.Duration > TimeSpan.FromMilliseconds(100))
            throw new EndOfStreamException();

        List<ImportIssue> warnings = [];
        if ((metadata.SampleRate > 0 ? metadata.SampleRate : decoded.SampleRate) < 32000)
            warnings.Add(new(path, ImportFinding.LowSampleRate, true));

        if (metadata.Bitrate > 0 && metadata.Bitrate < (decoded.Channels == 1 ? 48 : 96))
            warnings.Add(new(path, ImportFinding.LowBitrate, true));

        return new(item, decoded.Duration, warnings);
    }

    internal static ImportFinding Reason(Exception error) => error switch
    {
        FileNotFoundException or DirectoryNotFoundException => ImportFinding.Missing,
        UnauthorizedAccessException => ImportFinding.Inaccessible,
        EndOfStreamException => ImportFinding.Truncated,
        NotSupportedException or COMException => ImportFinding.UnsupportedPlayback,
        IOException when error is not InvalidDataException => ImportFinding.Inaccessible,
        _ => ImportFinding.Unreadable
    };

    private static void CheckContainer(FileStream file, string extension, CancellationToken token)
    {
        switch (extension)
        {
            case ".wav":
                CheckWave(file);
                break;
            case ".ogg":
                CheckOgg(file, token);
                break;
            case ".m4a":
                CheckMp4(file, token);
                break;
        }
    }

    private static void CheckWave(FileStream file)
    {
        Span<byte> header = stackalloc byte[12];
        if (file.Length < header.Length)
            throw new InvalidDataException();
        file.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..].SequenceEqual("WAVE"u8))
            return;
        long declared = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (declared != 0 && declared + 8 > file.Length)
            throw new EndOfStreamException();
    }

    private static void CheckMp3(FileStream file, SourceAudioMetadata metadata, CancellationToken token)
    {
        file.Position = metadata.Start;
        while (metadata.End - file.Position >= 4)
        {
            token.ThrowIfCancellationRequested();
            var frame = Mp3Frame.LoadFromStream(file, readData: false);
            if (frame is null)
                break;
            if (file.Position > metadata.End)
                throw new EndOfStreamException();
        }
    }

    private static void CheckMp4(FileStream file, CancellationToken token)
    {
        Span<byte> header = stackalloc byte[8];
        while (file.Position < file.Length)
        {
            token.ThrowIfCancellationRequested();
            long start = file.Position;
            file.ReadExactly(header);
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (size == 0)
                return;
            if (size == 1)
            {
                file.ReadExactly(header);
                size = BinaryPrimitives.ReadUInt64BigEndian(header);
            }
            if (size < (ulong)(file.Position - start))
                throw new InvalidDataException();
            if (size > (ulong)(file.Length - start))
                throw new EndOfStreamException();
            file.Position = start + (long)size;
        }
    }

    private static void CheckOgg(FileStream file, CancellationToken token)
    {
        Span<byte> header = stackalloc byte[27];
        Span<byte> lacing = stackalloc byte[255];
        var openStreams = new HashSet<uint>();
        while (file.Position < file.Length)
        {
            token.ThrowIfCancellationRequested();
            file.ReadExactly(header);
            if (!header[..4].SequenceEqual("OggS"u8) || header[4] != 0)
                throw new InvalidDataException();
            uint serial = BinaryPrimitives.ReadUInt32LittleEndian(header[14..]);
            if ((header[5] & 4) == 0)
                openStreams.Add(serial);
            else
                openStreams.Remove(serial);
            var segments = lacing[..header[26]];
            file.ReadExactly(segments);
            int bytes = 0;
            foreach (byte size in segments)
                bytes += size;
            if (bytes > file.Length - file.Position)
                throw new EndOfStreamException();
            file.Position += bytes;
        }
        if (openStreams.Count != 0)
            throw new EndOfStreamException();
    }
}
