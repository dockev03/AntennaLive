namespace AntennaLive.Audio;

/// <summary>
/// Varispeed (AUD-16) : lit le titre plus vite ou plus lentement, tempo et hauteur ensemble, comme le pitch d'une
/// platine. Interpolation cubique sur quatre trames (Catmull-Rom), position fractionnaire. Thread du rendu seulement :
/// toute la mémoire est réservée au constructeur.
/// </summary>
internal sealed class Varispeed
{
    public const double Minimum = 0.92;
    public const double Maximum = 1.08;

    /// <summary>Retour à 0 : pas légèrement plus rapide, le temps que la phase retombe sur une trame entière (au plus 10 ms).</summary>
    private const double Realign = 0.002;

    private const int FifoFrames = 256;

    private readonly float[] fifo = new float[2 * FifoFrames];
    private int fifoStart;
    private int fifoCount;
    // Quatre trames : la précédente, celle de la tête de lecture, puis deux à venir.
    private readonly float[] history = new float[8];
    private int priming;
    private double fraction;
    // Trames que ce bloc doit encore lire : jamais plus, pour qu'un fondu posé au bloc suivant les trouve encore à lire.
    private long budget;

    public bool Active { get; private set; }

    /// <summary>Vitesse appliquée à la fin du dernier bloc rendu (1 = vitesse d'origine).</summary>
    public double Speed { get; private set; } = 1;

    /// <summary>Trames du titre déjà lues dans le tampon du décodeur (position des fondus et du titre sortant).</summary>
    private long SourceFrames { get; set; }

    public static double Clamp(double speed) =>
        double.IsFinite(speed) ? Math.Round(Math.Clamp(speed, Minimum, Maximum), 3) : 1;

    public void Reset()
    {
        Active = false;
        Speed = 1;
        fraction = 0;
        fifoStart = fifoCount = 0;
        priming = 0;
    }

    /// <summary>Prend le relais du rendu direct : la trame précédente est la dernière jouée.</summary>
    public void Begin(long position, float left, float right, double speed)
    {
        Active = true;
        Speed = speed; // Une vitesse choisie avant le départ s'applique d'emblée, sans glissement depuis 1.
        fraction = 0;
        fifoStart = fifoCount = 0;
        SourceFrames = position;
        history.AsSpan().Clear();
        history[6] = left;
        history[7] = right;
        priming = 3;
    }

    /// <summary>
    /// Rend au plus <paramref name="output"/>.Length / 2 trames. <paramref name="position"/> est l'indice de la trame
    /// sous la tête de lecture : le rendu s'arrête avant <paramref name="stopAt"/>. Rend le nombre d'échantillons écrits.
    /// </summary>
    public int Render(Span<float> output, double target, ref long position, long stopAt, PcmBuffer pcm,
        Transition transition, DecodedTrack track, ref bool supplied, out bool starved)
    {
        starved = false;
        int frames = output.Length / 2;
        double start = Speed;
        int written = 0;
        budget = priming + (long)Math.Ceiling(fraction + frames * Math.Max(Math.Max(start, target), 1 + Realign));
        for (int i = 0; i < frames; i++)
        {
            while (priming > 0)
            {
                if (!Shift(pcm, transition, track, ref supplied))
                {
                    starved = true;
                    return written;
                }
                priming--;
            }
            // Un tampon vide au bloc précédent a pu laisser la tête de lecture en retard.
            if (!Advance(ref position, pcm, transition, track, ref supplied))
            {
                starved = true;
                return written;
            }
            if (position >= stopAt)
                break;

            float t = (float)fraction;
            output[2 * i] = Interpolate(history[0], history[2], history[4], history[6], t);
            output[2 * i + 1] = Interpolate(history[1], history[3], history[5], history[7], t);
            written += 2;

            double speed = start + (target - start) * (i + 1) / frames;
            if (speed == 1 && fraction != 0)
            {
                // La partie fractionnaire passe 1 : la phase retombe sur une trame, la sortie redevient la copie exacte.
                double next = fraction + 1 + Realign;
                fraction = next >= 2 ? 2 : next;
            }
            else
                fraction += speed;
            if (!Advance(ref position, pcm, transition, track, ref supplied))
            {
                starved = true;
                return written;
            }
        }
        Speed = target;
        return written;
    }

    private bool Advance(ref long position, PcmBuffer pcm, Transition transition, DecodedTrack track, ref bool supplied)
    {
        while (fraction >= 1)
        {
            if (!Shift(pcm, transition, track, ref supplied))
                return false;
            fraction -= 1;
            position++;
        }
        return true;
    }

    /// <summary>
    /// Un fondu de sortie vient d'être posé à <paramref name="position"/> (la tête de lecture) : les trames déjà lues
    /// d'avance avaient pris le gain plein, elles prennent maintenant celui du fondu.
    /// </summary>
    public void ApplyRelease(Transition transition, long position)
    {
        if (!Active || priming > 0)
            return;
        for (int frame = 2; frame < 4; frame++)
        {
            float gain = transition.ReleaseGainAt(position + frame - 1);
            history[2 * frame] *= gain;
            history[2 * frame + 1] *= gain;
        }
        for (int i = 0; i < fifoCount; i++)
        {
            float gain = transition.ReleaseGainAt(position + 3 + i);
            fifo[2 * (fifoStart + i)] *= gain;
            fifo[2 * (fifoStart + i) + 1] *= gain;
        }
    }

    // Catmull-Rom, écrit pour rendre p1 exactement quand t vaut 0.
    private static float Interpolate(float p0, float p1, float p2, float p3, float t) =>
        p1 + 0.5f * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0)));

    private bool Shift(PcmBuffer pcm, Transition transition, DecodedTrack track, ref bool supplied)
    {
        if (fifoCount == 0 && !Refill(pcm, transition, track, ref supplied))
            return false;
        history.AsSpan(2).CopyTo(history);
        if (fifoCount == 0)
        {
            // Fin du titre : du silence pousse les dernières trames jusqu'à la tête de lecture.
            history[6] = history[7] = 0;
            return true;
        }
        history[6] = fifo[2 * fifoStart];
        history[7] = fifo[2 * fifoStart + 1];
        fifoStart++;
        fifoCount--;
        return true;
    }

    private bool Refill(PcmBuffer pcm, Transition transition, DecodedTrack track, ref bool supplied)
    {
        fifoStart = 0;
        int wanted = (int)Math.Clamp(budget, 1, FifoFrames);
        int read = pcm.Read(fifo.AsSpan(0, 2 * wanted)) / 2;
        budget -= read;
        if (read == 0)
            return pcm.Complete;
        supplied &= transition.Apply(track, SourceFrames, fifo.AsSpan(0, 2 * read));
        SourceFrames += read;
        fifoCount = read;
        return true;
    }
}
