namespace AntennaLive.Core;

/// <summary>
/// Détection du tempo (MED-20) et de la grille de temps (AUD-17), calculée hors du rendu par le worker d'analyse. Les
/// échantillons mono alimentent deux enveloppes d'attaques d'un pas de 5 ms (hausse de l'énergie en échelle
/// logarithmique) : toute la bande, et les basses sous 150 Hz pour trouver le premier temps des mesures.
/// <list type="number">
/// <item>Tempo grossier : maximum de l'autocorrélation entre 60 et 200 BPM, avec une préférence douce pour 120 BPM.</item>
/// <item>Affinage au centième : l'enveloppe repliée sur une période de temps forme le pic le plus net.</item>
/// <item>Octave : si les attaques au milieu des temps valent presque celles des temps, le tempo est double (174 lu 87) ;
/// si un temps sur deux est presque vide, il est moitié. Un tempo connu (tag, saisie) à ×2 ou ÷2 l'emporte.</item>
/// <item>Phase au pic du repli, puis premier temps de mesure : celui des quatre qui a le plus d'attaques graves.</item>
/// <item>Fiabilité : cohérence des phases mesurées par fenêtres de 8 s ; un tempo qui dérive les fait tourner.</item>
/// </list>
/// Aucun paquet, aucune allocation en dehors des enveloppes.
/// </summary>
public sealed class BpmDetector
{
    public const int HopFrames = 240;
    public const int SampleRate = 48_000;
    public const double MinBpm = 60;
    public const double MaxBpm = 200;
    private const double HopSeconds = (double)HopFrames / SampleRate;
    private const double MinSeconds = 8;
    private const double WindowSeconds = 8;
    private const double DoubleRatio = 0.8;
    private const double HalfRatio = 0.3;
    private const double HintTolerance = 0.04;

    // Une attaque compte dans le pas où l'énergie monte, en moyenne en son milieu : le centre de la case de repli
    // (Peak) en tient déjà compte.
    private const double OnsetOffsetHops = 0;

    // Passe-bas à deux pôles vers 150 Hz.
    private static readonly double BassCoefficient = 1 - Math.Exp(-2 * Math.PI * 150 / SampleRate);

    private readonly List<float> onsets = [];
    private readonly List<float> bassOnsets = [];
    private double sum;
    private double bassSum;
    private double low1;
    private double low2;
    private int count;
    private double previous = double.NaN;
    private double previousBass = double.NaN;

    /// <summary>Un échantillon mono à 48 kHz.</summary>
    public void Add(float sample)
    {
        sum += (double)sample * sample;
        low1 += BassCoefficient * (sample - low1);
        low2 += BassCoefficient * (low1 - low2);
        bassSum += low2 * low2;
        if (++count < HopFrames)
            return;

        double level = Math.Log(1 + 1e5 * sum / HopFrames);
        onsets.Add(double.IsNaN(previous) ? 0 : (float)Math.Max(0, level - previous));
        previous = level;
        double bass = Math.Log(1 + 1e5 * bassSum / HopFrames);
        bassOnsets.Add(double.IsNaN(previousBass) ? 0 : (float)Math.Max(0, bass - previousBass));
        previousBass = bass;
        sum = 0;
        bassSum = 0;
        count = 0;
    }

    /// <summary>Tempo entier en BPM, ou <c>null</c> si le morceau est trop court ou sans pulsation nette.</summary>
    public int? Estimate(double? hint = null) => Analyze(hint) is { } found ? (int)Math.Round(found.Grid.Bpm) : null;

    /// <summary>
    /// Grille de temps et fiabilité, ou <c>null</c> si le morceau est trop court ou sans pulsation nette.
    /// <paramref name="hint"/> : tempo connu (tag ou saisie), qui ne sert qu'à trancher l'octave.
    /// </summary>
    public BeatAnalysis? Analyze(double? hint = null)
    {
        if (onsets.Count * HopSeconds < MinSeconds)
            return null;

        var envelope = Smooth(onsets);
        if (CoarseBpm(envelope) is not { } coarse)
            return null;

        double period = Refine(envelope, 60 / coarse / HopSeconds);
        double phase = Peak(envelope, period, out double on, out double middle);

        if (hint is > 0 && Near(hint.Value, 2 * PeriodBpm(period)))
            period /= 2;
        else if (hint is > 0 && Near(hint.Value, PeriodBpm(period) / 2))
            phase = Peak(envelope, period *= 2, out _, out _);
        else if (hint is not > 0 || !Near(hint.Value, PeriodBpm(period)))
        {
            if (on > 0 && middle / on >= DoubleRatio && PeriodBpm(period / 2) <= MaxBpm)
                period /= 2;
            else if (PeriodBpm(period * 2) >= MinBpm)
            {
                double slowPhase = Peak(envelope, period * 2, out double strong, out double other);
                if (strong > 0 && other / strong < HalfRatio)
                {
                    period *= 2;
                    phase = slowPhase;
                }
            }
        }

        phase = Downbeat(envelope, period, phase);
        double bpm = Math.Round(PeriodBpm(period), 2);
        if (bpm is < BeatGrid.MinBpm or > BeatGrid.MaxBpm)
            return null;
        var anchor = TimeSpan.FromSeconds((phase + OnsetOffsetHops) * HopSeconds);
        return new(new BeatGrid(bpm, anchor), Math.Round(Coherence(envelope, period, phase), 3));
    }

    private static double PeriodBpm(double period) => 60 / (period * HopSeconds);

    private static bool Near(double value, double target) => Math.Abs(value / target - 1) <= HintTolerance;

