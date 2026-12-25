using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Integrations.Portal;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Écrans publicitaires du portail au conducteur (POR-04, ADR-85). Relu chaque seconde : un écran entre une heure avant son
/// heure, suit le plan tant qu'il n'a pas commencé, puis va à son terme. Il passe entier, ou reste affiché avec la raison (ADR-91). Rien ici n'attend le réseau.
/// </summary>
public partial class MainWindow
{
    /// <summary>Un départ préparé est retiré ce temps avant la fin de la fenêtre : le rendu ne connaît pas celle-ci.</summary>
    private static readonly TimeSpan LaunchMargin = TimeSpan.FromMilliseconds(250);
    /// <summary>Un écran qui ne partira pas est signalé ce temps avant son heure.</summary>
    private static readonly TimeSpan WarningLead = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StartedRetry = TimeSpan.FromSeconds(5);

    /// <summary>Écrans déjà commencés, tous conducteurs confondus : jamais reproposés.</summary>
    private readonly HashSet<Guid> startedAdBreaks = [];
    /// <summary>Copies conformes que le lecteur n'a pas su ouvrir.</summary>
    private readonly HashSet<Guid> unreadableSounds = [];
    /// <summary>Écrans souples déplacés par l'animateur : ils partent à leur rang, plus à leur heure (POR-17).</summary>
    private readonly HashSet<Guid> movedAdBreaks = [];
    private PortalPlan? screensPlan;
    private Dictionary<Guid, PortalPlanItem> planScreens = [];
    private bool startedAdBreaksLoaded;
    /// <summary>L'écran en cours s'enchaîne seul, même en Manuel, jusqu'à un arrêt demandé par l'animateur.</summary>
    private bool adBreakChained;
    private (Guid Id, IDisposable Copies)? heldAdBreak;

    private bool CurrentRowIsAdBreak => rundownNext > 0 && rundownRows[rundownNext - 1].IsAdBreak;

    /// <summary>Vrai s'il reste des sons à enchaîner dans l'écran commencé.</summary>
    private bool AdBreakContinues => adBreakChained && CurrentRowIsAdBreak && NextInOrder is var index &&
        index < rundownRows.Count && AdBreaks.SameBlock(rundownRows[rundownNext - 1], rundownRows[index]);

    /// <summary>
    /// Pourquoi l'écran de cette ligne ne part pas maintenant. Règle unique d'Auto, du bouton, du fader et de l'heure fixe
    /// (POR-16, POR-17), relue sur le dernier plan reçu. L'écran en cours va à son terme.
    /// </summary>
    private AdBreakRefusal AdBreakRefusalAt(IReadOnlyList<RundownRow> rows, int index)
    {
        var row = rows[index];
        if (row.AdBreak is not { } origin)
            return AdBreakRefusal.None;
        if (adBreakChained && CurrentRowIsAdBreak && AdBreaks.SameBlock(rundownRows[rundownNext - 1], row))
            return row.Failed ? AdBreakRefusal.UnreadableSound : AdBreakRefusal.None;
        if (startedAdBreaks.Contains(origin.ItemId))
            return AdBreakRefusal.AlreadyStarted;
        if (portalService is not { } portal || PlanScreen(portal, origin.ItemId) is not { } screen)
            return AdBreakRefusal.NoHolder;

        int first = index;
        while (first > rundownNext && AdBreaks.SameBlock(rows[first - 1], row))
            first--;
        int end = first + screen.Media.Count;
        // Tous les sons du plan, dans l'ordre, et rien d'autre.
        bool whole = end <= rows.Count && (end == rows.Count || !AdBreaks.SameBlock(rows[end], row));
        var sounds = new AdBreakSound[screen.Media.Count];
        for (int i = 0; i < sounds.Length; i++)
        {
            var sound = screen.Media[i];
            var placed = whole ? rows[first + i] : null;
            sounds[i] = new(sound.Duration, sound.ExpiresAt,
                placed?.AdBreak == new AdBreakOrigin(screen.Id, sound.Id, sound.Position) && placed.IsPlayable, placed?.Failed != true);
        }
        var holder = screen.Air switch
        {
            PortalPlanItem.AirStudio => AdBreakHolder.Studio,
            PortalPlanItem.AirH24 => AdBreakHolder.H24,
            _ => AdBreakHolder.Unknown
        };
        return AdBreaks.Check(holder, !rehearsing && startedAdBreaksLoaded && portal.Air.CanLaunch, screen.DueAt,
            screen.WindowEnd - LaunchMargin, sounds, rundownClock.Now);
    }

