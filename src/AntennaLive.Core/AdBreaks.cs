namespace AntennaLive.Core;

/// <summary>Son d'un écran publicitaire du portail : élément du plan, fichier et place dans l'écran (POR-04).</summary>
public sealed record AdBreakOrigin(Guid ItemId, Guid MediaId, int Position);

/// <summary>Qui passe un écran selon le dernier plan reçu (POR-16) ; inconnu si le portail ne le dit pas.</summary>
public enum AdBreakHolder { Unknown, Studio, H24 }

/// <summary>Raison pour laquelle un écran ne part pas (POR-16, POR-17).</summary>
public enum AdBreakRefusal
{
    None,
    /// <summary>Son heure n'est pas venue : il attend, d'autres titres peuvent passer devant.</summary>
    TooEarly,
    H24,
    NoHolder,
    /// <summary>Le portail n'a pas confirmé la prise d'antenne, ou l'antenne est rendue.</summary>
    NotConfirmed,
    MissingSound,
    UnreadableSound,
    /// <summary>Un son aura péri avant son tour.</summary>
    ExpiredSound,
    WindowClosed,
    /// <summary>Déjà commencé : un écran arrêté ne reprend pas.</summary>
    AlreadyStarted
}

/// <summary>Son d'un écran, tel qu'il est au studio.</summary>
public readonly record struct AdBreakSound(TimeSpan Duration, DateTimeOffset? ExpiresAt, bool Copied, bool Readable);

/// <summary>Règles des écrans publicitaires du conducteur (POR-04, ADR-85). Fonctions pures : l'heure est passée en argument.</summary>
public static class AdBreaks
{
    /// <summary>Un écran entre au conducteur ce temps avant son heure.</summary>
    public static readonly TimeSpan Lead = TimeSpan.FromHours(1);
    /// <summary>Atteint si peu avant son heure, un écran l'attend au lieu de laisser passer un titre entier.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Peut-il partir à <paramref name="now"/> ? Entier ou pas du tout (POR-17) : chaque son doit être copié, lisible, et
    /// encore valide à son tour.
    /// </summary>
    public static AdBreakRefusal Check(AdBreakHolder holder, bool confirmed, DateTimeOffset dueAt, DateTimeOffset windowEnd,
        IReadOnlyList<AdBreakSound> sounds, DateTimeOffset now)
    {
        if (holder != AdBreakHolder.Studio)
            return holder == AdBreakHolder.H24 ? AdBreakRefusal.H24 : AdBreakRefusal.NoHolder;
        if (now >= windowEnd)
            return AdBreakRefusal.WindowClosed;
        if (sounds.Count == 0)
            return AdBreakRefusal.MissingSound;
        var at = now > dueAt ? now : dueAt;
        foreach (var sound in sounds)
        {
            if (!sound.Copied)
                return AdBreakRefusal.MissingSound;
            if (!sound.Readable)
                return AdBreakRefusal.UnreadableSound;
            if (sound.ExpiresAt <= at)
                return AdBreakRefusal.ExpiredSound;
            at += sound.Duration;
        }
        return !confirmed ? AdBreakRefusal.NotConfirmed : now < dueAt ? AdBreakRefusal.TooEarly : AdBreakRefusal.None;
    }

    /// <summary>Vrai tant que l'écran peut entrer au conducteur ou y rester sans avoir commencé.</summary>
    public static bool IsOpen(DateTimeOffset dueAt, DateTimeOffset windowEnd, DateTimeOffset now) =>
        now >= dueAt - Lead && now < windowEnd;

    /// <summary>
    /// Heure fixe d'un écran, nulle si le conducteur daté <paramref name="airDate"/> la situerait un autre jour.
    /// </summary>
    public static FixedTime? FixedAt(DateTimeOffset dueAt, bool strict, DateOnly? airDate, DateTimeOffset now, TimeZoneInfo zone)
    {
        // À la seconde suivante : un écran ne part jamais avant son heure, même d'une fraction (POR-17).
        dueAt = new((dueAt.Ticks + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, dueAt.Offset);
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
    /// atteint avant son heure alors que d'autres lignes peuvent passer devant.
    /// </summary>
    public static int? MoveLater(RundownForecastInput input, int index, DateTimeOffset dueAt)
    {
        var schedule = input.Schedule();
        return Reached(input, schedule, index) < dueAt - Patience && Place(input, schedule, dueAt) is var later && later > index ? later : null;
    }

    /// <summary>Instant où un écran posé en <paramref name="index"/> serait atteint.</summary>
    public static DateTimeOffset Reached(RundownForecastInput input, int index) => Reached(input, input.Schedule(), index);

    private static DateTimeOffset Reached(RundownForecastInput input, RundownSchedule schedule, int index) =>
        index < input.Entries.Count ? schedule.Upcoming[index - input.Next].At : schedule.End.At;

    /// <summary>L'animateur peut-il y poser cet écran ? Seulement si son tour y vient dans sa fenêtre (POR-17).</summary>
    public static bool FitsWindow(DateTimeOffset reached, DateTimeOffset dueAt, DateTimeOffset windowEnd) =>
        reached >= dueAt - Patience && reached < windowEnd;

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
