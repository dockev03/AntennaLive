using AntennaLive.Core;

namespace AntennaLive.Audio;

/// <summary>
/// Traitement par catégorie (AUD-14) : coupe-bas, présence puis compresseur, appliqués par le thread de décodage
/// d'un titre, après la normalisation et avant le tampon lu par le rendu. Le callback audio n'en voit rien.
/// Une instance par titre et par thread de décodage : aucun verrou.
/// </summary>
internal sealed class TrackProcessor
{
    private readonly Biquad? highPass;
    private readonly Biquad? presence;
    private readonly bool compress;
    private readonly float threshold;
    private readonly float slope;
    private readonly float attack;
    private readonly float release;
    // Réduction de gain lissée, en dB positifs.
    private float reduction;

    public TrackProcessor(ProcessingParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        if (!parameters.IsValid)
            throw new ArgumentOutOfRangeException(nameof(parameters));
        if (parameters.HighPassHz > 0)
            highPass = Biquad.HighPass(parameters.HighPassHz, Math.Sqrt(0.5));
        if (parameters.PresenceDb != 0)
            presence = Biquad.Peak(parameters.PresenceHz, 1, parameters.PresenceDb);
        compress = parameters.Ratio > 1;
        threshold = (float)parameters.ThresholdDb;
        slope = (float)(1 - 1 / parameters.Ratio);
        attack = Coefficient(parameters.AttackMs);
        release = Coefficient(parameters.ReleaseMs);
    }

    private static float Coefficient(int milliseconds) =>
        (float)Math.Exp(-1.0 / (milliseconds / 1000.0 * Player.SampleRate));

    /// <summary>Réduction actuelle du compresseur en dB (positive), pour les tests.</summary>
    internal float ReductionDb => reduction;

    /// <summary>Nouvelle lecture depuis le début : les filtres et le compresseur repartent à zéro.</summary>
    public void Reset()
    {
        highPass?.Reset();
        presence?.Reset();
        reduction = 0;
    }

    /// <summary>Échantillons stéréo entrelacés, traités sur place.</summary>
    public void Process(Span<float> stereo)
    {
        highPass?.Process(stereo);
        presence?.Process(stereo);
        if (!compress)
            return;
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            // Détection de crête liée : les deux voies reçoivent le même gain, l'image stéréo ne bouge pas.
            float peak = Math.Max(Math.Abs(stereo[i]), Math.Abs(stereo[i + 1]));
            float over = peak > 1e-6f ? 20 * MathF.Log10(peak) - threshold : 0;
            float wanted = over > 0 ? over * slope : 0;
            float coefficient = wanted > reduction ? attack : release;
            reduction = wanted + coefficient * (reduction - wanted);
            if (reduction > 1e-4f)
            {
                float gain = MathF.Pow(10, -reduction / 20);
                stereo[i] *= gain;
                stereo[i + 1] *= gain;
            }
        }
    }

    /// <summary>Filtre du 2e ordre (formules RBJ), un état par voie.</summary>
    private sealed class Biquad
    {
        private readonly float b0, b1, b2, a1, a2;
        private float l1, l2, r1, r2;

        private Biquad(double b0, double b1, double b2, double a1, double a2)
        {
            this.b0 = (float)b0;
            this.b1 = (float)b1;
            this.b2 = (float)b2;
            this.a1 = (float)a1;
            this.a2 = (float)a2;
        }

        public static Biquad HighPass(double hz, double q)
        {
            double w = 2 * Math.PI * hz / Player.SampleRate, alpha = Math.Sin(w) / (2 * q), cos = Math.Cos(w);
            double a0 = 1 + alpha;
            return new((1 + cos) / 2 / a0, -(1 + cos) / a0, (1 + cos) / 2 / a0, -2 * cos / a0, (1 - alpha) / a0);
        }

        public static Biquad Peak(double hz, double q, double db)
        {
            double a = Math.Pow(10, db / 40), w = 2 * Math.PI * hz / Player.SampleRate;
            double alpha = Math.Sin(w) / (2 * q), cos = Math.Cos(w), a0 = 1 + alpha / a;
            return new((1 + alpha * a) / a0, -2 * cos / a0, (1 - alpha * a) / a0, -2 * cos / a0, (1 - alpha / a) / a0);
        }

        public void Reset() => l1 = l2 = r1 = r2 = 0;

        // Forme directe transposée II.
        public void Process(Span<float> stereo)
        {
            for (int i = 0; i + 1 < stereo.Length; i += 2)
            {
                float left = stereo[i], right = stereo[i + 1];
                float outLeft = b0 * left + l1;
                l1 = b1 * left - a1 * outLeft + l2;
                l2 = b2 * left - a2 * outLeft;
                float outRight = b0 * right + r1;
                r1 = b1 * right - a1 * outRight + r2;
                r2 = b2 * right - a2 * outRight;
                stereo[i] = outLeft;
                stereo[i + 1] = outRight;
            }
        }
    }
}