    private static double? CoarseBpm(float[] smoothed)
    {
        int maxLag = (int)Math.Ceiling(2 * 60 / MinBpm / HopSeconds) + 2;
        var envelope = (float[])smoothed.Clone();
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
        return best > 0.05 ? bestBpm : null;
    }

    /// <summary>Période (en pas) dont le repli donne le pic le plus net : d'abord par 0,05 BPM, puis par 0,005.</summary>
    private static double Refine(float[] envelope, double period)
    {
        double bpm = PeriodBpm(period);
        double best = Search(envelope, bpm * 0.985, bpm * 1.015, 0.05, bpm);
        return 60 / Search(envelope, best - 0.06, best + 0.06, 0.005, best) / HopSeconds;
    }

    private static double Search(float[] envelope, double from, double to, double step, double fallback)
    {
        double best = double.MinValue;
        double found = fallback;
        for (double bpm = from; bpm <= to; bpm += step)
        {
            var folded = Fold(envelope, 60 / bpm / HopSeconds);
            double score = folded.Max() - folded.Average();
            if (score > best)
            {
                best = score;
                found = bpm;
            }
        }
        return found;
    }

    /// <summary>Moyenne de l'enveloppe par case de phase (une case par pas), lissée en cercle.</summary>
    private static double[] Fold(float[] envelope, double period)
    {
        int bins = Math.Max(4, (int)Math.Floor(period));
        var sums = new double[bins];
        var counts = new int[bins];
        double scale = bins / period;
        for (int i = 0; i < envelope.Length; i++)
        {
            double position = i - period * Math.Floor(i / period);
            int bin = Math.Min(bins - 1, (int)(position * scale));
            sums[bin] += envelope[i];
            counts[bin]++;
        }
        var folded = new double[bins];
        for (int bin = 0; bin < bins; bin++)
        {
            double Mean(int b) => counts[(b + bins) % bins] == 0 ? 0 : sums[(b + bins) % bins] / counts[(b + bins) % bins];
            folded[bin] = 0.25 * Mean(bin - 1) + 0.5 * Mean(bin) + 0.25 * Mean(bin + 1);
        }
        return folded;
    }

    /// <summary>
    /// Phase (en pas, depuis le début) du pic du repli sur <paramref name="period"/>, sa hauteur et celle d'en face,
    /// au-dessus du niveau médian.
    /// </summary>
    private static double Peak(float[] envelope, double period, out double peak, out double opposite)
    {
        var folded = Fold(envelope, period);
        int bins = folded.Length;
        int top = 0;
        for (int bin = 1; bin < bins; bin++)
            if (folded[bin] > folded[top])
                top = bin;

        var sorted = (double[])folded.Clone();
        Array.Sort(sorted);
        double floor = sorted[bins / 2];
        peak = folded[top] - floor;
        int across = top + bins / 2;
        opposite = Math.Max(folded[(across - 1) % bins], Math.Max(folded[across % bins], folded[(across + 1) % bins])) - floor;

        // Sommet de la parabole des trois cases autour du pic.
        double left = folded[(top - 1 + bins) % bins];
        double right = folded[(top + 1) % bins];
        double curvature = left - 2 * folded[top] + right;
        double shift = curvature < 0 ? Math.Clamp(0.5 * (left - right) / curvature, -0.5, 0.5) : 0;
        return (top + 0.5 + shift) * period / bins;
    }

    /// <summary>Celui des quatre temps qui porte le plus d'attaques graves (toute la bande sans basses).</summary>
    private double Downbeat(float[] envelope, double period, double phase)
    {
        var bass = Smooth(bassOnsets);
        var source = bass.Sum() > 1e-6 ? bass : envelope;
        int best = 0;
        double bestTotal = double.MinValue;
        for (int beat = 0; beat < BeatGrid.BeatsPerBar; beat++)
        {
            double total = 0;
            for (double at = phase + beat * period; at < source.Length; at += BeatGrid.BeatsPerBar * period)
            {
                int center = (int)Math.Round(at);
                float local = 0;
                for (int i = Math.Max(0, center - 2); i <= Math.Min(source.Length - 1, center + 2); i++)
                    local = Math.Max(local, source[i]);
                total += local;
            }
            if (total > bestTotal + 1e-9)
            {
                bestTotal = total;
                best = beat;
            }
        }
        return phase + best * period;
    }

    /// <summary>
    /// Cohérence (0 à 1) des phases du tempo trouvé, mesurées par fenêtres de 8 s et pondérées par leur netteté : 1
    /// pour un tempo tenu du début à la fin, beaucoup moins si le tempo dérive.
    /// </summary>
    private static double Coherence(float[] envelope, double period, double phase)
    {
        int window = (int)(WindowSeconds / HopSeconds);
        double real = 0;
        double imaginary = 0;
        double magnitudes = 0;
        for (int start = 0; start + window / 2 <= envelope.Length; start += window)
        {
            int end = Math.Min(envelope.Length, start + window);
            double mean = 0;
            for (int i = start; i < end; i++)
                mean += envelope[i];
            mean /= end - start;

            double re = 0;
            double im = 0;
            for (int i = start; i < end; i++)
            {
                double angle = 2 * Math.PI * (i - phase) / period;
                double value = envelope[i] - mean;
                re += value * Math.Cos(angle);
                im += value * Math.Sin(angle);
            }
            real += re;
            imaginary += im;
            magnitudes += Math.Sqrt(re * re + im * im);
        }
        return magnitudes <= 1e-9 ? 0 : Math.Clamp(Math.Sqrt(real * real + imaginary * imaginary) / magnitudes, 0, 1);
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
