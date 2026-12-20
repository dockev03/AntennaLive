using System.Text.Json.Serialization;

namespace AntennaLive.Audio;

/// <summary>
/// Limiteur de sécurité (AUD-13). Plafond en dBFS, relâchement en millisecondes (constante de temps).
/// Désactivé, le son garde le même retard : l'activer ou le couper ne fait pas de saut.
/// </summary>
public sealed record LimiterSettings(bool Enabled = true, double CeilingDb = -1, int ReleaseMs = 100)
{
    public const double MinCeilingDb = -6;
    public const double MaxCeilingDb = 0;
    public const int MinReleaseMs = 10;
    public const int MaxReleaseMs = 1000;

    [JsonIgnore]
    public bool IsValid => double.IsFinite(CeilingDb) && CeilingDb is >= MinCeilingDb and <= MaxCeilingDb &&
        ReleaseMs is >= MinReleaseMs and <= MaxReleaseMs;
}

/// <summary>
/// Plus forte réduction de gain du limiteur depuis le dernier relevé (AUD-13). Le rendu écrit, l'interface relève et
/// remet à zéro, comme <see cref="LevelMeter"/>. Ni verrou ni allocation côté rendu.
/// </summary>
public sealed class LimiterReduction
{
    private const int None = 0x3F800000; // 1f
    private int packed = None;

    /// <summary>Gain le plus bas appliqué depuis le dernier relevé : 1 = aucune réduction.</summary>
    public float Take() => BitConverter.Int32BitsToSingle(Interlocked.Exchange(ref packed, None));

    internal void Add(float gain)
    {
        int before = Volatile.Read(ref packed);
        while (gain < BitConverter.Int32BitsToSingle(before))
        {
            int seen = Interlocked.CompareExchange(ref packed, BitConverter.SingleToInt32Bits(gain), before);
            if (seen == before)
                return;
            before = seen;
        }
    }

    /// <summary>Réduction en dB, positive : 0 sans réduction.</summary>
    public static double ToDecibels(float gain) => gain is > 0 and < 1 ? -20 * Math.Log10(gain) : 0;
}

/// <summary>
/// Limiteur de crête à anticipation (AUD-13), une instance par sortie et un seul thread de rendu.
/// Chaque paire stéréo a son gain, commun à ses deux voies pour garder l'image. Le son est retardé de
/// <see cref="LookaheadFrames"/> trames : le gain descend avant la crête au lieu de l'écrêter.
/// Méthode : gain requis par trame (plafond / crête), minimum glissant sur la fenêtre, puis moyenne glissante sur la
/// même fenêtre. Chaque crête est ainsi couverte par une rampe qui l'atteint exactement à son passage. Le relâchement
/// remonte ensuite le gain sans jamais dépasser cette enveloppe.
/// Toute la mémoire est réservée au constructeur : <see cref="Process"/> n'alloue rien et ne prend aucun verrou.
/// </summary>
internal sealed class OutputLimiter
{
    /// <summary>1 ms à 48 kHz.</summary>
    public const int LookaheadFrames = Player.SampleRate / 1000;

    public static readonly TimeSpan Delay = TimeSpan.FromSeconds((double)LookaheadFrames / Player.SampleRate);

    private const int Window = LookaheadFrames + 1;

    private readonly PairState[] pairs;
    private readonly LimiterReduction reduction;
    private volatile Parameters? parameters;

