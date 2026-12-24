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
    /// <summary>Heure à laquelle la ligne est calée (CON-14), nulle pour une ligne qui passe à son rang.</summary>
    FixedTime? Fixed => null;
    /// <summary>Écran publicitaire auquel la ligne appartient (POR-04) : ses sons se suivent, une heure fixe ne les coupe pas.</summary>
    Guid? Block => null;
}

/// <summary>Titre en cours : sa position n'est connue que pendant la lecture ou la pause.</summary>
/// <param name="Position">Position en temps du titre, quelle que soit la vitesse de lecture.</param>
public readonly record struct RundownPlayback(IRundownEntry Entry, TimeSpan? Position, bool Advancing)
{
    private readonly double speed;

    /// <summary>Vitesse du lecteur (AUD-16), 1 = vitesse d'origine. Le titre en cours seul en dépend.</summary>
    public double Speed { get => speed > 0 ? speed : 1; init => speed = value; }

    /// <summary>
    /// Départ calé sur le temps du titre suivant (AUD-18) prévu par le moteur, en temps du titre en cours ; remplace le
    /// point de mix du fondu classique.
    /// </summary>
    public TimeSpan? BeatMixStart { get; init; }
}

/// <param name="Skipped">La ligne ne passera pas : une heure fixe tombe avant son tour.</param>
public readonly record struct RundownEstimate(DateTimeOffset At, bool Provisional, bool Skipped = false);

/// <summary>Prochaine heure fixe et écart prévu (CON-15) : positif si le contenu déborde, négatif s'il manque.</summary>
public readonly record struct FixedForecast(FixedPoint Point, TimeSpan Drift);

/// <param name="Upcoming">Une heure par ligne à venir, dans l'ordre du conducteur.</param>
public sealed record RundownSchedule(IReadOnlyList<RundownEstimate> Upcoming, RundownEstimate End,
    FixedForecast? Fixed = null);

/// <summary>
/// Ordre de passage d'un conducteur qui mêle titres et lignes spéciales (CON-13). Stop et Micro retiennent la suite en
/// Manuel et en Assisté ; Auto les passe sans attendre (ADR-15, ADR-31). Note et Commentaire n'ont aucun effet.
/// </summary>
public static class RundownSequence
{
    /// <summary>Index du premier titre à partir de <paramref name="from"/>, ou le nombre de lignes s'il n'y en a plus.</summary>
    public static int NextTrack(IReadOnlyList<IRundownEntry> entries, int from, Func<int, bool>? skipTrack = null)
    {
        while (from < entries.Count && (entries[from].Kind != RundownItemKind.Track || skipTrack?.Invoke(from) == true))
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
    /// <param name="speed">
    /// Vitesse du titre (AUD-16) : le fondu et la durée du suivant, en temps réel, sont rapportés au temps du titre ;
    /// le résultat reste en temps du titre.
    /// </param>
    public static TimeSpan Lead(IReadOnlyList<IRundownEntry> entries, IRundownEntry track, int next, RundownMode mode,
        TimeSpan crossfade, Func<int, bool>? skipTrack = null, double speed = 1, TimeSpan? beatMixStart = null)
    {
        int following = NextTrack(entries, next, skipTrack);
        return following == entries.Count || Holds(entries, next, following, mode)
            ? track.Duration
            : track.Transition == RundownTransition.Fade && beatMixStart is { } start && start < track.Duration
            ? start
            : RundownTiming.NextOffset(track.Transition, track.Duration, track.Segue,
                (entries[following].Crossfade ?? crossfade) * speed, entries[following].Duration * speed);
    }

    public static RundownSchedule Schedule(IReadOnlyList<IRundownEntry> entries, int next, RundownPlayback? current,
        DateTimeOffset now, RundownMode mode, bool armed, TimeSpan crossfade, IReadOnlyList<FixedPoint>? points = null,
        bool fixedArmed = false, Func<int, bool>? skipTrack = null)
    {
        var at = now;
        bool provisional = !armed;
        if (current is { } playing)
        {
            if (playing.Position is { } position)
            {
                var lead = Lead(entries, playing.Entry, next, mode, crossfade, skipTrack, playing.Speed,
                    playing.BeatMixStart);
                at = now + (lead > position ? (lead - position) / playing.Speed : TimeSpan.Zero);
            }
            provisional |= !playing.Advancing || !RundownTiming.CanAdvance(mode, playing.Entry.Transition);
        }

        points ??= [];
        var target = RundownFixedTimes.Next(points, now);
        FixedForecast? forecast = null;
        int pointIndex = 0;
        var upcoming = new List<RundownEstimate>(Math.Max(0, entries.Count - next));
        for (int i = next; i < entries.Count; i++)
        {
            var entry = entries[i];
            bool skip = entry.Kind == RundownItemKind.Track && skipTrack?.Invoke(i) == true;
            bool last = i + 1 == entries.Count;
            if (pointIndex < points.Count && points[pointIndex].Index == i)
            {
                var point = points[pointIndex++];
                if (point == target)
                    forecast = new(point, at - point.At);
                if (!skip && mode != RundownMode.Manual) // En Manuel, une heure fixe ne fait qu'alerter.
                    Align(point);
                if (!skip && mode != RundownMode.Manual && entry.Block is not null && point.Mode == FixedTimeMode.Soft &&
                    at < point.At - AdBreaks.EarlyLimit)
                    at = point.At - AdBreaks.EarlyLimit;
            }
            upcoming.Add(new(at, provisional, skip));
            if (skip)
                continue;
            if (entry.Kind == RundownItemKind.Track)
            {
                at += Lead(entries, entry, i + 1, mode, crossfade, skipTrack);
                provisional |= !last && !RundownTiming.CanAdvance(mode, entry.Transition);
            }
            else if (Holds(entry.Kind, mode))
            {
                at += entry.Duration;
                provisional = true;
            }
        }
        return new(upcoming, new(at, provisional), forecast);

        // Les titres qui partiraient après l'heure sont sautés, avec les lignes spéciales qui les suivent.
        void Align(FixedPoint point)
        {
            int skipped = 0;
            while (skipped < upcoming.Count && (upcoming[skipped].Skipped || upcoming[skipped].At < point.At ||
                entries[next + skipped].Kind != RundownItemKind.Track))
                skipped++;
            // Un écran commencé va à son terme : l'heure l'attend (ADR-85).
            while (skipped < upcoming.Count && Before(skipped) is { } before &&
                AdBreaks.SameBlock(before, entries[next + skipped]))
                skipped++;
            if (skipped < upcoming.Count)
                (at, provisional) = (upcoming[skipped].At, upcoming[skipped].Provisional);
            for (int i = skipped; i < upcoming.Count; i++)
                upcoming[i] = upcoming[i] with { Skipped = true };
            if (point.Mode == FixedTimeMode.Hard)
            {
                var from = Before(skipped)?.Block is not null && at > now ? at : now;
                (at, provisional) = (point.At > from ? point.At : from, !fixedArmed);
            }
        }

        // Dernière ligne qui passera avant celle de rang donné : une ligne à venir, ou le titre en cours.
        IRundownEntry? Before(int rank) => rank > 0 ? entries[next + rank - 1] : current?.Entry;
    }

    private static bool Holds(RundownItemKind kind, RundownMode mode) =>
        mode != RundownMode.Auto && kind is (RundownItemKind.Stop or RundownItemKind.Microphone);
}
