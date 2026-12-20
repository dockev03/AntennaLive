namespace AntennaLive.Core;

/// <summary>Un titre du conducteur répété : départ réel, départ prévu au premier départ (ADR-33) et heure fixe éventuelle.</summary>
/// <param name="Skipped">Le titre a été sauté (une heure fixe est tombée avant son tour).</param>
public readonly record struct RehearsalLine(string Title, DateTimeOffset? Started, DateTimeOffset? Planned, FixedTime? Fixed,
    bool Skipped = false);

/// <param name="Drift">Départ réel moins départ prévu : positif si le titre est parti en retard. Nul pour le premier titre.</param>
/// <param name="FixedDrift">Départ réel moins heure fixe demandée : nul si la ligne n'a pas d'heure fixe.</param>
public readonly record struct RehearsalReportLine(string Title, DateTimeOffset? Started, TimeSpan? Drift, FixedTime? Fixed,
    TimeSpan? FixedDrift, bool Skipped);

/// <summary>Ce que la répétition a appris (CON-26, ADR-66) : écarts au prévu, aux heures fixes, durée totale.</summary>
/// <param name="Elapsed">Du premier départ à la fin de la répétition ; nul si rien n'est parti.</param>
public sealed record RehearsalReport(IReadOnlyList<RehearsalReportLine> Lines, TimeSpan? Elapsed, int Played, int Skipped,
    int NotReached)
{
    public static RehearsalReport Build(IReadOnlyList<RehearsalLine> lines, DateTimeOffset end, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(zone);
        var report = new List<RehearsalReportLine>(lines.Count);
        DateTimeOffset? first = null;
        int played = 0, skipped = 0, notReached = 0;
        foreach (var line in lines)
        {
            TimeSpan? drift = line.Started is { } started && line.Planned is { } planned ? started - planned : null;
            TimeSpan? fixedDrift = line.Started is { } at && line.Fixed is { } wanted
                ? at - RundownFixedTimes.Resolve(wanted.Time, null, at, zone) : null;
            report.Add(new(line.Title, line.Started, drift, line.Fixed, fixedDrift, line.Skipped));
            if (line.Started is { } begin)
            {
                played++;
                first = first is { } earlier && earlier <= begin ? earlier : begin;
            }
            else if (line.Skipped)
                skipped++;
            else
                notReached++;
        }
        return new(report, first is { } start ? end - start : null, played, skipped, notReached);
    }
}
