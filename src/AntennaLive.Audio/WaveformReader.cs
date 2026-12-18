using AntennaLive.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

/// <summary>
/// Crêtes fines d'un fichier pour l'éditeur de marqueurs (MED-08) : une case par milliseconde, avec le même
/// rééchantillonnage que l'analyse, donc la même durée. Calculées à la demande pour un seul titre, hors du thread audio
/// du programme, au lieu de grossir la base de toute la médiathèque.
/// </summary>
public static class WaveformReader
{
    private const int FramesPerBin = Player.SampleRate / 1000;

    public static Task<WaveformPeaks> ReadAsync(string path, CancellationToken token) =>
        Task.Run(() => Read(path, token), token);

    private static WaveformPeaks Read(string path, CancellationToken token)
    {
        using var reader = DecodedTrack.OpenReader(path);
        var source = reader.ToSampleProvider();
        int channels = source.WaveFormat.Channels;
        if (channels is not (1 or 2))
            throw new NotSupportedException("Waveform expects mono or stereo.");
        if (source.WaveFormat.SampleRate != Player.SampleRate)
            source = new WdlResamplingSampleProvider(source, Player.SampleRate);

        var samples = new float[FramesPerBin * channels * 64];
        var min = new List<sbyte>();
        var max = new List<sbyte>();
        float low = 0;
        float high = 0;
        int framesInBin = 0;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = source.Read(samples);
            if (read == 0)
                break;

            for (int i = 0; i + channels <= read; i += channels)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    float sample = samples[i + channel];
                    if (!float.IsFinite(sample))
                        throw new InvalidDataException("Non-finite audio sample.");
                    low = Math.Min(low, sample);
                    high = Math.Max(high, sample);
                }
                if (++framesInBin == FramesPerBin)
                    Flush();
            }
        }
        if (framesInBin > 0)
            Flush();
        if (min.Count == 0)
            throw new InvalidDataException("Empty audio stream.");

        return new(min.ToArray(), max.ToArray(), WaveformPeaks.FineBin);

        void Flush()
        {
            min.Add(Quantize(low));
            max.Add(Quantize(high));
            low = 0;
            high = 0;
            framesInBin = 0;
        }
    }

    private static sbyte Quantize(float value) => (sbyte)Math.Round(Math.Clamp(value, -1f, 1f) * sbyte.MaxValue);
}
