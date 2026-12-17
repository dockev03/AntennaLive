namespace AntennaLive.Core;

/// <summary>Comportement d'une heure fixe (CON-14). Les valeurs sont enregistrées en base : ne pas les renuméroter.</summary>
public enum FixedTimeMode
{
    /// <summary>Part à l'heure exacte et coupe ce qui joue.</summary>
    Hard = 0,
    /// <summary>Part à la fin du titre en cours une fois l'heure passée, ou en avance s'il n'y a rien d'autre à jouer.</summary>
    Soft = 1
}

/// <summary>Heure locale à laquelle une ligne est calée.</summary>
public readonly record struct FixedTime(TimeOnly Time, FixedTimeMode Mode);

/// <summary>Heure fixe encore utile, située dans le temps réel.</summary>
/// <param name="Mode">Une heure dure manquée de trop longtemps est donnée comme souple.</param>
public readonly record struct FixedPoint(int Index, DateTimeOffset At, FixedTimeMode Mode);

/// <summary>Règles des heures fixes (CON-14, CON-15, ADR-32). Fonctions pures : l'horloge est toujours passée en argument.</summary>
public static class RundownFixedTimes
{
    /// <summary>Au-delà de ce retard, une heure dure ne coupe plus rien : elle devient souple.</summary>
    public static readonly TimeSpan LateLimit = TimeSpan.FromSeconds(10);

    /// <summary>Un conducteur daté déborde sur le lendemain jusqu'à cette heure (émission qui passe minuit).</summary>
    private static readonly TimeOnly NightEnd = new(6, 0);

    /// <summary>
    /// Instant réel d'une heure fixe. Conducteur daté : ce jour-là, ou la nuit qui suit. Sans date : l'occurrence la plus
    /// proche de <paramref name="now"/>.
    /// </summary>
    public static DateTimeOffset Resolve(TimeOnly time, DateOnly? airDate, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var first = airDate ?? today.AddDays(-1);
        int days = airDate is null ? 3 : time < NightEnd ? 2 : 1;
        var best = At(first);
        for (int i = 1; i < days; i++)
        {
            var candidate = At(first.AddDays(i));
            if ((candidate - now).Duration() < (best - now).Duration())
                best = candidate;
        }
        return best;

        DateTimeOffset At(DateOnly day)
        {
            var local = day.ToDateTime(time);
            return new(local, zone.GetUtcOffset(local));
        }
    }

    /// <summary>
    /// Heures fixes à venir ou dues, dans l'ordre du conducteur. Une heure déjà passée quand le conducteur a commencé
    /// (<paramref name="since"/>, nul s'il n'a pas commencé) est ignorée : la ligne garde simplement son rang.
    /// </summary>
    public static IReadOnlyList<FixedPoint> Points(IReadOnlyList<IRundownEntry> entries, int from, DateOnly? airDate,
        DateTimeOffset now, DateTimeOffset? since, TimeZoneInfo zone)
    {
        List<FixedPoint>? points = null;
        for (int i = from; i < entries.Count; i++)
        {
            if (entries[i].Fixed is not { } wanted)
                continue;
            var at = Resolve(wanted.Time, airDate, now, zone);
            if (at <= now && !(at > since))
                continue;
            (points ??= []).Add(new(i, at, now - at > LateLimit ? FixedTimeMode.Soft : wanted.Mode));
        }
        return points ?? (IReadOnlyList<FixedPoint>)[];
    }

    /// <summary>Première heure due dans l'ordre du conducteur, sinon la prochaine à venir.</summary>
    public static FixedPoint? Next(IReadOnlyList<FixedPoint> points, DateTimeOffset now)
    {
        FixedPoint? next = null;
        foreach (var point in points)
        {
            if (point.At <= now)
                return point;
            if (next is not { } best || point.At < best.At)
                next = point;
        }
        return next;
    }

    /// <summary>Prochaine heure dure, due depuis peu ou à venir : celle que le rendu doit tenir.</summary>
    public static FixedPoint? NextHard(IReadOnlyList<FixedPoint> points)
    {
        FixedPoint? next = null;
        foreach (var point in points)
        {
            if (point.Mode == FixedTimeMode.Hard && (next is not { } best || point.At < best.At))
                next = point;
        }
        return next;
    }

    /// <summary>Vrai si une heure vient avant celle d'une ligne placée plus haut.</summary>
    public static bool OutOfOrder(IReadOnlyList<FixedPoint> points)
    {
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].At <= points[i - 1].At)
                return true;
        }
        return false;
    }
}
