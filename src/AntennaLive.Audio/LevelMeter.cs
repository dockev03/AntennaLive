namespace AntennaLive.Audio;

/// <summary>Crêtes gauche et droite, en valeur absolue : 1 = pleine échelle, plus de 1 = dépassement.</summary>
public readonly record struct StereoPeak(float Left, float Right)
{
    public float Max => MathF.Max(Left, Right);
}

/// <summary>
/// Niveau de sortie (AUD-08). Le rendu ajoute la crête de chaque bloc, l'interface relève et remet à zéro : aucune crête
/// n'est perdue entre deux affichages. Un seul lecteur par instance. Ni verrou ni allocation côté rendu.
/// </summary>
public sealed class LevelMeter
{
    // Deux float dans un long : les deux voies changent ensemble.
    private long packed;

    public StereoPeak Take() => Unpack(Interlocked.Exchange(ref packed, 0));

    internal void Add(ReadOnlySpan<float> stereo)
    {
        float left = 0, right = 0;
        for (int i = 0; i + 1 < stereo.Length; i += 2)
        {
            // La comparaison écarte aussi NaN.
            float l = MathF.Abs(stereo[i]);
            float r = MathF.Abs(stereo[i + 1]);
            if (l > left)
                left = l;
            if (r > right)
                right = r;
        }
        if (left == 0 && right == 0)
            return;

        // Le seul concurrent est le relevé de l'interface, 30 fois par seconde : au plus une reprise en pratique.
        long before = Volatile.Read(ref packed);
        while (true)
        {
            var held = Unpack(before);
            long after = Pack(new(MathF.Max(held.Left, left), MathF.Max(held.Right, right)));
            long seen = Interlocked.CompareExchange(ref packed, after, before);
            if (seen == before)
                return;
            before = seen;
        }
    }

    private static long Pack(StereoPeak peak) =>
        (long)BitConverter.SingleToUInt32Bits(peak.Left) << 32 | BitConverter.SingleToUInt32Bits(peak.Right);

    private static StereoPeak Unpack(long value) =>
        new(BitConverter.UInt32BitsToSingle((uint)(value >>> 32)), BitConverter.UInt32BitsToSingle((uint)value));
}