    public OutputLimiter(int pairCount, LimiterReduction reduction)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pairCount, 1);
        pairs = new PairState[pairCount];
        for (int i = 0; i < pairs.Length; i++)
            pairs[i] = new PairState();
        this.reduction = reduction;
    }

    /// <summary>Nul tant que rien n'est configuré : la sortie passe alors sans retard ni traitement.</summary>
    public LimiterSettings? Settings => parameters?.Settings;

    /// <summary>Depuis n'importe quel thread. Le nouveau plafond s'applique entièrement après le retard d'anticipation.</summary>
    public void Configure(LimiterSettings settings)
    {
        if (!settings.IsValid)
            throw new ArgumentOutOfRangeException(nameof(settings));
        parameters = new Parameters(settings);
    }

    /// <summary>Oublie le son retardé et les gains. Seulement quand aucun rendu n'est en cours (sortie arrêtée).</summary>
    public void Reset()
    {
        foreach (var pair in pairs)
            pair.Reset();
    }

    /// <summary>Traite <paramref name="interleaved"/> sur place ; <paramref name="stride"/> = 2 × nombre de paires.</summary>
    public void Process(Span<float> interleaved, int stride)
    {
        if (parameters is not { } current)
            return;
        int count = Math.Min(pairs.Length, stride / 2);
        float lowest = 1f;
        for (int pair = 0; pair < count; pair++)
        {
            float low = pairs[pair].Process(interleaved, pair * 2, stride, current);
            if (low < lowest)
                lowest = low;
        }
        if (current.Settings.Enabled && lowest < 1f)
            reduction.Add(lowest);
    }

    private sealed class Parameters
    {
        public Parameters(LimiterSettings settings)
        {
            Settings = settings;
            Ceiling = (float)Math.Pow(10, settings.CeilingDb / 20);
            Release = (float)(1 - Math.Exp(-1000.0 / (settings.ReleaseMs * (double)Player.SampleRate)));
        }

        public LimiterSettings Settings { get; }
        public float Ceiling { get; }

        /// <summary>Part de l'écart comblée à chaque trame pendant le relâchement.</summary>
        public float Release { get; }
    }

    private sealed class PairState
    {
        private readonly float[] delay = new float[LookaheadFrames * 2];
        private readonly float[] box = new float[Window];
        private readonly long[] minFrames = new long[Window];
        private readonly float[] minValues = new float[Window];
        private int delaySlot;
        private int boxSlot;
        private double boxSum;
        private int minHead;
        private int minCount;
        private long frame;
        private float gain;

        public PairState() => Reset();

        public void Reset()
        {
            Array.Clear(delay);
            Array.Fill(box, 1f);
            boxSum = Window;
            delaySlot = boxSlot = minHead = minCount = 0;
            frame = 0;
            gain = 1f;
        }

        // Renvoie le gain le plus bas appliqué dans ce bloc.
        public float Process(Span<float> samples, int offset, int stride, Parameters parameters)
        {
            float ceiling = parameters.Ceiling;
            float release = parameters.Release;
            bool enabled = parameters.Settings.Enabled;
            float lowest = 1f;
            for (int index = offset; index + 1 < samples.Length; index += stride)
            {
                float left = samples[index];
                float right = samples[index + 1];
                float peak = MathF.Max(MathF.Abs(left), MathF.Abs(right));
                float required = peak > ceiling ? ceiling / peak : 1f;

                // Minimum glissant sur les Window dernières trames (file monotone, capacité Window).
                while (minCount > 0 && minValues[(minHead + minCount - 1) % Window] >= required)
                    minCount--;
                int tail = (minHead + minCount) % Window;
                minFrames[tail] = frame;
                minValues[tail] = required;
                minCount++;
                if (frame - minFrames[minHead] >= Window)
                {
                    minHead = (minHead + 1) % Window;
                    minCount--;
                }
                float held = minValues[minHead];

                // Moyenne glissante du minimum : la rampe atteint le gain requis à la trame de la crête.
                boxSum += held - box[boxSlot];
                box[boxSlot] = held;
                if (++boxSlot == Window)
                {
                    // Recalcul exact une fois par fenêtre : la somme courante ne dérive pas.
                    boxSlot = 0;
                    double sum = 0;
                    foreach (float value in box)
                        sum += value;
                    boxSum = sum;
                }
                float envelope = (float)(boxSum / Window);
                gain = envelope < gain ? envelope : gain + (envelope - gain) * release;
                frame++;

                float delayedLeft = delay[delaySlot];
                float delayedRight = delay[delaySlot + 1];
                delay[delaySlot] = left;
                delay[delaySlot + 1] = right;
                delaySlot = delaySlot + 2 == delay.Length ? 0 : delaySlot + 2;

                if (enabled)
                {
                    if (gain < lowest)
                        lowest = gain;
                    samples[index] = Math.Clamp(delayedLeft * gain, -1f, 1f);
                    samples[index + 1] = Math.Clamp(delayedRight * gain, -1f, 1f);
                }
                else
                {
                    samples[index] = delayedLeft;
                    samples[index + 1] = delayedRight;
                }
            }
            return lowest;
        }
    }
}
