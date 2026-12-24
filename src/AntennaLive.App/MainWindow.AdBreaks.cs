using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Integrations.Portal;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Écrans publicitaires du portail au conducteur (POR-04, ADR-85). Relu chaque seconde : un écran entre une heure avant son
/// heure, suit le plan tant qu'il n'a pas commencé, puis va à son terme. Rien ici n'attend le réseau.
/// </summary>
public partial class MainWindow
{
    private const string SpotRole = "spot";
    private static readonly TimeSpan StartedRetry = TimeSpan.FromSeconds(5);

    /// <summary>Écrans déjà commencés, tous conducteurs confondus : jamais reproposés.</summary>
    private readonly HashSet<Guid> startedAdBreaks = [];
    /// <summary>Copies conformes que le lecteur n'a pas su ouvrir.</summary>
    private readonly HashSet<Guid> unreadableSounds = [];
    private bool startedAdBreaksLoaded;
    /// <summary>L'écran en cours s'enchaîne seul, même en Manuel, jusqu'à un arrêt demandé par l'animateur.</summary>
    private bool adBreakChained;
    private (Guid Id, IDisposable Copies)? heldAdBreak;

    private bool CurrentRowIsAdBreak => rundownNext > 0 && rundownRows[rundownNext - 1].IsAdBreak;

    /// <summary>Vrai s'il reste des sons à enchaîner dans l'écran commencé.</summary>
    private bool AdBreakContinues => adBreakChained && CurrentRowIsAdBreak && NextInOrder is var index &&
        index < rundownRows.Count && AdBreaks.SameBlock(rundownRows[rundownNext - 1], rundownRows[index]);

    /// <summary>
    /// Vrai si la fenêtre de l'écran est finie : ce son ne part plus. La suite d'un écran en cours passe quand même, pas celle
    /// d'un écran arrêté par l'animateur (ADR-85).
    /// </summary>
    private bool AdBreakExpired(RundownRow row) => row.AdBreakUntil <= rundownClock.Now &&
        !(adBreakChained && CurrentRowIsAdBreak && AdBreaks.SameBlock(rundownRows[rundownNext - 1], row));

    private bool AdBreakOnAir => AdBreakContinues || (CurrentRowIsAdBreak && RundownOnAir);

