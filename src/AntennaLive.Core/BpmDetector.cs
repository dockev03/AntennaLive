namespace AntennaLive.Core;

/// <summary>
/// Détection du tempo (MED-20), calculée hors du rendu par le worker d'analyse. Les échantillons mono alimentent une
/// enveloppe d'attaques (hausse de l'énergie en échelle logarithmique, un pas de 5 ms) ; le tempo est le maximum de
/// l'autocorrélation de cette enveloppe entre 60 et 200 BPM, avec une préférence douce pour 120 BPM qui écarte les
/// demi-tempos et doubles tempos. Aucun paquet, aucune allocation en dehors de l'enveloppe.
/// </summary>
public sealed class BpmDetector
{
    public const int HopFrames = 240;
    public const int SampleRate = 48_000;
    public const double MinBpm = 60;
    public const double MaxBpm = 200;
    private const double HopSeconds = (double)HopFrames / SampleRate;
    private const double MinSeconds = 8;

    private readonly List<float> onsets = [];
    private double sum;
    private int count;
    private double previous = double.NaN;

    /// <summary>Un échantillon mono à 48 kHz.</summary>
    public void Add(float sample)
    {
        sum += (double)sample * sample;
        if (++count < HopFrames)
            return;

        double level = Math.Log(1 + 1e5 * sum / HopFrames);
        onsets.Add(double.IsNaN(previous) ? 0 : (float)Math.Max(0, level - previous));
        previous = level;
        sum = 0;
        count = 0;
    }

    /// <summary>Tempo entier en BPM, ou <c>null</c> si le morceau est trop court ou sans pulsation nette.</summary>
    public int? Estimate()
    {
        if (onsets.Count * HopSeconds < MinSeconds)
            return null;

        int maxLag = (int)Math.Ceiling(2 * 60 / MinBpm / HopSeconds) + 2;
        var envelope = Smooth(onsets);
        double mean = envelope.Average();
        for (int i = 0; i < envelope.Length; i++)
            envelope[i] -= (float)mean;

        var acf = new double[maxLag + 1];
        for (int lag = 0; lag <= maxLag; lag++)
        {
            double total = 0;
            for (int i = lag; i < envelope.Length; i++)
                total += envelope[i] * envelope[i - lag];
            acf[lag] = total / (envelope.Length - lag);
        }
        if (acf[0] <= 1e-9)
            return null;

        double best = 0;
        double bestBpm = 0;
        for (double bpm = MinBpm; bpm <= MaxBpm; bpm += 0.25)
        {
            double lag = 60 / bpm / HopSeconds;
            double score = Prior(bpm) * (At(acf, lag) + 0.5 * At(acf, 2 * lag)) / acf[0];
            if (score > best)
            {
                best = score;
                bestBpm = bpm;
            }
        }
        return best > 0.05 ? (int)Math.Round(bestBpm) : null;
    }

    private static double Prior(double bpm)
    {
        double octaves = Math.Log2(bpm / 120) / 0.7;
        return Math.Exp(-0.5 * octaves * octaves);
    }

    private static double At(double[] acf, double lag)
    {
        int low = (int)lag;
        double fraction = lag - low;
        return low + 1 >= acf.Length ? acf[^1] : acf[low] * (1 - fraction) + acf[low + 1] * fraction;
    }

    private static float[] Smooth(List<float> values)
    {
        var result = new float[values.Count];
        for (int i = 0; i < result.Length; i++)
        {
            float before = i > 0 ? values[i - 1] : 0;
            float after = i + 1 < result.Length ? values[i + 1] : 0;
            result[i] = 0.25f * before + 0.5f * values[i] + 0.25f * after;
        }
        return result;
    }
}