    private PortalPlanItem? PlanScreen(PortalService portal, Guid id)
    {
        if (portal.Plan is not { } plan)
            return null;
        if (!ReferenceEquals(screensPlan, plan))
        {
            screensPlan = plan;
            planScreens = plan.Items.Where(item => item.IsAdBreak).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
        }
        return planScreens.GetValueOrDefault(id);
    }

    /// <summary>Écran à passer sans l'attendre : il ne partira pas, sauf changement du plan.</summary>
    private bool AdBreakRefused(IReadOnlyList<RundownRow> rows, int index) =>
        AdBreakRefusalAt(rows, index) is not (AdBreakRefusal.None or AdBreakRefusal.TooEarly);

    /// <summary>Son heure n'est pas venue : rien ne le lance, pas même l'animateur.</summary>
    private bool AdBreakTooEarly(int index) => index < rundownRows.Count &&
        AdBreakRefusalAt(rundownRows, index) == AdBreakRefusal.TooEarly;

    /// <summary>Raison montrée sur la ligne, vide si l'écran peut partir ou attend seulement son heure.</summary>
    private string AdBreakNotice(int index) => AdBreakRefusalAt(rundownRows, index) is var refusal &&
        refusal is AdBreakRefusal.None or AdBreakRefusal.TooEarly ? ""
        : PortalText.Refusal(refusal, airTaken: !rehearsing && portalService?.Air.IsTaken == true);

