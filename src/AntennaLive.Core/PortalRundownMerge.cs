namespace AntennaLive.Core;

/// <summary>Lien d'une ligne du conducteur avec sa ligne du portail (POR-11).</summary>
/// <param name="State">Réglages de la ligne tels que chargés : une différence est un travail du studio.</param>
/// <param name="ScreenId">Écran publicitaire attendu à cette place (ligne d'attente), sinon nul.</param>
public sealed record PortalLineRef(Guid LineId, string State, Guid? ScreenId = null);

/// <summary>Ligne à venir d'un conducteur, vue par le rechargement.</summary>
/// <param name="LineId">Ligne du portail dont elle vient ; nul pour une ligne ajoutée au studio.</param>
/// <param name="Modified">Réglée autrement qu'au chargement.</param>
/// <param name="Pinned">Place tenue par le plan (écran publicitaire) : jamais comptée comme un déplacement.</param>
public sealed record PortalMergeLine<T>(T Row, Guid? LineId, bool Modified = false, bool Pinned = false);

/// <param name="Overwritten">Lignes modifiées, déplacées ou retirées au studio que ce résultat remplace.</param>
public sealed record PortalMergeResult<T>(IReadOnlyList<T> Rows, int Overwritten);

/// <summary>Rechargement d'un conducteur modifié au portail (POR-12). Fonction pure sur les lignes à venir.</summary>
public static class PortalRundownMerge
{
    /// <param name="upcoming">Lignes à venir du studio, dans l'ordre.</param>
    /// <param name="incoming">Lignes du portail ; une chronique à plusieurs sons en donne plusieurs de même identifiant.</param>
    /// <param name="loaded">Lignes du portail au dernier chargement, dans l'ordre.</param>
    /// <param name="consumed">Lignes déjà jouées : elles ne reviennent pas.</param>
    public static PortalMergeResult<T> Merge<T>(IReadOnlyList<PortalMergeLine<T>> upcoming,
        IReadOnlyList<PortalMergeLine<T>> incoming, IReadOnlyList<Guid> loaded, IReadOnlySet<Guid> consumed)
    {
        var rows = incoming.Where(line => !consumed.Contains(line.LineId!.Value)).ToList();
        var offered = rows.Select(line => line.LineId!.Value).ToHashSet();
        var present = upcoming.Select(line => line.LineId).OfType<Guid>().ToHashSet();

        int overwritten = upcoming.Count(line => line.LineId is not null && line.Modified);
        overwritten += loaded.Distinct().Count(id => offered.Contains(id) && !present.Contains(id));
        var positions = upcoming.Where(line => line is { LineId: not null, Pinned: false })
            .Select(line => IndexOf(loaded, line.LineId!.Value)).Where(index => index >= 0).ToList();
        if (positions.Zip(positions.Skip(1)).Any(pair => pair.Second < pair.First))
            overwritten++;

        // Une ligne du studio reste derrière la dernière ligne du portail qui la précédait et qui existe encore.
        var anchors = new List<Guid>();
        var placed = new Dictionary<Guid, int>();
        int atStart = 0;
        foreach (var line in upcoming)
        {
            if (line.LineId is { } id)
            {
                anchors.Add(id);
                continue;
            }
            int anchor = -1;
            for (int i = anchors.Count - 1; i >= 0 && anchor < 0; i--)
                anchor = rows.FindLastIndex(row => row.LineId == anchors[i]);
            if (anchor < 0)
            {
                rows.Insert(atStart++, line);
                continue;
            }
            var key = rows[anchor].LineId!.Value;
            rows.Insert(anchor + 1 + placed.GetValueOrDefault(key), line);
            placed[key] = placed.GetValueOrDefault(key) + 1;
        }
        return new([.. rows.Select(line => line.Row)], overwritten);

        static int IndexOf(IReadOnlyList<Guid> list, Guid id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == id)
                    return i;
            }
            return -1;
        }
    }
}
