using System.Globalization;
using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Conducteurs du portail (POR-11, POR-12) : chargés et rechargés à la demande de l'animateur, jamais tout seuls. Rien de ce
/// qui est fait au studio ne remonte au portail.
/// </summary>
public partial class MainWindow
{
    private PortalLibraryRepository? portalLibrary;
    private PortalRundownLink? portalLink;
    private long? portalLinkRundown;
    private bool loadingPortalRundown;

    /// <summary>Remplacée par les tests : rang de l'émission choisie, nul pour annuler.</summary>
    internal Func<IReadOnlyList<string>, int?> AskPortalRundown { get; set; } = null!;

    internal void InitializePortalLibrary(PortalLibraryRepository library, MediaRepository media)
    {
        portalLibrary = library;
        AskPortalRundown = shows => new PortalRundownDialog(shows) { Owner = this } is var dialog && dialog.ShowDialog() == true
            ? dialog.Choice : null;
        ImportPortalRundown.Visibility = Visibility.Visible;
        if (portalService is not { } portal)
            return;
        portal.LibraryChanged += Queue;
        portal.Changed += Refresh;
        Closed += (_, _) =>
        {
            portal.LibraryChanged -= Queue;
            portal.Changed -= Refresh;
        };
        _ = RefreshPortalRundownAsync();

        void Queue(IReadOnlyList<long> ids) => Dispatcher.InvokeAsync(() => ApplyPortalMediaAsync(media, ids));
        void Refresh() => Dispatcher.InvokeAsync(RefreshPortalRundownAsync);
    }

    /// <summary>Une chronique copiée, remplacée ou retirée : cart wall, cartouches, conducteur et médiathèque suivent.</summary>
    internal async Task ApplyPortalMediaAsync(MediaRepository media, IReadOnlyList<long> ids)
    {
        try
        {
            foreach (var track in await media.FindAsync(ids, lifetime.Token))
                await OnMediaRelinkedAsync(track, lifetime.Token);
            library?.RequestCatalogRefresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Portail : médiathèque non rafraîchie ({ErrorType})", error.GetType().Name);
        }
    }

    /// <summary>Le conducteur du portail qui correspond à celui ouvert, s'il est encore gardé.</summary>
    private (PortalRundown Rundown, DateOnly Date)? PortalSource(PortalRundownLink link) =>
        portalService?.Rundowns.SelectMany(day => day.Rundowns.Select(rundown => (Rundown: rundown, day.Date)))
            .Where(found => found.Rundown.Id == link.PortalId).Select(found => ((PortalRundown, DateOnly)?)found)
            .FirstOrDefault();

    /// <summary>Signale un changement au portail depuis le chargement ; ne touche à aucune ligne.</summary>
    internal async Task RefreshPortalRundownAsync()
    {
        if (portalService is null || portalLibrary is null)
            return; // Sans portail, ouvrir un conducteur ne lit rien de plus en base.
        try
        {
            long? open = openRundown?.Id;
            if (open != portalLinkRundown)
            {
                var link = open is { } id && rundownStore is not null
                    ? await rundownStore.Rundowns.GetPortalLinkAsync(id, lifetime.Token) : null;
                if (open != openRundown?.Id)
                    return;
                (portalLink, portalLinkRundown) = (link, open);
            }
            var source = portalLink is null ? null : PortalSource(portalLink);
            bool changed = source is { } found && found.Rundown.Fingerprint != portalLink!.Fingerprint;
            bool orphan = source?.Rundown.Orphan == true;
            PortalRundownPanel.Visibility = changed || orphan ? Visibility.Visible : Visibility.Collapsed;
            PortalRundownNotice.Text = string.Join(" ", new[]
            {
                changed ? PortalText.RundownChanged : null, orphan ? PortalText.RundownOrphan : null
            }.OfType<string>());
            ReloadPortalRundown.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Portail : lien du conducteur illisible ({ErrorType})", error.GetType().Name);
        }
    }

    private async void ImportPortalRundownClick(object sender, RoutedEventArgs e) => await LoadPortalRundownAsync();