    /// <summary>Premier écran proche qui ne partira pas, avec la raison, pour la ligne d'état du conducteur.</summary>
    private string AdBreakWarning()
    {
        if (rehearsing || portalService is not { } portal)
            return "";
        for (int i = rundownNext; i < rundownRows.Count; i++)
        {
            if (rundownRows[i] is { IsAdBreakRefused: true, AdBreak: { } origin } row && !startedAdBreaks.Contains(origin.ItemId) &&
                PlanScreen(portal, origin.ItemId) is { } screen && screen.DueAt - rundownClock.Now < WarningLead)
                return PortalText.ScreenRefused(screen.DueAt.ToLocalTime(), row.AdBreakNotice);
        }
        return "";
    }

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
        if (!rehearsing && startedAdBreaks.Add(origin.ItemId))
            _ = SaveStartedAdBreakAsync(origin.ItemId, row.StartedAt ?? rundownClock.Now);
        if (portalService is null || heldAdBreak?.Id == origin.ItemId)
            return;
        heldAdBreak?.Copies.Dispose();
        heldAdBreak = (origin.ItemId, portalService.Pin(Sounds(origin.ItemId).Select(sound => sound.AdBreak!.MediaId)));
    }

    /// <summary>Sur disque dès le départ : un écran commencé ne repart jamais, redémarrage compris (POR-17).</summary>
    private async Task SaveStartedAdBreakAsync(Guid screen, DateTimeOffset at)
    {
        if (rundownStore is not { } store)
            return;
        try
        {
            await store.Rundowns.SaveStartedAdBreakAsync(screen, at, CancellationToken.None);
        }
        catch (Exception error)
        {
            // Le conducteur et la file des passages le gardent aussi.
            Log.Warning("Portail : départ d'écran non enregistré ({ErrorType})", error.GetType().Name);
        }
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
        ShowPortalAir();
        var plan = portal.Plan;
        var items = plan?.Items.Where(item => item.IsAdBreak).ToList() ?? [];
        RestoreSounds(portal, items);
        if (rehearsing || !startedAdBreaksLoaded)
            return;
        DropFilledPlaceholders();
        DropPassedAdBreaks(portal);

        foreach (var row in rundownRows.Skip(rundownNext))
        {
            if (row is { AdBreak: { } origin, Failed: true, IsMissing: false })
                unreadableSounds.Add(origin.MediaId);
        }
        var now = rundownClock.Now;
        // Compté avant de poser les écrans : une copie arrivée pendant ce tour n'y sera qu'au suivant.
        int missing = plan?.DistinctMedia.Count(sound => portal.PlayablePath(sound) is null ||
            IsUnreadable(portal, sound.Id)) ?? 0;
        bool upToDate = true;
        var wanted = new List<(PortalPlanItem Item, FixedTime Fixed, PortalMedia[] Sounds)>();
        foreach (var item in items.OrderBy(item => item.DueAt))
        {
            if (startedAdBreaks.Contains(item.Id) || !AdBreaks.IsOpen(item.DueAt, item.WindowEnd, now) ||
                AdBreaks.FixedAt(item.DueAt, item.Mode == PortalMode.Strict, openRundown?.AirDate, now, time.LocalTimeZone) is not { } at)
                continue;
            // Entier, même s'il ne peut pas partir : l'animateur le voit, avec la raison (POR-17).
            if (item.Media.Count > 0)
                wanted.Add((item, at, [.. item.Media]));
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

    /// <summary>
    /// Écran dépassé par un titre avant d'avoir pu partir (tenu par le H24, son manquant) : il est reposé plus bas tant que sa
    /// fenêtre est ouverte, le plan peut encore le rendre au studio.
    /// </summary>
    private void DropPassedAdBreaks(PortalService portal)
    {
        bool dropped = false;
        for (int i = rundownNext - 2; i >= 0; i--)
        {
            if (rundownRows[i] is not { AdBreak: { } origin, HasStarted: false } || startedAdBreaks.Contains(origin.ItemId) ||
                PlanScreen(portal, origin.ItemId) is not { } screen || screen.WindowEnd <= rundownClock.Now)
                continue;
            rundownNext--;
            rundownRows.RemoveAt(i);
            dropped = true;
        }
        if (dropped)
            FinishRundownEdit(null);
    }

    private bool IsUnreadable(PortalService portal, Guid sound) => unreadableSounds.Contains(sound) || !portal.IsReadable(sound);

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
            var restored = AdBreakRow(row.Id, origin, media, path, portal.Loudness(media.Id), row.Fixed,
                row.Transition == RundownTransition.Auto);
            if (IsUnreadable(portal, media.Id))
                restored.MarkFailed();
            restored.PortalLine = row.PortalLine;
            rundownRows[i] = restored;
            FinishRundownEdit(null);
        }
    }

    /// <summary>Ligne d'un son : volume mesuré, mais ni cue ni grille de temps, le son passe en entier.</summary>
    private static RundownRow AdBreakRow(Guid id, AdBreakOrigin origin, PortalMedia sound, string? path, MediaLoudness loudness,
        FixedTime? at, bool last)
    {
        var media = path is null ? null : new MediaItem(0, path, sound.Title, sound.Artist, null, null, null, sound.Duration.Ticks, null)
        {
            Loudness = loudness
        };
        var row = RundownRow.ForAdBreak(id, origin, media, sound.Title, sound.Artist, sound.Duration, last);
        row.Fixed = at;
        return row;
    }

    /// <summary>Faux si le conducteur garde encore l'ancienne version de cet écran (POR-14).</summary>
    private bool UpdateAdBreak(PortalService portal, PortalPlanItem item, FixedTime at, PortalMedia[] sounds, DateTimeOffset now)
    {
        var current = Pending(item.Id);
        bool moved = movedAdBreaks.Contains(item.Id);
        if (moved && (at.Mode == FixedTimeMode.Hard || current.Count == 0 ||
            AdBreaks.Reached(ForecastWithout(current, now), rundownRows.IndexOf(current[0])) >= item.WindowEnd))
        {
            // Son tour viendrait trop tard, ou l'écran est devenu strict : il retrouve son heure.
            movedAdBreaks.Remove(item.Id);
            moved = false;
        }
        var rows = new List<RundownRow>(sounds.Length);
        for (int i = 0; i < sounds.Length; i++)
        {
            var sound = sounds[i];
            string? path = portal.PlayablePath(sound);
            bool unreadable = path is not null && IsUnreadable(portal, sound.Id);
            var origin = new AdBreakOrigin(item.Id, sound.Id, sound.Position);
            FixedTime? start = i == 0 && !moved ? at : null;
            bool last = i == sounds.Length - 1;
            var loudness = portal.Loudness(sound.Id);
            var known = current.Find(row => row.AdBreak == origin);
            bool same = known is not null && known.Fixed == start && known.IsPlayable == path is not null &&
                known.Failed == (path is null || unreadable) &&
                (path is null || (known.Media.Path == path && known.Media.Loudness == loudness)) &&
                known.Display.Title == sound.Title && known.Display.Artist == sound.Artist &&
                known.Transition == (last ? RundownTransition.Auto : RundownTransition.Cut);
            if (!same)
            {
                known = AdBreakRow(known?.Id ?? Guid.NewGuid(), origin, sound, path, loudness, start, last);
                if (unreadable)
                    known.MarkFailed();
            }
            rows.Add(known!);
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
        // Dans un conducteur du portail, l'écran garde sa place jusqu'à son tour ; venu trop tôt, il laisse passer la suite.
        else if (rundownRows.IndexOf(current[0]) is var place && (portalPlace is null || place == NextInOrder) &&
            !AdBreakRefused(rundownRows, place) && AdBreaks.MoveLater(ForecastWithout(current, now), place, item.DueAt) is { } later)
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
            SkipTrack = index => AdBreakRefused(rows, index) ||
                (rundownMode == RundownMode.Auto && IsOutsideValidity(rows[index]))
        };
    }

    /// <summary>
    /// Déplace un écran souple d'un bloc : il part alors à son rang. Refusé si son tour y viendrait hors de sa fenêtre.
    /// </summary>
    private void MoveAdBreak(RundownRow row, int insertionIndex)
    {
        ObserveRundownStarts();
        if (row.AdBreak is not { } origin || portalService is not { } portal || PlanScreen(portal, origin.ItemId) is not { } screen ||
            rundownRows.IndexOf(row) < rundownNext || Sounds(origin.ItemId).Any(sound => sound.HasStarted))
            return;
        if (screen.Mode == PortalMode.Strict)
        {
            Error.Text = PortalText.ScreenStrict;
            return;
        }
        var now = rundownClock.Now;
        var current = Pending(origin.ItemId);
        if (StartsSoon(current[0], now))
            return;
        var input = ForecastWithout(current, now);
        int at = insertionIndex - current.Count(sound => rundownRows.IndexOf(sound) < insertionIndex);
        at = AdBreaks.Outside(input.Entries, Math.Clamp(at, rundownNext, input.Entries.Count));
        if (at == rundownRows.IndexOf(current[0]))
            return;
        if (!AdBreaks.FitsWindow(AdBreaks.Reached(input, at), screen.DueAt, screen.WindowEnd))
        {
            Error.Text = PortalText.ScreenOutside(screen.DueAt.ToLocalTime(), screen.WindowEnd.ToLocalTime());
            return;
        }
        Error.Text = "";
        movedAdBreaks.Add(origin.ItemId);
        ReleaseFixed(current[0]);
        current[0].Fixed = null;
        ReplaceAdBreak(current, current, at);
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
