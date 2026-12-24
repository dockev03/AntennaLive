using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Une ligne à venir et ses réglages modifiables, tels qu'ils étaient à un instant donné.</summary>
internal sealed record RundownLineState(RundownRow Row, RundownTransition Transition, FixedTime? Fixed, RundownPriority Priority);

/// <summary>Annuler / rétablir les modifications du conducteur (CON-24, ADR-62).</summary>
public partial class MainWindow
{
    private readonly UndoHistory<RundownLineState[]> rundownHistory = new(UndoHistory<RundownLineState[]>.DefaultCapacity,
        new LineStatesComparer());
    private bool restoringRundown;

    private sealed class LineStatesComparer : IEqualityComparer<RundownLineState[]>
    {
        public bool Equals(RundownLineState[]? x, RundownLineState[]? y) => x is not null && y is not null && x.AsSpan().SequenceEqual(y);

        public int GetHashCode(RundownLineState[] obj) => obj.Length;
    }

    /// <summary>À appeler avant toute modification voulue par l'animateur : garde l'état d'avant.</summary>
    private void RecordRundownUndo()
    {
        if (restoringRundown || replacingRundown || openingRundown)
            return;
        ObserveRundownStarts();
        rundownHistory.Record(CaptureRundown());
        RefreshRundownHistory();
    }

    /// <summary>
    /// Lignes à venir seulement : ce qui est joué ou à l'antenne ne s'annule jamais. Les écrans publicitaires suivent le plan,
    /// pas l'historique (POR-04) : verrouillés, ils restent en place.
    /// </summary>
    private RundownLineState[] CaptureRundown() =>
        [.. rundownRows.Skip(rundownNext).Where(row => !row.IsAdBreak).Select(row => new RundownLineState(row, row.Transition, row.Fixed, row.Priority))];

    private void ForgetRundownHistory()
    {
        rundownHistory.Clear();
        RefreshRundownHistory();
    }

    private void RefreshRundownHistory()
    {
        RundownUndo.IsEnabled = rundownHistory.CanUndo;
        RundownRedo.IsEnabled = rundownHistory.CanRedo;
    }

    private void RundownRowChanging(object? sender, PropertyChangingEventArgs e)
    {
        // La transition se règle dans la grille : seul le « avant » de la propriété permet de le garder.
        if (e.PropertyName == nameof(RundownRow.Transition) && sender is RundownRow row &&
            !row.HasStarted && rundownRows.IndexOf(row) >= rundownNext)
            RecordRundownUndo();
    }

    private void RundownUndoClick(object sender, RoutedEventArgs e) => StepRundownHistory(redo: false);

    private void RundownRedoClick(object sender, RoutedEventArgs e) => StepRundownHistory(redo: true);

    private void UndoCanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = rundownHistory.CanUndo && Keyboard.FocusedElement is not TextBoxBase;

    private void RedoCanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = rundownHistory.CanRedo && Keyboard.FocusedElement is not TextBoxBase;

    private void UndoExecuted(object sender, ExecutedRoutedEventArgs e) => StepRundownHistory(redo: false);

    private void RedoExecuted(object sender, ExecutedRoutedEventArgs e) => StepRundownHistory(redo: true);

    private void StepRundownHistory(bool redo)
    {
        if (openingRundown)
            return;
        ObserveRundownStarts();
        // Un état qui ne changerait rien (titre parti depuis, ligne verrouillée) est sauté : un clic fait quelque chose ou le dit.
        while (redo ? rundownHistory.TryRedo(CaptureRundown(), out var target) : rundownHistory.TryUndo(CaptureRundown(), out target))
        {
            if (RestoreRundown(target))
            {
                Error.Text = "";
                RefreshRundownHistory();
                return;
            }
        }
        Error.Text = RundownText.UndoRefused;
        RefreshRundownHistory();
    }

    /// <summary>Ramène les lignes à venir à l'état voulu. Faux si rien n'a changé.</summary>
    private bool RestoreRundown(RundownLineState[] target)
    {
        var plan = TailRestore.Plan(rundownRows, rundownNext, [.. target.Select(state => state.Row)],
            row => row.Priority == RundownPriority.Required || row.HasStarted);
        bool changed = false;
        restoringRundown = true;
        try
        {
            BeginRundownEdit(rundownNext);
            for (int i = rundownNext; i < plan.Count; i++)
            {
                if (i < rundownRows.Count && rundownRows[i] == plan[i])
                    continue;
                int at = rundownRows.IndexOf(plan[i]);
                if (at > i)
                    rundownRows.Move(at, i);
                else
                    rundownRows.Insert(i, plan[i]);
                changed = true;
            }
            while (rundownRows.Count > plan.Count)
            {
                var removed = rundownRows[^1];
                ReleaseFixed(removed);
                removed.Audio?.Cancel();
                if (removed.Audio?.Started != true)
                    removed.Audio = null;
                rundownRows.RemoveAt(rundownRows.Count - 1);
                changed = true;
            }
            foreach (var state in target)
            {
                var row = state.Row;
                if (row.HasStarted || rundownRows.IndexOf(row) < rundownNext)
                    continue;
                if (row.Transition != state.Transition)
                    (row.Transition, changed) = (state.Transition, true);
                if (row.Fixed != state.Fixed)
                    (row.Fixed, changed) = (state.Fixed, true);
                if (row.Priority != state.Priority)
                    (row.Priority, changed) = (state.Priority, true);
            }
        }
        finally { restoringRundown = false; }
        if (changed)
            FinishRundownEdit(null);
        return changed;
    }
}
