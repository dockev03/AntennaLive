namespace AntennaLive.Audio;

/// <summary>
/// Master tempo (AUD-19) : corrige la hauteur que le varispeed (AUD-16) déplacera, sans changer le nombre de trames.
/// WSOLA écrit dans le projet (question ouverte 7) : des grains de <see cref="Grain"/> trames, recouvrement de moitié
/// (fenêtre de Hann), lus chacun au rythme 1 / vitesse autour de la même position du titre, et posés là où ils
/// ressemblent le plus à la suite du grain précédent (±<see cref="Search"/> trames). La trame t de la sortie reste la
/// trame t du titre : cues, fondus, grille et calage (ADR-73) restent justes. À la vitesse 1, la sortie est la copie exacte
/// de l'entrée. Thread de décodage seulement, jamais dans le callback : toute la mémoire est réservée au constructeur.
/// </summary>
internal sealed class PitchCorrector
{
    public const int Grain = 2048;
    public const int Hop = Grain / 2;
    public const int Search = 256;

    /// <summary>Plus grand rapport de hauteur (1 / 0,92) : fixe l'avance de lecture nécessaire.</summary>
    private const double MaxRatio = 1 / Varispeed.Minimum;
    private const int Lookahead = (int)(Grain * (1 + MaxRatio) / 2) + Search + 4;
    private const int Chunk = 1024;
    private const int RingFrames = 8192;
    private const int Mask = RingFrames - 1;
    // Corrélation sur une trame sur quatre du recouvrement : assez pour trouver la phase, quatre fois moins de calcul.
    private const int Stride = 4;

    private static readonly float[] Window = CreateWindow();

    private readonly float[] ring = new float[2 * RingFrames];
    private readonly float[] head = new float[2 * Hop];
    private readonly float[] tail = new float[2 * Hop];
    // Suite du grain précédent, voie gauche puis droite : corréler les deux voies séparément tient aussi un son en
    // opposition de phase, dont la somme mono serait nulle.
    private readonly float[] target = new float[2 * (Hop / Stride)];
    private readonly int[] steps = new int[Hop / Stride];

    private long input;
    private long output;
    private bool ended;
    // Grain précédent : identité (copie de l'entrée) ou lu à partir de previousStart au rythme previousRatio.
    private bool previousIdentity;
    private double previousStart;
    private double previousRatio;

    public PitchCorrector() => Reset();

    /// <summary>Toutes les trames reçues sont sorties après <see cref="Finish"/>.</summary>
    public bool Drained => ended && output >= input;

    /// <summary>Plus grand nombre d'échantillons qu'un appel à <see cref="Process"/> écrit en plus de son entrée.</summary>
    public const int MaxExtraSamples = 2 * Hop;

    public void Reset()
    {
        input = output = 0;
        ended = false;
        previousIdentity = true;
        previousStart = -Hop;
        previousRatio = 1;
    }

    /// <summary>
    /// Ajoute l'entrée (stéréo entrelacé) et écrit dans <paramref name="destination"/> les trames déjà corrigées, au
    /// plus l'entrée plus <see cref="MaxExtraSamples"/>. <paramref name="speed"/> est la vitesse à laquelle ces trames
    /// seront jouées. Rend le nombre d'échantillons écrits.
    /// </summary>
    public int Process(ReadOnlySpan<float> source, Span<float> destination, double speed)
    {
        if (destination.Length < source.Length + MaxExtraSamples)
            throw new ArgumentException("Destination too small.", nameof(destination));
        double ratio = Ratio(speed);
        int written = 0;
        while (!source.IsEmpty)
        {
            int count = Math.Min(source.Length, 2 * Chunk);
            Push(source[..count]);
            source = source[count..];
            written += Emit(destination[written..], ratio);
        }
        return written;
    }

    /// <summary>Fin de l'entrée : la suite se lit avec <see cref="Flush"/>.</summary>
    public void Finish() => ended = true;

    /// <summary>Après <see cref="Finish"/>, écrit au plus <paramref name="destination"/> des dernières trames.</summary>
    public int Flush(Span<float> destination, double speed) => Emit(destination, Ratio(speed));

    private static double Ratio(double speed)
    {
        if (!double.IsFinite(speed) || speed == 1)
            return 1;
        return 1 / Math.Clamp(speed, Varispeed.Minimum, Varispeed.Maximum);
    }

    private void Push(ReadOnlySpan<float> source)
    {
        for (int i = 0; i + 1 < source.Length; i += 2)
        {
            int slot = (int)(input & Mask);
            ring[2 * slot] = source[i];
            ring[2 * slot + 1] = source[i + 1];
            input++;
        }
    }

    // Rend autant de pas entiers que l'entrée le permet, sans jamais dépasser la place offerte.
    private int Emit(Span<float> destination, double ratio)
    {
        int written = 0;
        while (output < input && (ended || input >= output + Lookahead))
        {
            int frames = (int)Math.Min(Hop, input - output);
            if (destination.Length - written < 2 * frames)
                break;
            Step(destination.Slice(written, 2 * frames), ratio);
            written += 2 * frames;
        }
        return written;
    }