    private async Task LoadStartedAdBreaksAsync(CancellationToken token)
    {
        try
        {
            while (!startedAdBreaksLoaded)
            {
                try
                {
                    if (rundownStore is not null)
                        startedAdBreaks.UnionWith(await rundownStore.Rundowns.ListStartedAdBreaksAsync(token));
                    startedAdBreaksLoaded = true;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    Log.Warning("Portail : écrans déjà passés illisibles ({ErrorType})", error.GetType().Name);
                    await Task.Delay(StartedRetry, token);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Un titre vient de partir ; un son d'écran retient ses copies et la suite de l'écran.</summary>
    private void AdBreakStarted(RundownRow row)
    {
        adBreakChained = row.IsAdBreak;
        if (row.AdBreak is not { } origin)
            return;
        if (!rehearsing)
            startedAdBreaks.Add(origin.ItemId);
        if (portalService is null || heldAdBreak?.Id == origin.ItemId)
            return;
        heldAdBreak?.Copies.Dispose();
        heldAdBreak = (origin.ItemId, portalService.Pin(Sounds(origin.ItemId).Select(sound => sound.AdBreak!.MediaId)));
    }

    private IEnumerable<RundownRow> Sounds(Guid adBreak) => rundownRows.Where(row => row.AdBreak?.ItemId == adBreak);

    internal void RefreshAdBreaks()
    {
        if (portalService is not { } portal || openingRundown || replacingRundown || changingRehearsal)
            return;
        ObserveRundownStarts();
        if (heldAdBreak is { } held && !AdBreakOnAir && !rundownRows.Skip(rundownNext).Any(row => row.AdBreak?.ItemId == held.Id))
        {
            held.Copies.Dispose();
            heldAdBreak = null;
        }
        var plan = portal.Plan;
        var items = plan?.Items.Where(item => item.IsAdBreak).ToList() ?? [];
        RestoreSounds(portal, items);
        if (rehearsing || !startedAdBreaksLoaded)
            return;
        DropFilledPlaceholders();

        foreach (var row in rundownRows.Skip(rundownNext))
        {
            if (row is { AdBreak: { } origin, Failed: true, IsMissing: false })
                unreadableSounds.Add(origin.MediaId);
        }
        var now = rundownClock.Now;
        // Compté avant de poser les écrans : une copie arrivée pendant ce tour n'y sera qu'au suivant.
        int missing = plan?.DistinctMedia.Count(sound => portal.PlayablePath(sound) is null ||
            unreadableSounds.Contains(sound.Id)) ?? 0;
        bool upToDate = true;
        var wanted = new List<(PortalPlanItem Item, FixedTime Fixed, PortalMedia[] Sounds)>();
        foreach (var item in items.OrderBy(item => item.DueAt))
        {
            if (startedAdBreaks.Contains(item.Id) || !AdBreaks.IsOpen(item.DueAt, item.WindowEnd, now) ||
                AdBreaks.FixedAt(item.DueAt, item.Mode == PortalMode.Strict, openRundown?.AirDate, now, time.LocalTimeZone) is not { } at)
                continue;
            var sounds = item.Media.Where(sound => !unreadableSounds.Contains(sound.Id) && portal.PlayablePath(sound) is not null &&
                !(sound.ExpiresAt <= now)).ToArray();
            if (sounds.Any(sound => sound.Role == SpotRole))
                wanted.Add((item, at, sounds));
        }

        var upcoming = rundownRows.Skip(rundownNext).Select(row => row.AdBreak?.ItemId).OfType<Guid>().Distinct().ToList();
        foreach (var id in upcoming)
        {
            if (!wanted.Exists(adBreak => adBreak.Item.Id == id) && !Sounds(id).Any(row => row.HasStarted))
                ReplaceAdBreak(Pending(id), [], null);
        }
        foreach (var (item, at, sounds) in wanted)
            upToDate &= UpdateAdBreak(portal, item, at, sounds, now);
        // Un écran retiré qui n'a pas pu l'être : le plan n'est pas encore en place.
        upToDate &= !rundownRows.Skip(rundownNext).Any(row => row.AdBreak is { } origin &&
            !startedAdBreaks.Contains(origin.ItemId) && !wanted.Exists(adBreak => adBreak.Item.Id == origin.ItemId) &&
            !Sounds(origin.ItemId).Any(sound => sound.HasStarted));
        if (plan is not null && upToDate)
            portal.RundownApplied(plan, missing, startedAdBreaks);
    }

    private RundownRow? ScreenPlaceholder(Guid adBreak) =>
        rundownRows.Skip(rundownNext).FirstOrDefault(row => !row.IsAdBreak && row.PortalLine?.ScreenId == adBreak);

    /// <summary>Une annulation peut ramener la ligne d'attente d'un écran déjà posé : jamais les deux.</summary>
    private void DropFilledPlaceholders()
    {
        for (int i = rundownRows.Count - 1; i >= rundownNext; i--)
        {
            if (rundownRows[i] is not { IsAdBreak: false, PortalLine.ScreenId: { } screen } || !Sounds(screen).Any())
                continue;
            BeginRundownEdit(i);
            if (i >= rundownNext)
                rundownRows.RemoveAt(i);
            FinishRundownEdit(null);
        }
    }

    private List<RundownRow> Pending(Guid adBreak) =>
        [.. rundownRows.Skip(rundownNext).Where(row => row.AdBreak?.ItemId == adBreak)];

    /// <summary>Conducteur rouvert : ses sons retrouvent leur copie, une fois contrôlée.</summary>
    private void RestoreSounds(PortalService portal, IReadOnlyList<PortalPlanItem> items)
    {
        for (int i = rundownNext; i < rundownRows.Count; i++)
        {
            if (rundownRows[i] is not { IsMissing: true, AdBreak: { } origin } row ||
                items.FirstOrDefault(item => item.Id == origin.ItemId) is not { } screen ||
                screen.Media.FirstOrDefault(sound => sound.Id == origin.MediaId) is not { } media ||
                portal.PlayablePath(media) is not { } path)
                continue;
            BeginRundownEdit(i);
            if (i < rundownNext)
                return;
            var restored = AdBreakRow(row.Id, origin, media, path, portal.Loudness(media.Id), screen.WindowEnd, row.Fixed,
                row.Transition == RundownTransition.Auto);
            restored.PortalLine = row.PortalLine;
            rundownRows[i] = restored;
            FinishRundownEdit(null);
        }
    }

    /// <summary>Ligne d'un son : volume mesuré, mais ni cue ni grille de temps, le son passe en entier.</summary>
    private static RundownRow AdBreakRow(Guid id, AdBreakOrigin origin, PortalMedia sound, string path, MediaLoudness loudness,
        DateTimeOffset until, FixedTime? at, bool last)
    {
        var media = new MediaItem(0, path, sound.Title, sound.Artist, null, null, null, sound.Duration.Ticks, null)
        {
            Loudness = loudness
        };
        var row = RundownRow.ForAdBreak(id, origin, media, sound.Title, sound.Artist, sound.Duration, last);
        row.Fixed = at;
        row.AdBreakUntil = until;
        row.SoundExpiresAt = sound.ExpiresAt;
        return row;
    }

    /// <summary>Faux si le conducteur garde encore l'ancienne version de cet écran (POR-14).</summary>
    private bool UpdateAdBreak(PortalService portal, PortalPlanItem item, FixedTime at, PortalMedia[] sounds, DateTimeOffset now)
    {
        var current = Pending(item.Id);
        var rows = new List<RundownRow>(sounds.Length);
        for (int i = 0; i < sounds.Length; i++)
        {
            var sound = sounds[i];
            if (portal.PlayablePath(sound) is not { } path)
                return false; // Purgée entre-temps : revu au prochain passage.
            var origin = new AdBreakOrigin(item.Id, sound.Id, sound.Position);
            FixedTime? start = i == 0 ? at : null;
            bool last = i == sounds.Length - 1;
            var loudness = portal.Loudness(sound.Id);
            var known = current.Find(row => row.AdBreak == origin);
            rows.Add(known is { Failed: false } && known.Fixed == start && known.Media.Path == path &&
                known.Media.Loudness == loudness && known.AdBreakUntil == item.WindowEnd &&
                known.Display.Title == sound.Title && known.Display.Artist == sound.Artist &&
                known.SoundExpiresAt == sound.ExpiresAt &&
                known.Transition == (last ? RundownTransition.Auto : RundownTransition.Cut)
                ? known : AdBreakRow(known?.Id ?? Guid.NewGuid(), origin, sound, path, loudness, item.WindowEnd, start,
                    last));
        }

        // Un conducteur chargé du portail réserve la place de l'écran : il la prend et la garde (POR-11).
        var placeholder = current.Count == 0 ? ScreenPlaceholder(item.Id) : null;
        var portalPlace = placeholder?.PortalLine ?? current.FirstOrDefault()?.PortalLine;
        foreach (var row in rows)
            row.PortalLine = portalPlace;
        if (placeholder is not null)
            ReplaceAdBreak([placeholder], rows, null);
        else if (current.Count == 0)
            ReplaceAdBreak(current, rows, AdBreaks.Place(ForecastWithout(current, now), item.DueAt));
        else if (!current.SequenceEqual(rows))
        {
            if (!current[0].Failed && StartsSoon(current[0], now))
                return false;
            ReplaceAdBreak(current, rows, rundownRows.IndexOf(current[0]));
        }
        else if (portalPlace is null && AdBreaks.MoveLater(ForecastWithout(current, now), rundownRows.IndexOf(current[0]), item.DueAt) is { } later)
            ReplaceAdBreak(current, rows, later);
        // Un départ pris entre-temps laisse l'ancienne version en place : revu au prochain passage.
        if (!rows.TrueForAll(rundownRows.Contains))
            return false;
        portal.ScreenPlaced(item);
        return true;
    }

    /// <summary>Prévision du conducteur sans les lignes <paramref name="removed"/>, toutes à venir.</summary>
    private RundownForecastInput ForecastWithout(List<RundownRow> removed, DateTimeOffset now)
    {
        var input = CurrentForecastInput(out _);
        var rows = rundownRows.Except(removed).ToList();
        // Les règles de saut portent sur la ligne : la liste n'a plus les mêmes index.
        return input with
        {
            Entries = rows,
            Points = RundownFixedTimes.Points(rows, rundownNext, openRundown?.AirDate, now, fixedSince, time.LocalTimeZone),
            SkipTrack = index => rows[index] is { IsAdBreak: true, Failed: true } || AdBreakExpired(rows[index]) ||
                (rundownMode == RundownMode.Auto && IsOutsideValidity(rows[index]))
        };
    }

    /// <summary>Trop près de son départ, un écran prêt n'est plus modifié.</summary>
    private bool StartsSoon(RundownRow first, DateTimeOffset now)
    {
        if (rundownStartRequested || (NextRundownRow == first && rundownSource is { } source &&
            SnapshotFor(source) is var snapshot && IsPlaying(snapshot) && snapshot.Remaining <= FixedSafety))
            return true;
        foreach (var point in fixedPoints)
        {
            if (rundownRows[point.Index] == first)
                return (point.At - now).Duration() <= FixedSafety;
        }
        return false;
    }

    /// <summary>
    /// Remplace les lignes d'un écran par <paramref name="rows"/>, posées en <paramref name="index"/> du conducteur sans cet
    /// écran. Un départ pris par le rendu entre-temps reste acquis : rien ne change alors.
    /// </summary>
    private void ReplaceAdBreak(List<RundownRow> current, List<RundownRow> rows, int? index)
    {
        foreach (var row in current)
            ReleaseFixed(row);
        int first = current.Count > 0 ? rundownRows.IndexOf(current[0]) : index!.Value;
        BeginRundownEdit(Math.Min(first, index ?? first));
        if (!current.Exists(row => row.HasStarted) && !((index ?? first) < rundownNext))
        {
            foreach (var row in current)
            {
                row.Audio?.Cancel();
                if (row.Audio?.Started != true)
                    row.Audio = null;
                rundownRows.Remove(row);
            }
            int at = index ?? first;
            foreach (var row in rows)
                rundownRows.Insert(at++, row);
        }
        FinishRundownEdit(null);
    }
}
