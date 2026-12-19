using NAudio.Wave;

namespace AntennaLive.Audio;

public sealed record AudioFileInfo(TimeSpan Duration, int SampleRate, int Channels);

public static class AudioFileProbe
{
    // Called on the import worker. Use the same input readers and sample conversion as the studio.
    public static AudioFileInfo Read(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var reader = DecodedTrack.OpenReader(path);
        var source = reader.ToSampleProvider();
        int channels = source.WaveFormat.Channels;
        int sampleRate = source.WaveFormat.SampleRate;
        if (channels is not (1 or 2) || sampleRate <= 0)
            throw new NotSupportedException();

        long samples = 0;
        var buffer = new float[8192];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = source.Read(buffer.AsSpan());
            if (read == 0)
                break;
            foreach (float sample in buffer.AsSpan(0, read))
                if (!float.IsFinite(sample))
                    throw new InvalidDataException();
            samples += read;
        }

        if (reader is WaveFileReader && samples / channels < reader.Length / reader.WaveFormat.BlockAlign)
            throw new EndOfStreamException();
        if (samples == 0 || samples % channels != 0)
            throw new InvalidDataException();

        return new(TimeSpan.FromSeconds((double)samples / channels / sampleRate), sampleRate, channels);
    }
}
