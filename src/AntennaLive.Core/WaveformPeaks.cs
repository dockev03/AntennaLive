namespace AntennaLive.Core;

/// <summary>
/// Crêtes d'un fichier (MED-08) : un minimum et un maximum signés par case, avec une pyramide de niveaux plus grossiers
/// pour dessiner sans parcourir tout le fichier. Aucune dépendance audio : l'éditeur lit des valeurs, le lecteur les produit.
/// </summary>
public sealed class WaveformPeaks
{
    /// <summary>Case des crêtes fines calculées à l'ouverture de l'éditeur.</summary>
    public static readonly TimeSpan FineBin = TimeSpan.FromMilliseconds(1);

    /// <summary>Case de la forme d'onde enregistrée en base à l'analyse (MED-07).</summary>
    public static readonly TimeSpan StoredBin = TimeSpan.FromMilliseconds(100);

    private const int Factor = 4;
    private const int TopLevelLength = 512;
    private readonly List<(sbyte[] Min, sbyte[] Max)> levels = [];

    public WaveformPeaks(sbyte[] min, sbyte[] max, TimeSpan bin)
    {
        ArgumentNullException.ThrowIfNull(min);
        ArgumentNullException.ThrowIfNull(max);
        if (min.Length != max.Length)
            throw new ArgumentException("Min and max must have the same length.");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(bin, TimeSpan.Zero);

        Bin = bin;
        levels.Add((min, max));
        while (levels[^1].Min.Length > TopLevelLength)
            levels.Add(Reduce(levels[^1]));
    }

    public TimeSpan Bin { get; }
    public int Length => levels[0].Min.Length;
    public TimeSpan Duration => TimeSpan.FromTicks(Bin.Ticks * Length);
    public bool IsEmpty => Length == 0;

    /// <summary>Forme d'onde enregistrée : un octet de crête par case, tracé de part et d'autre de l'axe.</summary>
    public static WaveformPeaks FromStored(byte[] waveform)
    {
        ArgumentNullException.ThrowIfNull(waveform);
        var max = new sbyte[waveform.Length];
        var min = new sbyte[waveform.Length];
        for (int i = 0; i < waveform.Length; i++)
        {
            int value = (waveform[i] * sbyte.MaxValue + 127) / byte.MaxValue;
            max[i] = (sbyte)value;
            min[i] = (sbyte)-value;
        }
        return new(min, max, StoredBin);
    }

    /// <summary>
    /// Remplit une colonne par pixel : colonne <c>c</c> couvre [start + c × perColumn, start + (c + 1) × perColumn[.
    /// Hors du fichier, la colonne vaut zéro. Le niveau lu est le plus fin dont la case ne dépasse pas la colonne.
    /// </summary>
    public void Columns(TimeSpan start, TimeSpan perColumn, Span<sbyte> min, Span<sbyte> max)
    {
        if (min.Length != max.Length)
            throw new ArgumentException("Min and max must have the same length.");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(perColumn, TimeSpan.Zero);

        int level = 0;
        long binTicks = Bin.Ticks;
        while (level + 1 < levels.Count && binTicks * Factor <= perColumn.Ticks)
        {
            level++;
            binTicks *= Factor;
        }

        var (levelMin, levelMax) = levels[level];
        for (int column = 0; column < min.Length; column++)
        {
            long from = start.Ticks + perColumn.Ticks * column;
            long first = FloorDiv(from, binTicks);
            long last = Math.Max(first + 1, CeilDiv(from + perColumn.Ticks, binTicks));
            first = Math.Max(first, 0);
            last = Math.Min(last, levelMin.Length);
            if (first >= last)
            {
                min[column] = 0;
                max[column] = 0;
                continue;
            }

            sbyte low = sbyte.MaxValue;
            sbyte high = sbyte.MinValue;
            for (long i = first; i < last; i++)
            {
                low = Math.Min(low, levelMin[i]);
                high = Math.Max(high, levelMax[i]);
            }
            min[column] = low;
            max[column] = high;
        }
    }

    private static (sbyte[] Min, sbyte[] Max) Reduce((sbyte[] Min, sbyte[] Max) level)
    {
        int length = (level.Min.Length + Factor - 1) / Factor;
        var min = new sbyte[length];
        var max = new sbyte[length];
        for (int i = 0; i < length; i++)
        {
            sbyte low = sbyte.MaxValue;
            sbyte high = sbyte.MinValue;
            int end = Math.Min(level.Min.Length, (i + 1) * Factor);
            for (int j = i * Factor; j < end; j++)
            {
                low = Math.Min(low, level.Min[j]);
                high = Math.Max(high, level.Max[j]);
            }
            min[i] = low;
            max[i] = high;
        }
        return (min, max);
    }

    private static long FloorDiv(long value, long divisor) => value >= 0 ? value / divisor : -CeilDiv(-value, divisor);

    private static long CeilDiv(long value, long divisor) => (value + divisor - 1) / divisor;
}
