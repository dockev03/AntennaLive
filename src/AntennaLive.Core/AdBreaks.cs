namespace AntennaLive.Core;

/// <summary>Son d'un écran publicitaire du portail : élément du plan, fichier et place dans l'écran (POR-04).</summary>
public sealed record AdBreakOrigin(Guid ItemId, Guid MediaId, int Position);

/// <summary>Règles des écrans publicitaires du conducteur (POR-04, ADR-85). Fonctions pures : l'heure est passée en argument.</summary>
public static class AdBreaks
{
    /// <summary>Un écran entre au conducteur ce temps avant son heure.</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromHours(1);
    /// <summary>Un écran souple ne part jamais seul plus tôt que cela avant son heure.</summary>
    public static readonly TimeSpan EarlyLimit = TimeSpan.FromMinutes(5);

    /// <summary>Vrai tant que l'écran peut entrer au conducteur ou y rester sans avoir commencé.</summary>
    public static bool IsOpen(DateTimeOffset dueAt, DateTimeOffset windowEnd, DateTimeOffset now) =>
        now >= dueAt - Lead && now < windowEnd;

    /// <summary>
    /// Heure fixe d'un écran, nulle si le conducteur daté <paramref name="airDate"/> la situerait un autre jour.
    /// </summary>
    public static FixedTime? FixedAt(DateTimeOffset dueAt, bool strict, DateOnly? airDate, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(dueAt, zone).DateTime);
        var time = new TimeOnly(local.Hour, local.Minute, local.Second);
        return (RundownFixedTimes.Resolve(time, airDate, now, zone) - dueAt).Duration() < TimeSpan.FromSeconds(1)
            ? new FixedTime(time, strict ? FixedTimeMode.Hard : FixedTimeMode.Soft) : null;
    }

    /// <summary>
    /// Place d'un écran : devant la première ligne prévue à son heure ou après, entre les heures fixes qui l'encadrent et
    /// jamais dans un autre écran. <paramref name="input"/> décrit le conducteur sans cet écran.
    /// </summary>
    public static int Place(RundownForecastInput input, DateTimeOffset dueAt) => Place(input, input.Schedule(), dueAt);

    /// <summary>
    /// Nouvelle place d'un écran posé en <paramref name="index"/>, nulle s'il est bien placé : il ne bouge que s'il serait
    /// atteint bien avant son heure alors que d'autres lignes peuvent passer devant.
    /// </summary>
    public static int? MoveLater(RundownForecastInput input, int index, DateTimeOffset dueAt)
    {
        var schedule = input.Schedule();
        var reached = index < input.Entries.Count ? schedule.Upcoming[index - input.Next].At : schedule.End.At;
        return reached < dueAt - EarlyLimit && Place(input, schedule, dueAt) is var later && later > index ? later : null;
    }

    /// <summary>Index d'insertion ramené après l'écran si <paramref name="index"/> tombe entre deux de ses sons.</summary>
    public static int Outside(IReadOnlyList<IRundownEntry> entries, int index)
    {
        while (index > 0 && index < entries.Count && SameBlock(entries[index - 1], entries[index]))
            index++;
        return index;
    }

    public static bool SameBlock(IRundownEntry first, IRundownEntry second) =>
        first.Block is { } block && second.Block == block;

    private static int Place(RundownForecastInput input, RundownSchedule schedule, DateTimeOffset dueAt)
    {
        int first = input.Next;
        int last = input.Entries.Count;
        foreach (var point in input.Points)
        {
            if (point.At <= dueAt)
                first = Math.Max(first, point.Index + 1);
        }
        foreach (var point in input.Points)
        {
            if (point.At > dueAt && point.Index >= first)
                last = Math.Min(last, point.Index);
        }
        for (int i = Outside(input.Entries, first); i < last; i = Outside(input.Entries, i + 1))
        {
            var estimate = schedule.Upcoming[i - input.Next];
            if (!estimate.Skipped && estimate.At >= dueAt)
                return i;
        }
        return Outside(input.Entries, last);
    }
}
