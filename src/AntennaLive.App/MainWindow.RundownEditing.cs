using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MainWindow
{
    private Point rundownDragOrigin;
    private RundownRow? rundownDragRow;

    private void RundownPress(object sender, MouseButtonEventArgs e)
    {
        rundownDragOrigin = e.GetPosition(RundownList);
        rundownDragRow = GetRundownDragRow(e.OriginalSource);
    }

    private void RundownDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || rundownDragRow is not { } row ||
            !GridDrag.PastThreshold(rundownDragOrigin, e.GetPosition(RundownList)))
            return;

        rundownDragRow = null;
        DragDrop.DoDragDrop(RundownList, new DataObject(typeof(RundownRow), row), row.IsPlayed ? DragDropEffects.Copy : DragDropEffects.Move);
    }

    private RundownRow? GetRundownDragRow(object source) =>
        GridDrag.Cell(RundownList, source) is { Column.IsReadOnly: true, DataContext: RundownRow row } &&
        !(row is { IsAdBreak: true, IsPlayed: true }) &&
        (row.IsPlayed || !row.HasStarted) ? row : null;

    private void RundownDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        if (!openingRundown && DropIndex(e.GetPosition(RundownList)) is { } index)
        {
            if (e.Data.GetData(typeof(RundownRow)) is RundownRow row && rundownRows.Contains(row))
            {
                if (row.IsPlayed && index >= rundownNext && e.AllowedEffects.HasFlag(DragDropEffects.Copy))
                    e.Effects = DragDropEffects.Copy;
                else if (!row.HasStarted && e.AllowedEffects.HasFlag(DragDropEffects.Move))
                    e.Effects = DragDropEffects.Move;
            }
            else if (e.AllowedEffects.HasFlag(DragDropEffects.Copy) &&
                (e.Data.GetDataPresent(typeof(MediaRow)) || (explorerDrop is not null && e.Data.GetDataPresent(DataFormats.FileDrop))))
                e.Effects = DragDropEffects.Copy;
        }
        e.Handled = true;
    }

    private async void RundownDrop(object sender, DragEventArgs e)
    {
        RundownDragOver(sender, e);
        if (DropIndex(e.GetPosition(RundownList)) is not { } index)
            return;
        if (e.Effects != DragDropEffects.None && e.Data.GetData(typeof(RundownRow)) is RundownRow row)
            DropRundownRow(row, index);
        else if (e.Effects == DragDropEffects.Copy && e.Data.GetData(typeof(MediaRow)) is MediaRow track)
            InsertRundownTrack(track, index);
        else if (e.Effects == DragDropEffects.Copy && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            await DropExplorerRundownAsync(paths, index);
    }

    internal async Task DropExplorerRundownAsync(string[] paths, int index)
    {
        if (explorerDrop is null || openingRundown)
            return;
        var document = openRundown?.Id;
        var anchor = index < rundownRows.Count ? rundownRows[index] : null;
        try
        {
            var tracks = await explorerDrop.ResolveAsync(paths, lifetime.Token);
            var byId = categories is null ? [] : await categories.ListAsync(lifetime.Token);
            if (openingRundown || document != openRundown?.Id)
                return;
            index = anchor is null ? rundownRows.Count : rundownRows.IndexOf(anchor);
            if (index < 0)
                return;

            var unclassified = new CategoryChoice(null, LibraryText.Unclassified, LibraryText.Unclassified);
            var choices = byId.ToDictionary(item => item.Id, item => new CategoryChoice(item, item.Name, item.Name));
            if (tracks.Count > 0)
            {
                index = InsertionIndex(index);
                RecordRundownUndo();
                BeginRundownEdit(index);
                RundownRow? last = null;
                foreach (var track in tracks)
                {
                    var choice = track.CategoryId is long id ? choices.GetValueOrDefault(id, unclassified) : unclassified;
                    last = new RundownRow(new(track, choice));
                    index = InsertionIndex(index);
                    rundownRows.Insert(index++, last);
                }
                FinishRundownEdit(last);
                library?.RefreshCatalog();
            }
            Error.Text = string.Format(LibraryText.DropSummary, tracks.Count, paths.Length - tracks.Count);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = LibraryText.Error; }
    }

    private int? DropIndex(Point point)
    {
        if (!new Rect(RundownList.RenderSize).Contains(point))
            return null;
        var source = RundownList.InputHitTest(point);
        if (GridDrag.Ancestor<DataGridColumnHeader>(RundownList, source) is not null ||
            GridDrag.Ancestor<ScrollBar>(RundownList, source) is not null)
            return null;

        if (GridDrag.Ancestor<DataGridRow>(RundownList, source) is not { Item: RundownRow row } container)
            return rundownRows.Count;
        double y = RundownList.TranslatePoint(point, container).Y;
        return rundownRows.IndexOf(row) + (y >= container.ActualHeight / 2 ? 1 : 0);
    }

    private void DropLibraryTouch(MediaRow track, Point screen)
    {
        // Le cart wall est une fenêtre à part : s'il est ouvert sous le doigt, il prend le dépôt (CW-06).
        if (cartWall?.TryDropTouch(track, screen) == true || cartridgeWindow?.TryDropTouch(track, screen) == true)
            return;
        if (DropIndex(RundownList.PointFromScreen(screen)) is { } index)
            InsertRundownTrack(track, index);
    }

    internal void DropRundownRow(RundownRow row, int index)
    {
        if (row.IsAdBreak)
        {
            if (!row.IsPlayed)
                MoveAdBreak(row, index);
        }
        else if (!row.IsPlayed)
            MoveRundownRow(row, index);
        else if (index >= rundownNext && rundownRows.Contains(row))
            InsertRundownRow(row.CopyForReplay(), index);
    }

    internal void InsertRundownTrack(MediaRow track, int index) => InsertRundownRow(new RundownRow(track), index);

    /// <summary>Place permise la plus proche : après la lecture, jamais entre deux sons d'un écran (POR-04).</summary>
    private int InsertionIndex(int index) =>
        AdBreaks.Outside(rundownRows, Math.Clamp(index, rundownNext, rundownRows.Count));

    private void InsertRundownRow(RundownRow row, int index)
    {
        index = InsertionIndex(index);
        RecordRundownUndo();
        BeginRundownEdit(index);
        rundownRows.Insert(InsertionIndex(index), row);
        FinishRundownEdit(row);
    }

    internal void MoveRundownRow(RundownRow row, int insertionIndex)
    {
        ObserveRundownStarts();
        int index = rundownRows.IndexOf(row);
        if (index < rundownNext || row.IsAdBreak)
            return;
        int destination = Destination();
        if (index == destination)
            return;

        RecordRundownUndo();
        BeginRundownEdit(Math.Min(index, destination));
        if (index >= rundownNext)
        {
            rundownRows.Move(index, Destination());
            FinishRundownEdit(row);
        }
        else
            FinishRundownEdit(null);

        int Destination() => InsertionIndex(insertionIndex) is var at && at > index ? at - 1 : at;
    }

    private void RundownFirstClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is RundownRow row)
            MoveRundownRow(row, rundownNext);
    }

    private void RundownRemoveClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is RundownRow row)
            RemoveRundownRow(row);
    }

    internal void RemoveRundownRow(RundownRow row)
    {
        ObserveRundownStarts();
        if (row.Priority == RundownPriority.Required || row.HasStarted)
            return;
        int index = rundownRows.IndexOf(row);
        if (index < rundownNext)
            return;
        RecordRundownUndo();
        ReleaseFixed(row);
        BeginRundownEdit(index);
        if (index >= rundownNext)
            rundownRows.RemoveAt(index);
        FinishRundownEdit(null);
    }

    private void RundownRequiredClick(object sender, RoutedEventArgs e) => TogglePriority(RundownPriority.Required);

    private void RundownCutCandidateClick(object sender, RoutedEventArgs e) => TogglePriority(RundownPriority.CutCandidate);

    private void TogglePriority(RundownPriority priority)
    {
        ObserveRundownStarts();
        if (RundownList.SelectedItem is not RundownRow { HasStarted: false, IsAdBreak: false } row ||
            rundownRows.IndexOf(row) < rundownNext ||
            (priority == RundownPriority.CutCandidate && row.Priority == RundownPriority.Required))
            return;

        RecordRundownUndo();
        row.Priority = row.Priority == priority ? RundownPriority.Normal : priority;
        RefreshRundownActions();
    }

    private void BeginRundownEdit(int index)
    {
        // Deux titres au plus sont préparés : une modification après le second ne les concerne pas.
        int second = NextEligibleTrack(NextTrackIndex + 1);
        if (index > second)
            return;
        rundownPreparation?.Cancel();
        rundownPreparation = null;
        // Cancel arbitrates against the callback without withdrawing an unaffected first launch.
        for (int i = index; i < Math.Min(second + 1, rundownRows.Count); i++)
        {
            var row = rundownRows[i];
            row.Audio?.Cancel();
            if (row.Audio?.Started != true)
                row.Audio = null;
        }
        ObserveRundownStarts();
        if (rundownArmed && rundownSource is { } source &&
            RundownTiming.CanAdvance(rundownMode, rundownRows[rundownNext - 1].Transition) &&
            (publishedLaunch is not null || IsPlaying(SnapshotFor(source))))
            rundownPreparingAfterEdit = true;
    }

    private void FinishRundownEdit(RundownRow? selected)
    {
        if (selected is not null)
        {
            RundownList.SelectedItem = selected;
            RundownList.ScrollIntoView(selected);
        }
        RefreshRundownEstimates();
        if (timer.IsEnabled)
            RefreshRundownQueue();
        RefreshRundownActions();
    }

    private void RundownSelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshRundownActions();

    private async void RundownPflClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is RundownRow { IsPlayable: true } row)
        {
            RundownPflStatus.Text = "";
            RundownPflStatus.Text = await preview.PlayAsync(this, row.Media, PreviewPoint.Full, lifetime.Token);
        }
    }

    private async void RundownPflStopClick(object sender, RoutedEventArgs e) =>
        RundownPflStatus.Text = await preview.StopAsync(this);

    private void RefreshRundownActions()
    {
        bool selected = RundownList.SelectedItem is RundownRow;
        int index = selected ? rundownRows.IndexOf((RundownRow)RundownList.SelectedItem) : -1;
        bool editable = selected && index >= rundownNext && RundownList.SelectedItem is RundownRow { HasStarted: false };
        bool locked = RundownList.SelectedItem is RundownRow { IsAdBreak: true }; // Écran du portail : rien ne s'y change.
        RundownFirst.IsEnabled = editable && !locked && index > rundownNext;
        var priority = (RundownList.SelectedItem as RundownRow)?.Priority;
        RundownRemove.IsEnabled = editable && priority != RundownPriority.Required;
        RundownRequired.IsEnabled = editable && !locked;
        RundownRequired.Content = priority == RundownPriority.Required ? RundownText.Unlock : RundownText.Lock;
        RundownCutCandidate.IsEnabled = editable && priority != RundownPriority.Required;
        RundownCutCandidate.Content = priority == RundownPriority.CutCandidate ? RundownText.UnmarkCut : RundownText.MarkCut;
        RundownFixed.IsEnabled = editable && !locked && RundownList.SelectedItem is RundownRow { IsTrack: true };
        RundownReplace.IsEnabled = rundownStore is not null && RundownList.SelectedItem is RundownRow candidate && CanReplace(candidate);
        RundownFitTime.IsEnabled = rundownStore is not null && rundownNext < rundownRows.Count;
        RefreshRundownHistory();
        RundownEdit.IsEnabled = editable && RundownList.SelectedItem is RundownRow { IsTrack: false };
        bool missing = RundownList.SelectedItem is RundownRow { IsMissing: true, Display.OnAirDesk: not null };
        LinkRundownMedia.Visibility = SimplifiedView.Resolve(missing, LinkRundownMedia);
        LinkRundownMedia.IsEnabled = missing && editable && !linkingRundownMedia;
        RefreshHeadphones();
        ShowSelection();
    }

    /// <summary>Cadre de la ligne sélectionnée (PER-16) : rien à montrer sans sélection ni pour une ligne masquée.</summary>
    private void ShowSelection()
    {
        var row = RundownList.SelectedItem is RundownRow { IsConcealed: false } shown ? shown : null;
        SelectionPanel.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        SelectionHint.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
        SelectionTitle.Text = row is null ? "" : string.Join(" ", new[] { row.Badge, row.Title }.Where(part => part.Length > 0));
    }
}
