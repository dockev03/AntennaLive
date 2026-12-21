namespace AntennaLive.Audio;

/// <summary>
/// Échange des basses (bass swap) d'un enchaînement calé (AUD-18) : un filtre de coupure Linkwitz-Riley d'ordre 4 sépare
/// graves et aigus, dont la somme garde un niveau plat à toutes les fréquences. Le titre entrant part sans ses basses et les
/// retrouve ; le sortant les perd au même moment. Hors fondu, aucun filtre : la sortie reste la copie du fichier. Thread du
/// rendu seulement, sans allocation.
/// </summary>
internal sealed class BassSwap
{
    /// <summary>Passage du son direct au son filtré, et retour : 20 ms, pour qu'aucun changement ne claque.</summary>
    internal const int Blend = Player.SampleRate / 50;

    // Deux sections de Butterworth d'ordre 2 en cascade, pour chaque bande et chaque voie : [bande][section][voie].
    private readonly Biquad[] low = new Biquad[4];
    private readonly Biquad[] high = new Biquad[4];
    private bool incoming;
    private long position;
    private long start;
    private long length;
    private long fade;

    public bool Active { get; private set; }

    public void Reset() => Active = false;

    /// <param name="incoming">Vrai pour le titre qui entre (basses rendues), faux pour celui qui sort (basses ôtées).</param>
    /// <param name="cutoff">Fréquence de coupure, en Hz.</param>
    /// <param name="start">Début de la bascule, en trames depuis le départ du fondu.</param>
    /// <param name="length">Durée de la bascule, en trames (0 = coupure nette).</param>
    /// <param name="fade">Fin du fondu, en trames : l'entrant retrouve ensuite le son direct.</param>
    public void Configure(bool incoming, double cutoff, long start, long length, long fade)
    {
        var lowPass = Biquad.Butterworth(cutoff, false);
        var highPass = Biquad.Butterworth(cutoff, true);
        for (int i = 0; i < low.Length; i++)
        {
            low[i] = lowPass;
            high[i] = highPass;
        }
        this.incoming = incoming;
        this.start = Math.Max(0, start);
        this.length = Math.Max(0, length);
        this.fade = Math.Max(fade, this.start + this.length);
        position = 0;
        Active = true;
    }

    /// <summary>Traite un bloc stéréo entrelacé en place.</summary>
    public void Process(Span<float> stereo)
    {
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            float bass = BassGain(position);
            float mix = Mix(position);
            for (int channel = 0; channel < 2; channel++)
            {
                float dry = stereo[i + channel];
                float lows = low[2 + channel].Run(low[channel].Run(dry));
                float highs = high[2 + channel].Run(high[channel].Run(dry));
                stereo[i + channel] = dry + mix * (highs + bass * lows - dry);
            }
            position++;
        }
        if (incoming && position >= fade + Blend)
            Active = false;
    }

    // Niveau des basses : l'entrant passe de 0 à 1 pendant la bascule, le sortant de 1 à 0.
    private float BassGain(long frame)
    {
        float progress = frame < start ? 0 : length == 0 || frame >= start + length ? 1 : (float)(frame - start) / length;
        return incoming ? progress : 1 - progress;
    }

    // Part du son filtré : le sortant y glisse en 20 ms au départ du fondu ; l'entrant en sort en 20 ms après le fondu.
    private float Mix(long frame)
    {
        if (!incoming)
            return frame >= Blend ? 1 : (float)frame / Blend;
        return frame < fade ? 1 : frame >= fade + Blend ? 0 : 1 - (float)(frame - fade) / Blend;
    }

    private struct Biquad
    {
        private float b0, b1, b2, a1, a2;
        private float z1, z2;

        // Butterworth d'ordre 2 (Q = 1/√2), formules de R. Bristow-Johnson ; deux en cascade font un Linkwitz-Riley 4.
        public static Biquad Butterworth(double cutoff, bool highPass)
        {
            double omega = 2 * Math.PI * Math.Clamp(cutoff, 20, Player.SampleRate / 4.0) / Player.SampleRate;
            double alpha = Math.Sin(omega) / Math.Sqrt(2);
            double cos = Math.Cos(omega);
            double a0 = 1 + alpha;
            double b1 = highPass ? -(1 + cos) : 1 - cos;
            double b0 = highPass ? (1 + cos) / 2 : (1 - cos) / 2;
            return new Biquad
            {
                b0 = (float)(b0 / a0),
                b1 = (float)(b1 / a0),
                b2 = (float)(b0 / a0),
                a1 = (float)(-2 * cos / a0),
                a2 = (float)((1 - alpha) / a0)
            };
        }

        // Forme directe transposée II.
        public float Run(float x)
        {
            float y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            // Après un silence, l'état décroît vers des nombres dénormalisés, très lents à calculer : les ramener à 0.
            if (Math.Abs(z1) < 1e-20f)
                z1 = 0;
            if (Math.Abs(z2) < 1e-20f)
                z2 = 0;
            return y;
        }
    }
}
