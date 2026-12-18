using AntennaLive.Core;

namespace AntennaLive.Library;

internal static class AudioMetadata
{
    public static MediaItem Read(string path, long? categoryId, CancellationToken token)
    {
        using var file = TagLib.File.Create(path);
        if (!file.Properties.MediaTypes.HasFlag(TagLib.MediaTypes.Audio))
            throw new InvalidDataException();

        var duration = file is TagLib.Aac.File ? ReadAdtsDuration(file, token) : file.Properties.Duration;
        if (duration <= TimeSpan.Zero)
            throw new InvalidDataException();

        var tag = file.Tag;
        return new MediaItem(0, path, Clean(tag.Title) ?? Path.GetFileNameWithoutExtension(path),
            Clean(tag.JoinedPerformers), Clean(tag.Album), tag.Year == 0 ? null : tag.Year,
            Clean(tag.JoinedGenres), duration.Ticks, categoryId)
        {
            TrackNumber = tag.Track == 0 ? null : tag.Track,
            TrackCount = tag.TrackCount == 0 ? null : tag.TrackCount,
            DiscNumber = tag.Disc == 0 ? null : tag.Disc,
            DiscCount = tag.DiscCount == 0 ? null : tag.DiscCount,
            AlbumArtist = Clean(tag.JoinedAlbumArtists),
            Composer = Clean(tag.JoinedComposers),
            Bpm = tag.BeatsPerMinute == 0 ? null : tag.BeatsPerMinute,
            Comment = Clean(tag.Comment)
        };
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // TagLib estimates raw AAC duration from the first frame's bitrate, which varies in ADTS.
    private static TimeSpan ReadAdtsDuration(TagLib.File file, CancellationToken token)
    {
        using var stream = File.OpenRead(file.Name);
        stream.Position = file.InvariantStartPosition;
        Span<byte> header = stackalloc byte[7];
        Span<byte> payload = stackalloc byte[8192];
        long samples = 0;
        while (stream.Position < file.InvariantEndPosition)
        {
            token.ThrowIfCancellationRequested();
            stream.ReadExactly(header);
            int length = ((header[3] & 3) << 11) | (header[4] << 3) | (header[5] >> 5);
            if (header[0] != 0xff || (header[1] & 0xf6) != 0xf0 || length <= header.Length)
                throw new InvalidDataException();
            stream.ReadExactly(payload[..(length - header.Length)]);
            samples += 1024 * (1 + (header[6] & 3));
        }
        return TimeSpan.FromSeconds((double)samples / file.Properties.AudioSampleRate);
    }
}
