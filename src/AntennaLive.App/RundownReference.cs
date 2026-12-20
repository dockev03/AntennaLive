using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Prévision figée au premier départ, indexée par identifiant de ligne pour survivre aux éditions.</summary>
internal sealed class RundownReference
{
    private readonly Dictionary<Guid, DateTimeOffset> starts = [];
    private readonly DateTimeOffset end;

    internal RundownReference(IReadOnlyList<RundownRow> rows, int first, RundownSchedule plan)
    {
        end = plan.End.At;
        for (int i = first; i < rows.Count; i++)
        {
            var estimate = plan.Upcoming[i - first];
            if (rows[i].IsTrack && !estimate.Skipped)
                starts.Add(rows[i].Id, estimate.At);
        }
    }

    /// <summary>Heure de départ prévue au premier départ ; nulle pour la ligne qui a lancé la référence et pour une ligne sautée.</summary>
    internal DateTimeOffset? PlannedStart(Guid id) => starts.TryGetValue(id, out var planned) ? planned : null;

    internal TimeSpan Compare(IReadOnlyList<RundownRow> rows, int next, RundownSchedule forecast)
    {
        for (int i = next; i < rows.Count; i++)
        {
            var estimate = forecast.Upcoming[i - next];
            if (!estimate.Skipped && starts.TryGetValue(rows[i].Id, out var planned))
                return estimate.At - planned;
        }
        return forecast.End.At - end;
    }
}
