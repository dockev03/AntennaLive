using System.Globalization;
using AntennaLive.Integrations.AzuraCast;

namespace AntennaLive.App;

/// <summary>Créneau affiché de la grille H24 : horaires locaux, nature, nom, et s'il est en cours.</summary>
public sealed record H24GridRow(string Time, string Kind, string Name, bool IsNow);

/// <summary>
/// Mise en forme de la grille H24 (AZC-11, ADR-77), fonctions pures : créneaux pas encore finis, par heure de début. « En
/// cours » se lit sur les heures et pas sur <c>is_now</c> seul, qui vieillit quand la grille en mémoire n'est plus relue.
/// </summary>
internal static class H24Grid
{
    public static IReadOnlyList<H24GridRow> Rows(IReadOnlyList<AzuraCastScheduleEntry>? entries, DateTimeOffset now,
        TimeZoneInfo zone)
    {
        if (entries is null)
            return [];
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return entries.Where(entry => entry.End > now)
            .OrderBy(entry => entry.Start).ThenByDescending(entry => entry.IsStreamer)
            .Select(entry => new H24GridRow(
                Hour(entry.Start, today, zone) + " - " + Hour(entry.End, today, zone),
                entry.IsStreamer ? AzuraCastText.GridDj : AzuraCastText.GridPlaylist,
                entry.Name, entry.Start <= now || entry.IsNow))
            .ToList();
    }

    /// <summary>Ligne du pied : tous les créneaux en cours, puis le prochain. Null : grille jamais lue.</summary>
    public static string Summary(IReadOnlyList<H24GridRow>? rows, bool failed)
    {
        if (rows is null)
            return failed ? AzuraCastText.GridUnavailable : "";
        string current = string.Join(", ", rows.Where(row => row.IsNow).Select(Label));
        var next = rows.FirstOrDefault(row => !row.IsNow);
        string upcoming = next is null ? "" : string.Format(AzuraCastText.GridNext, Label(next));
        string text = current.Length == 0 ? upcoming : upcoming.Length == 0 ? current : current + " · " + upcoming;
        return string.Format(AzuraCastText.GridFooter, text.Length == 0 ? AzuraCastText.GridEmpty : text);
    }

    private static string Label(H24GridRow row) => row.Name + " (" + row.Time + ")";

    private static string Hour(DateTimeOffset value, DateTime today, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(value, zone);
        string hour = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.Date == today ? hour : local.ToString("dd/MM ", CultureInfo.InvariantCulture) + hour;
    }
}
