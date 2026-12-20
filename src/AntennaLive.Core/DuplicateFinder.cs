namespace AntennaLive.Core;

public sealed record DuplicateCandidate(long Id, string? Artist, string Title, long DurationTicks, byte[]? Waveform);

[Flags]
public enum DuplicateReason
{
    None = 0,
    /// <summary>Même artiste et même titre.</summary>
    Metadata = 1,
    /// <summary>Même enregistrement : durée et forme d'onde identiques.</summary>
    Audio = 2
}

public sealed record DuplicateGroup(IReadOnlyList<long> Ids, DuplicateReason Reasons);

/// <summary>Détection des doublons de la médiathèque (MED-23), sans paquet : métadonnées et forme d'onde de l'analyse.</summary>
public static class DuplicateFinder
{
    /// <summary>Écart de durée toléré entre deux copies du même enregistrement (encodages différents).</summary>
    public static readonly TimeSpan MaxDurationGap = TimeSpan.FromSeconds(1);

    /// <summary>Corrélation minimale des formes d'onde (une case = 100 ms) pour y voir le même enregistrement.</summary>
    public const double MinCorrelation = 0.97;

    /// <summary>Moins de cases que cela (3 s) : trop court pour conclure sur la forme d'onde.</summary>
    public const int MinWaveformLength = 30;

    private const int CoarseStride = 8;
    private const double CoarseCorrelation = 0.9;

    /// <summary>Couple de titres écarté par l'utilisateur (« pas un doublon »), toujours rangé du plus petit identifiant au plus grand.</summary>
    public static (long, long) Pair(long a, long b) => a < b ? (a, b) : (b, a);

    public static IReadOnlyList<DuplicateGroup> Find(IReadOnlyList<DuplicateCandidate> items,
        IReadOnlySet<(long, long)> notDuplicates, CancellationToken token = default)
    {
        var parent = Enumerable.Range(0, items.Count).ToArray();
        var edges = new List<(int A, int B, DuplicateReason Reason)>();

        int Root(int i)
        {
            while (parent[i] != i)
                i = parent[i] = parent[parent[i]];
            return i;
        }

        void Link(int a, int b, DuplicateReason reason)
        {
            if (notDuplicates.Contains(Pair(items[a].Id, items[b].Id)))
                return;
            edges.Add((a, b, reason));
            parent[Root(a)] = Root(b);
        }

        var buckets = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < items.Count; i++)
            if (MediaIdentity.DuplicateKey(items[i].Artist, items[i].Title) is { } key)
            {
                if (!buckets.TryGetValue(key, out var bucket))
                    buckets[key] = bucket = [];
                bucket.Add(i);
            }
        foreach (var bucket in buckets.Values)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < bucket.Count; x++)
                for (int y = x + 1; y < bucket.Count; y++)
                    Link(bucket[x], bucket[y], DuplicateReason.Metadata);
        }

        var byDuration = Enumerable.Range(0, items.Count)
            .Where(i => items[i].Waveform is { Length: >= MinWaveformLength })
            .OrderBy(i => items[i].DurationTicks).ToArray();
        for (int x = 0; x < byDuration.Length; x++)
        {
            token.ThrowIfCancellationRequested();
            for (int y = x + 1; y < byDuration.Length &&
                items[byDuration[y]].DurationTicks - items[byDuration[x]].DurationTicks <= MaxDurationGap.Ticks; y++)
                if (SameRecording(items[byDuration[x]].Waveform!, items[byDuration[y]].Waveform!))
                    Link(byDuration[x], byDuration[y], DuplicateReason.Audio);
        }

        var reasons = new Dictionary<int, DuplicateReason>();
        foreach (var (a, _, reason) in edges)
            reasons[Root(a)] = reasons.GetValueOrDefault(Root(a)) | reason;
        return Enumerable.Range(0, items.Count).GroupBy(Root).Where(group => group.Count() > 1)
            .Select(group => new DuplicateGroup(group.Select(i => items[i].Id).Order().ToArray(),
                reasons.GetValueOrDefault(group.Key)))
            .OrderBy(group => group.Ids[0]).ToArray();
    }

    /// <summary>Même enregistrement : formes d'onde très corrélées, à un décalage de 100 ms près (retard d'encodeur).</summary>
    internal static bool SameRecording(byte[] a, byte[] b)
    {
        if (Math.Abs(a.Length - b.Length) > MaxDurationGap.Ticks / TimeSpan.TicksPerMillisecond / 100)
            return false;
        for (int shift = -1; shift <= 1; shift++)
            if (Correlation(a, b, shift, CoarseStride) >= CoarseCorrelation &&
                Correlation(a, b, shift, 1) >= MinCorrelation)
                return true;
        return false;
    }

    private static double Correlation(byte[] a, byte[] b, int shift, int stride)
    {
        int start = Math.Max(0, -shift);
        int end = Math.Min(a.Length, b.Length - shift);
        double sumA = 0, sumB = 0, sumAA = 0, sumBB = 0, sumAB = 0;
        int n = 0;
        for (int i = start; i < end; i += stride, n++)
        {
            double x = a[i], y = b[i + shift];
            sumA += x;
            sumB += y;
            sumAA += x * x;
            sumBB += y * y;
            sumAB += x * y;
        }
        if (n < MinWaveformLength / stride || n < 4)
            return 0;
        double varA = sumAA - sumA * sumA / n, varB = sumBB - sumB * sumB / n;
        // Une forme d'onde plate (silence, signal constant) ne prouve rien.
        if (varA < n || varB < n)
            return 0;
        return (sumAB - sumA * sumB / n) / Math.Sqrt(varA * varB);
    }
}