    // Un pas : la seconde moitié du grain précédent plus la première du grain qui commence en sortie à « output ».
    private void Step(Span<float> destination, double ratio)
    {
        long origin = output;
        int frames = destination.Length / 2;
        bool identity = ratio == 1;
        if (identity && previousIdentity)
        {
            for (int n = 0; n < frames; n++)
            {
                destination[2 * n] = Sample(origin + n, 0);
                destination[2 * n + 1] = Sample(origin + n, 1);
            }
        }
        else
        {
            double start = identity ? origin : Place(origin, ratio);
            for (int n = 0; n < frames; n++)
            {
                float left;
                float right;
                if (previousIdentity)
                {
                    float w = Window[Hop + n];
                    left = w * Sample(origin + n, 0);
                    right = w * Sample(origin + n, 1);
                }
                else
                {
                    left = tail[2 * n];
                    right = tail[2 * n + 1];
                }
                if (identity)
                {
                    left += Window[n] * Sample(origin + n, 0);
                    right += Window[n] * Sample(origin + n, 1);
                }
                else
                {
                    double position = start + n * ratio;
                    left += Window[n] * Cubic(position, 0);
                    right += Window[n] * Cubic(position, 1);
                }
                destination[2 * n] = left;
                destination[2 * n + 1] = right;
            }
            if (!identity)
            {
                for (int n = 0; n < Hop; n++)
                {
                    double position = start + (Hop + n) * ratio;
                    float w = Window[Hop + n];
                    tail[2 * n] = w * Cubic(position, 0);
                    tail[2 * n + 1] = w * Cubic(position, 1);
                }
            }
            previousStart = start;
        }
        previousIdentity = identity;
        previousRatio = ratio;
        if (identity)
            previousStart = origin;
        output += frames;
    }

    // Début du grain dans l'entrée : centré sur la même position du titre, décalé de ±Search vers la meilleure ressemblance
    // avec la suite naturelle du grain précédent (corrélation normalisée, à égalité le plus petit décalage).
    private double Place(long origin, double ratio)
    {
        double nominal = origin + Grain * (1 - ratio) / 2;
        long floor = (long)Math.Floor(nominal);
        double fraction = nominal - floor;
        int count = steps.Length;
        for (int i = 0; i < count; i++)
        {
            int n = i * Stride;
            double continuation = previousIdentity ? origin + n : previousStart + (Hop + n) * previousRatio;
            target[2 * i] = Linear(continuation, 0);
            target[2 * i + 1] = Linear(continuation, 1);
            steps[i] = (int)(fraction + n * ratio);
        }

        // Recherche grossière un décalage sur deux (du plus petit au plus grand), puis affinage autour du meilleur.
        int best = 0;
        double bestScore = double.NegativeInfinity;
        for (int k = 0; k <= Search; k++)
        {
            int offset = (k & 1) == 0 ? k : -(k + 1);
            double score = Score(floor + offset, count);
            if (score > bestScore + 1e-12)
            {
                bestScore = score;
                best = offset;
            }
        }
        int coarse = best;
        foreach (int offset in (ReadOnlySpan<int>)[coarse - 1, coarse + 1])
        {
            if (Math.Abs(offset) <= Search && Score(floor + offset, count) is var score && score > bestScore + 1e-12)
            {
                bestScore = score;
                best = offset;
            }
        }
        return nominal + best;
    }

    // Corrélation normalisée du grain candidat avec la suite du grain précédent.
    private double Score(long first, int count)
    {
        double dot = 0;
        double energy = 1e-9;
        for (int i = 0; i < count; i++)
        {
            long frame = first + steps[i];
            float left = Sample(frame, 0);
            float right = Sample(frame, 1);
            dot += target[2 * i] * left + target[2 * i + 1] * right;
            energy += left * left + right * right;
        }
        return dot / Math.Sqrt(energy);
    }

    private float Sample(long frame, int channel) =>
        frame < 0 || frame >= input || frame <= input - RingFrames ? 0 : ring[2 * (int)(frame & Mask) + channel];

    private float Linear(double position, int channel)
    {
        long i = (long)Math.Floor(position);
        float f = (float)(position - i);
        float a = Sample(i, channel);
        return a + f * (Sample(i + 1, channel) - a);
    }

    // Catmull-Rom sur quatre trames, comme le varispeed.
    private float Cubic(double position, int channel)
    {
        long i = (long)Math.Floor(position);
        float t = (float)(position - i);
        float p0 = Sample(i - 1, channel);
        float p1 = Sample(i, channel);
        float p2 = Sample(i + 1, channel);
        float p3 = Sample(i + 2, channel);
        return p1 + 0.5f * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0)));
    }

    // Hann périodique : deux moitiés qui se recouvrent font exactement 1.
    private static float[] CreateWindow()
    {
        var window = new float[Grain];
        for (int n = 0; n < Grain; n++)
            window[n] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * n / Grain));
        return window;
    }
}
