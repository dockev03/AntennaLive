using AntennaLive.Integrations.AzuraCast;

namespace AntennaLive.App;

/// <summary>
/// Heure de reprise du H24 affichée au pied « REPREND À » (AZC-05, ADR-38), lue dans la grille AzuraCast. Fonction pure,
/// l'appelant fournit l'heure. Seuls les créneaux de DJ (« streamer ») comptent : le H24 reprend à leur fin.
/// <list type="number">
/// <item>Un créneau en cours (annoncé en cours, ou commencé et pas fini) : sa fin ; s'il y en a plusieurs, la plus tardive.</item>
/// <item>Sinon le prochain créneau qui commence dans les <see cref="Horizon"/> : sa fin.</item>
/// <item>Sinon aucune heure.</item>
/// </list>
/// </summary>
internal static class H24Resume
{
    internal static readonly TimeSpan Horizon = TimeSpan.FromHours(2);

    public static DateTimeOffset? Find(IReadOnlyList<AzuraCastScheduleEntry>? entries, DateTimeOffset now)
    {
        if (entries is null)
            return null;
        DateTimeOffset? ongoing = null;
        AzuraCastScheduleEntry? upcoming = null;
        foreach (var entry in entries)
        {
            if (!entry.IsStreamer || entry.End <= now)
                continue;
            if (entry.IsNow || entry.Start <= now)
            {
                if (ongoing is not { } end || entry.End > end)
                    ongoing = entry.End;
            }
            else if (entry.Start - now <= Horizon && (upcoming is null || entry.Start < upcoming.Start))
            {
                upcoming = entry;
            }
        }
        return ongoing ?? upcoming?.End;
    }
}
