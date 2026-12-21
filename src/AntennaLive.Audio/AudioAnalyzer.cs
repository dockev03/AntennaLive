using AntennaLive.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

public static class AudioAnalyzer
{
    private const int FramesPerStep = Player.SampleRate / 10;
    public const double DefaultSilenceThresholdDb = -50;
    private static readonly double AbsoluteGate = Math.Pow(10, (-70 + 0.691) / 10);

    public static Task<AudioAnalysis> AnalyzeAsync(string path, CancellationToken token) =>
        AnalyzeAsync(path, DefaultSilenceThresholdDb, token);

    /// <summary>Silences de bord sous <paramref name="silenceThresholdDb"/> dBFS (MED-09) et crête du fichier (MED-10).</summary>
    public static Task<AudioAnalysis> AnalyzeAsync(string path, double silenceThresholdDb, CancellationToken token) =>
        AnalyzeAsync(path, silenceThresholdDb, null, token);

    /// <param name="bpmHint">Tempo connu (saisie ou tag), qui tranche seulement l'octave de la grille (AUD-17).</param>
    public static Task<AudioAnalysis> AnalyzeAsync(string path, double silenceThresholdDb, double? bpmHint,
        CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(silenceThresholdDb, 0);
        float threshold = (float)Math.Pow(10, silenceThresholdDb / 20);
        return Task.Run(() => Analyze(path, threshold, bpmHint, token), token);
    }

    /// <summary>Tempo seul (MED-20), à la demande : une passe de décodage, sans loudness ni forme d'onde.</summary>
    public static Task<int?> DetectBpmAsync(string path, CancellationToken token) =>
        Task.Run(() =>
        {
            using var reader = DecodedTrack.OpenReader(path);
            var source = reader.ToSampleProvider();
            int channels = source.WaveFormat.Channels;
            if (channels is not (1 or 2))
                throw new NotSupportedException("Analysis expects mono or stereo.");
            if (source.WaveFormat.SampleRate != Player.SampleRate)
                source = new WdlResamplingSampleProvider(source, Player.SampleRate);

            var tempo = new BpmDetector();
            var samples = new float[FramesPerStep * channels];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = source.Read(samples);
                if (read == 0)
                    break;
                for (int i = 0; i + channels <= read; i += channels)
                    tempo.Add(channels == 1 ? samples[i] : (samples[i] + samples[i + 1]) / 2);
            }
            return tempo.Estimate();
        }, token);

    private static AudioAnalysis Analyze(string path, float silenceThreshold, double? bpmHint, CancellationToken token)
    {
        using var reader = DecodedTrack.OpenReader(path);
        var source = reader.ToSampleProvider();
        int channels = source.WaveFormat.Channels;
        if (channels is not (1 or 2))
            throw new NotSupportedException("Analysis expects mono or stereo.");
        if (source.WaveFormat.SampleRate != Player.SampleRate)
            source = new WdlResamplingSampleProvider(source, Player.SampleRate);

        var tempo = new BpmDetector();
        var samples = new float[FramesPerStep * channels];
        var filters = new KWeighting[channels];
        var waveform = new List<byte>();
        var energies = new List<double>();
        var steps = new double[4];
        int step = 0;
        long frames = 0;
        long first = -1;
        long last = -1;
        float filePeak = 0;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = 0;
            while (read < samples.Length)
            {
                int count = source.Read(samples.AsSpan(read));
                if (count == 0)
                    break;
                read += count;
            }
            if (read == 0)
                break;
            if (read % channels != 0)
                throw new InvalidDataException("Incomplete audio frame.");

            float peak = 0;
            double energy = 0;
            for (int i = 0; i < read; i += channels, frames++)
            {
                float mixed = 0;
                for (int channel = 0; channel < channels; channel++)
                {
                    float sample = samples[i + channel];
                    if (!float.IsFinite(sample))
                        throw new InvalidDataException("Non-finite audio sample.");
                    mixed += sample;
                    float magnitude = Math.Abs(sample);
                    peak = Math.Max(peak, magnitude);
                    if (magnitude >= silenceThreshold)
                    {
                        if (first < 0)
                            first = frames;
                        last = frames;
                    }

                    double filtered = filters[channel].Process(sample);
                    energy += filtered * filtered;
                }
                tempo.Add(mixed / channels);
            }

            filePeak = Math.Max(filePeak, peak);
            waveform.Add((byte)Math.Round(Math.Min(1, peak) * byte.MaxValue));
            if (read != samples.Length)
                break;

            steps[step % steps.Length] = energy;
            if (++step >= steps.Length)
            {
                double mean = (steps[0] + steps[1] + steps[2] + steps[3]) / (FramesPerStep * steps.Length);
                if (mean > AbsoluteGate)
                    energies.Add(mean);
            }
        }

        if (frames == 0)
            throw new InvalidDataException("Empty audio stream.");

        double? lufs = null;
        if (energies.Count > 0)
        {
            double gate = Math.Max(AbsoluteGate, energies.Average() / 10);
            lufs = -0.691 + 10 * Math.Log10(energies.Where(energy => energy > gate).Average());
        }

        var beats = tempo.Analyze(bpmHint);
        return new(lufs, Ticks(frames), Ticks(first < 0 ? frames : first),
            Ticks(last < 0 ? frames : frames - last - 1), waveform.ToArray(),
            filePeak > 0 ? 20 * Math.Log10(filePeak) : null,
            beats is null ? null : (int)Math.Round(beats.Grid.Bpm), beats);
    }

    private static long Ticks(long frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate).Ticks;

    // ITU-R BS.1770-5, Annex 1, Tables 1 and 2, at 48 kHz.
    private struct KWeighting
    {
        private Biquad shelf;
        private Biquad highPass;

        public double Process(double sample) => highPass.Process(
            shelf.Process(sample, 1.53512485958697, -2.69169618940638, 1.19839281085285,
                -1.69065929318241, 0.73248077421585),
            1, -2, 1, -1.99004745483398, 0.99007225036621);
    }

    private struct Biquad
    {
        private double z1;
        private double z2;

        public double Process(double input, double b0, double b1, double b2, double a1, double a2)
        {
            double output = b0 * input + z1;
            z1 = b1 * input - a1 * output + z2;
            z2 = b2 * input - a2 * output;
            return output;
        }
    }
}