    internal async Task LoadPortalRundownAsync()
    {
        if (loadingPortalRundown || portalService is not { } portal || portalLibrary is null || rundownStore is not { } store)
            return;
        loadingPortalRundown = true;
        ImportPortalRundown.IsEnabled = false;
        try
        {
            var shows = portal.Rundowns.SelectMany(day => day.Rundowns.Select(rundown => (day.Date, Rundown: rundown)))
                .OrderByDescending(show => show.Rundown.Start).ToArray();
            if (shows.Length == 0)
            {
                OnAirDeskImportStatus.Text = PortalText.NoRundown;
                return;
            }
            var labels = shows.Select(show => string.Create(CultureInfo.CurrentCulture,
                    $"{show.Date:dd/MM} · {show.Rundown.Start.ToLocalTime():HH:mm}-{show.Rundown.End.ToLocalTime():HH:mm} · {show.Rundown.Show}") +
                (show.Rundown.Orphan ? " · " + PortalText.OrphanMark : "")).ToArray();
            if (AskPortalRundown(labels) is not { } choice)
                return;
            var (date, chosen) = shows[choice];
            await portal.SynchronizeLibraryAsync(lifetime.Token);
            var items = await store.PortalItemsAsync(chosen, date, portal.Plan, portalLibrary, time.LocalTimeZone, lifetime.Token);
            var info = await store.ImportPortalAsync(chosen, date, items, time.LocalTimeZone, lifetime.Token);
            if (await OpenRundownAsync(info.Id))
            {
                await RefreshPortalRundownAsync();
                OnAirDeskImportStatus.Text = chosen.Orphan ? PortalText.RundownOrphan : PortalText.RundownLoaded;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Portail : conducteur non chargé ({ErrorType})", error.GetType().Name);
            OnAirDeskImportStatus.Text = PortalText.RundownFailed;
        }
        finally
        {
            loadingPortalRundown = false;
            ImportPortalRundown.IsEnabled = true;
        }
    }

    private async void ReloadPortalRundownClick(object sender, RoutedEventArgs e) => await ReloadPortalRundownAsync();

    internal async Task ReloadPortalRundownAsync()
    {
        if (loadingPortalRundown || rehearsing || openingRundown || portalService is not { } portal || portalLibrary is null ||
            rundownStore is not { } store || openRundown?.Id is not { } open || portalLink is not { } link ||
            portalLinkRundown != open || PortalSource(link) is not { } source)
            return;
        loadingPortalRundown = true;
        try
        {
            await portal.SynchronizeLibraryAsync(lifetime.Token);
            var items = await store.PortalItemsAsync(source.Rundown, source.Date, portal.Plan, portalLibrary,
                time.LocalTimeZone, lifetime.Token);
            var rows = await store.RowsAsync(items, lifetime.Token);
            if (openRundown?.Id != open)
                return;
            ObserveRundownStarts();
            var result = MergePortal(rows, link);
            if (result.Overwritten > 0 && !ConfirmRundown(string.Format(PortalText.ConfirmReload, result.Overwritten)))
                return;

            ObserveRundownStarts(); // La lecture a pu avancer pendant la question.
            if (openRundown?.Id != open)
                return;
            RecordRundownUndo();
            BeginRundownEdit(rundownNext);
            ApplyUpcoming(MergePortal(rows, link).Rows);
            var loaded = RundownStore.LinkOf(source.Rundown, source.Date);
            await store.Rundowns.SavePortalLinkAsync(open, loaded, lifetime.Token);
            portalLink = loaded;
            await RefreshPortalRundownAsync();
            OnAirDeskImportStatus.Text = PortalText.RundownReloaded;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Portail : conducteur non rechargé ({ErrorType})", error.GetType().Name);
            OnAirDeskImportStatus.Text = PortalText.RundownFailed;
        }
        finally { loadingPortalRundown = false; }
    }

    private PortalMergeResult<RundownRow> MergePortal(IReadOnlyList<RundownRow> incoming, PortalRundownLink link)
    {
        // Un écran déjà posé tient la place de sa ligne d'attente.
        var screens = incoming.Where(row => row.PortalLine?.ScreenId is not null)
            .DistinctBy(row => row.PortalLine!.ScreenId).ToDictionary(row => row.PortalLine!.ScreenId!.Value, row => row.PortalLine!.LineId);
        var upcoming = rundownRows.Skip(rundownNext).Select(row => row.AdBreak is { } screen
            ? new PortalMergeLine<RundownRow>(row, screens.TryGetValue(screen.ItemId, out var id) ? id : null, Pinned: true)
            : new PortalMergeLine<RundownRow>(row, row.PortalLine?.LineId,
                row.PortalLine is { } line && line.State != RundownStore.PortalState(row.ToItem()))).ToList();

        var placed = upcoming.Where(line => line.Row.IsAdBreak && line.LineId is not null).Select(line => line.LineId).ToHashSet();
        var consumed = rundownRows.Take(rundownNext).Select(row => row.PortalLine?.LineId).OfType<Guid>().ToHashSet();
        consumed.UnionWith(screens.Where(pair => rundownRows.Take(rundownNext).Any(row => row.AdBreak?.ItemId == pair.Key))
            .Select(pair => pair.Value));
        var offered = new List<PortalMergeLine<RundownRow>>();
        foreach (var row in incoming)
        {
            var id = row.PortalLine!.LineId;
            if (row.PortalLine.ScreenId is not null && placed.Contains(id))
            {
                offered.AddRange(upcoming.Where(line => line.Row.IsAdBreak && line.LineId == id));
                continue;
            }
            // Ligne inchangée : la garder telle quelle, préparation comprise.
            var same = upcoming.FirstOrDefault(line => !line.Row.IsAdBreak && line.LineId == id && !line.Modified &&
                line.Row.PortalLine!.State == row.PortalLine.State && line.Row.Display.Title == row.Display.Title &&
                !offered.Exists(other => other.Row == line.Row));
            offered.Add(new(same?.Row ?? row, id));
        }
        return PortalRundownMerge.Merge(upcoming, offered, link.Lines, consumed);
    }

    /// <summary>Remplace les lignes à venir. Un départ déjà pris par le rendu reste acquis.</summary>
    private void ApplyUpcoming(IReadOnlyList<RundownRow> target)
    {
        var wanted = target.Where(row => !row.HasStarted).ToList();
        foreach (var removed in rundownRows.Skip(rundownNext).Where(row => !wanted.Contains(row) && !row.HasStarted).ToList())
        {
            ReleaseFixed(removed);
            removed.Audio?.Cancel();
            if (removed.Audio?.Started != true)
                removed.Audio = null;
            rundownRows.Remove(removed);
        }
        for (int i = 0; i < wanted.Count; i++)
        {
            int at = rundownNext + i;
            int current = rundownRows.IndexOf(wanted[i]);
            if (current < 0)
                rundownRows.Insert(Math.Min(at, rundownRows.Count), wanted[i]);
            else if (current != at && current >= rundownNext)
                rundownRows.Move(current, Math.Min(at, rundownRows.Count - 1));
        }
        FinishRundownEdit(null);
    }
}
