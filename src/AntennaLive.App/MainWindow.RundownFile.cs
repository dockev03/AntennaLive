using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Serilog;

namespace AntennaLive.App;

/// <summary>Conducteur enregistré (CON-16) : ouverture, enregistrement automatique et lignes spéciales (CON-13).</summary>
public partial class MainWindow : IRundownHost
{
    private static readonly TimeSpan DefaultSpeech = TimeSpan.FromMinutes(1);
    private RundownStore? rundownStore;
    private RundownAutosave? rundownAutosave;
    private RundownInfo? openRundown;
    private RundownListWindow? rundownList;
    /// <summary>Titre encore à l'antenne venu du conducteur précédent : affiché, jamais enregistré dans le nouveau.</summary>
    private RundownRow? foreignRow;
    private bool replacingRundown;
    private bool openingRundown;

    /// <summary>Remplacés par les tests : aucune boîte de dialogue ne s'ouvre alors.</summary>
    internal Func<string, bool> ConfirmRundown { get; set; }
    internal Func<RundownItemKind, RundownRow?, (string Text, TimeSpan Duration)?> AskRundownItem { get; set; }

    private void InitializeRundownFile(RundownStore? store)
    {
        rundownRows.CollectionChanged += RundownRowsChanged;
        rundownStore = store;
        RundownManage.Visibility = store is null ? Visibility.Collapsed : Visibility.Visible;
        if (store is null)
            return;
        rundownAutosave = new RundownAutosave((id, items) => store.Rundowns.SaveItemsAsync(id, items, CancellationToken.None),
            () => [.. rundownRows.Where(row => row != foreignRow).Select(row => row.ToItem())],
            TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5));
        rundownAutosave.Saved += saved => RundownSaveStatus.Text = saved ? "" : RundownText.SaveFailed;
    }

    /// <summary>Rouvre le dernier conducteur. Rien ne part : le mode est Manuel et la file reste désarmée.</summary>
    private async Task LoadRundownAsync(CancellationToken token)
    {
        if (rundownStore is null)
            return;
        try
        {
            ReplaceRundown(await rundownStore.OpenLastAsync(token));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Warning("Conducteurs enregistrés inaccessibles : {ErrorType}", error.GetType().Name);
            RundownSaveStatus.Text = RundownText.LoadFailed;
        }
    }

    long? IRundownHost.OpenId => openRundown?.Id;

    bool IRundownHost.Confirm(string question) => ConfirmRundown(question);

    Task<bool> IRundownHost.FlushAsync() => rundownAutosave?.FlushAsync() ?? Task.FromResult(true);

    void IRundownHost.Renamed(RundownInfo info)
    {
        if (info.Id == openRundown?.Id)
            ShowRundownName(info);
    }

    /// <summary>Ouvre un autre conducteur. Le titre à l'antenne va jusqu'à sa fin, la suite attend l'animateur.</summary>
    public async Task<bool> OpenRundownAsync(long id)
    {
        if (rundownStore is null || rundownAutosave is null || openingRundown)
            return false;
        if (openRundown?.Id == id)
            return true;
        if (rehearsing)
        {
            NotifyRehearsal(RehearsalText.OpenRefused); // L'original est rechargé à la fin de la répétition, pas avant.
            return false;
        }
        if (AdBreakOnAir)
        {
            RundownSaveStatus.Text = RundownText.AdBreakOnAir;
            return false;
        }
        if (RundownOnAir && !ConfirmRundown(RundownText.ConfirmOpen))
            return false;
        openingRundown = true;
        try
        {
            if (!await rundownAutosave.FlushAsync() || await rundownStore.LoadAsync(id, lifetime.Token) is not { } document)
            {
                RundownSaveStatus.Text = RundownText.OpenFailed;
                return false;
            }
            ReplaceRundown(document);
            await rundownStore.RememberAsync(id, lifetime.Token);
            return true;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return false; }
        catch (Exception error)
        {
            Log.Warning("Ouverture du conducteur en échec : {ErrorType}", error.GetType().Name);
            RundownSaveStatus.Text = RundownText.OpenFailed;
            return openRundown?.Id == id;
        }
        finally { openingRundown = false; }
    }

    private bool RundownOnAir => rundownSource is { } source &&
        SnapshotFor(source).State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused;

    private void ReplaceRundown(RundownDocument document)
    {
        DisarmRundown();
        rundownPreparation?.Cancel();
        rundownPreparation = null;
        for (int i = rundownNext; i < rundownRows.Count; i++)
        {
            // Même arbitrage qu'à l'édition : un départ déjà pris par le rendu reste acquis.
            rundownRows[i].Audio?.Cancel();
            if (rundownRows[i].Audio?.Started != true)
                rundownRows[i].Audio = null;
        }
        ObserveRundownStarts();
        rundownArmed = false;
        ForgetFixedTimes();
        rundownReference = null;
        faderLaunch = null;
        faderStart.ClearPlans();

        var onAir = RundownOnAir ? rundownRows[rundownNext - 1] : null;
        if (onAir is null)
            rundownSource = null;
        rundownAutosave?.Switch(document.Info.Id); // Lit encore les anciennes lignes.

        replacingRundown = true;
        try
        {
            foreignRow = onAir;
            int played = document.Rows.ToList().FindLastIndex(row => row.StartedAt is not null) + 1;
            rundownNext = 0;
            for (int i = rundownRows.Count - 1; i >= 0; i--)
            {
                if (rundownRows[i] != onAir)
                    rundownRows.RemoveAt(i);
            }
            for (int i = 0; i < document.Rows.Count; i++)
                rundownRows.Insert(i < played ? i : i + (onAir is null ? 0 : 1), document.Rows[i]);
            foreach (var row in document.Rows.Take(played))
                row.IsPlayed = true;
            rundownNext = played + (onAir is null ? 0 : 1);
        }
        finally { replacingRundown = false; }

        ShowRundownName(document.Info);
        ForgetRundownHistory();
        RundownSaveStatus.Text = "";
        FinishRundownEdit(null);
        if (rundownNext < rundownRows.Count)
            RundownList.ScrollIntoView(rundownRows[rundownNext]);
    }

    private void ShowRundownName(RundownInfo info)
    {
        openRundown = info;
        RundownEndGoal.Text = info.TargetEndAt is { } goal
            ? string.Format(RundownText.OnAirDeskEndGoal, TimeZoneInfo.ConvertTime(goal, time.LocalTimeZone)) : "";
        // Le nom par défaut contient déjà la date : ne pas l'afficher deux fois.
        _ = RefreshPortalRundownAsync();
        RundownName.Text = info.AirDate is { } date && RundownStore.Format(date) is var day && !info.Name.Contains(day)
            ? string.Format(RundownText.NameAndDate, info.Name, day) : info.Name;
    }

    private void RundownRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (RundownRow row in e.OldItems ?? Array.Empty<RundownRow>())
        {
            row.PropertyChanged -= RundownRowChanged;
            row.PropertyChanging -= RundownRowChanging;
        }
        foreach (RundownRow row in e.NewItems ?? Array.Empty<RundownRow>())
        {
            row.PropertyChanged += RundownRowChanged;
            row.PropertyChanging += RundownRowChanging;
            row.IsConcealed = row.Kind == RundownItemKind.Comment && RundownShowComments.IsChecked == false;
        }
        if (!replacingRundown)
            rundownAutosave?.Changed();
    }

    private void RundownRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!replacingRundown && e.PropertyName is nameof(RundownRow.Transition) or nameof(RundownRow.StartedAt)
            or nameof(RundownRow.Fixed) or nameof(RundownRow.Priority))
            rundownAutosave?.Changed();
    }

    private void RundownShowCommentsClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in rundownRows)
            row.IsConcealed = row.Kind == RundownItemKind.Comment && RundownShowComments.IsChecked == false;
        ShowSelection();
    }

    private void RundownAddMenuClick(object sender, RoutedEventArgs e) => RundownAddMenu.IsOpen = !RundownAddMenu.IsOpen;

    private void RundownAddStopClick(object sender, RoutedEventArgs e)
    {
        RundownAddMenu.IsOpen = false;
        AddRundownItem(RundownItemKind.Stop, "", default);
    }

    private void RundownAddMicrophoneClick(object sender, RoutedEventArgs e) => AskAndAddRundownItem(RundownItemKind.Microphone);
    private void RundownAddNoteClick(object sender, RoutedEventArgs e) => AskAndAddRundownItem(RundownItemKind.Note);
    private void RundownAddCommentClick(object sender, RoutedEventArgs e) => AskAndAddRundownItem(RundownItemKind.Comment);

    private void AskAndAddRundownItem(RundownItemKind kind)
    {
        RundownAddMenu.IsOpen = false;
        if (AskRundownItem(kind, null) is { } answer)
            AddRundownItem(kind, answer.Text, answer.Duration);
    }

    /// <summary>Après la ligne sélectionnée si elle est à venir, sinon à la fin du conducteur.</summary>
    private void AddRundownItem(RundownItemKind kind, string text, TimeSpan duration)
    {
        if (kind == RundownItemKind.Comment && RundownShowComments.IsChecked == false)
        {
            RundownShowComments.IsChecked = true; // Une ligne ajoutée doit se voir.
            RundownShowCommentsClick(this, new RoutedEventArgs());
        }
        ObserveRundownStarts();
        int selected = RundownList.SelectedItem is RundownRow row ? rundownRows.IndexOf(row) : -1;
        InsertRundownRow(RundownRow.Special(kind, text, duration),
            selected >= rundownNext ? selected + 1 : rundownRows.Count);
    }

    private void RundownEditClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is not RundownRow { IsTrack: false } row || AskRundownItem(row.Kind, row) is not { } answer)
            return;
        ObserveRundownStarts(); // La lecture a pu avancer pendant la saisie.
        int index = rundownRows.IndexOf(row);
        if (index < rundownNext)
            return;
        RecordRundownUndo();
        var edited = row.WithText(answer.Text, answer.Duration);
        rundownRows[index] = edited;
        FinishRundownEdit(edited);
    }

    private (string Text, TimeSpan Duration)? ShowItemDialog(RundownItemKind kind, RundownRow? row)
    {
        var dialog = new RundownItemDialog(kind, row?.Display.Title ?? "", row?.Duration ?? DefaultSpeech) { Owner = this };
        return dialog.ShowDialog() == true ? (dialog.Text, dialog.Duration) : null;
    }

    private bool ShowConfirmation(string question) => MessageBox.Show(rundownList as Window ?? this, question,
        RundownText.ListTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void RundownManageClick(object sender, RoutedEventArgs e)
    {
        if (rundownList is not null)
        {
            rundownList.Activate();
            return;
        }
        if (rundownStore is null)
            return;
        rundownList = new RundownListWindow(new RundownListViewModel(rundownStore, this)) { Owner = this };
        rundownList.Closed += (_, _) => rundownList = null;
        rundownList.Show();
    }
}
