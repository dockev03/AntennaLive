namespace AntennaLive.Core;

/// <summary>Ce que la séquence a besoin de savoir d'une ligne du conducteur.</summary>
public interface IRundownEntry
{
    RundownItemKind Kind { get; }
    RundownTransition Transition { get; }
    /// <summary>Durée utile d'un titre, durée prévue d'une prise de parole, zéro sinon.</summary>
    TimeSpan Duration { get; }
    TimeSpan? Segue { get; }
    /// <summary>Fondu du titre préparé ; nul tant que la durée par défaut s'applique.</summary>
    TimeSpan? Crossfade { get; }
}

/// <summary>Titre en cours : sa position n'est connue que pendant la lecture ou la pause.</summary>
public readonly record struct RundownPlayback(IRundownEntry Entry, TimeSpan? Position, bool Advancing);

public readonly record struct RundownEstimate(DateTimeOffset At, bool Provisional);

/// <param name="Upcoming">Une heure par ligne à venir, dans l'ordre du conducteur.</param>
public sealed record RundownSchedule(IReadOnlyList<RundownEstimate> Upcoming, RundownEstimate End);

/// <summary>
/// Ordre de passage d'un conducteur qui mêle titres et lignes spéciales (CON-13). Stop et Micro retiennent la suite en
/// Manuel et en Assisté ; Auto les passe sans attendre (ADR-15, ADR-31). Note et Commentaire n'ont aucun effet.
/// </summary>
public static class RundownSequence
{
    /// <summary>Index du premier titre à partir de <paramref name="from"/>, ou le nombre de lignes s'il n'y en a plus.</summary>
    public static int NextTrack(IReadOnlyList<IRundownEntry> entries, int from)
    {
        while (from < entries.Count && entries[from].Kind != RundownItemKind.Track)
            from++;
        return from;
    }

    /// <summary>Vrai si une ligne de [from, to[ demande à l'animateur de relancer.</summary>
    public static bool Holds(IReadOnlyList<IRundownEntry> entries, int from, int to, RundownMode mode)
    {
        for (int i = from; i < to; i++)
        {
            if (Holds(entries[i].Kind, mode))
                return true;
        }
        return false;
    }

    /// <summary>Temps entre le départ d'un titre et la ligne qui suit : le point de mix, ou la fin s'il faut attendre.</summary>
    public static TimeSpan Lead(IReadOnlyList<IRundownEntry> entries, IRundownEntry track, int next, RundownMode mode,
        TimeSpan crossfade)
    {
        int following = NextTrack(entries, next);
        return following == entries.Count || Holds(entries, next, following, mode)
            ? track.Duration
            : RundownTiming.NextOffset(track.Transition, track.Duration, track.Segue,
                entries[following].Crossfade ?? crossfade, entries[following].Duration);
    }

    public static RundownSchedule Schedule(IReadOnlyList<IRundownEntry> entries, int next, RundownPlayback? current,
        DateTimeOffset now, RundownMode mode, bool armed, TimeSpan crossfade)
    {
        var at = now;
        bool provisional = !armed;
        if (current is { } playing)
        {
            if (playing.Position is { } position)
                at = RundownTiming.EstimateNext(now, Lead(entries, playing.Entry, next, mode, crossfade), position);
            provisional |= !playing.Advancing || !RundownTiming.CanAdvance(mode, playing.Entry.Transition);
        }

        var upcoming = new List<RundownEstimate>(Math.Max(0, entries.Count - next));
        for (int i = next; i < entries.Count; i++)
        {
            var entry = entries[i];
            bool last = i + 1 == entries.Count;
            upcoming.Add(new(at, provisional));
            if (entry.Kind == RundownItemKind.Track)
            {
                at += Lead(entries, entry, i + 1, mode, crossfade);
                provisional |= !last && !RundownTiming.CanAdvance(mode, entry.Transition);
            }
            else if (Holds(entry.Kind, mode))
            {
                at += entry.Duration;
                provisional = true;
            }
        }
        return new(upcoming, new(at, provisional));
    }

    private static bool Holds(RundownItemKind kind, RundownMode mode) =>
        mode != RundownMode.Auto && kind is (RundownItemKind.Stop or RundownItemKind.Microphone);
}
