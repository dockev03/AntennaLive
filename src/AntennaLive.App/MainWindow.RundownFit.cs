using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Remplacement rapide d'une ligne (CON-25) et ajustement à la prochaine heure fixe (CON-23), ADR-65. Les propositions
/// viennent des règles de la génération automatique (ADR-64) ; l'animateur choisit toujours, et chaque geste appliqué se
/// défait en un Ctrl+Z (ADR-62). Rien ne touche à la partie figée du conducteur ni au rendu audio.
/// </summary>
public partial class MainWindow
{
    /// <summary>Remplacés par les tests : aucune boîte de dialogue ne s'ouvre alors.</summary>
    internal Func<ReplaceTrackModel, Task<TrackProposal?>> AskReplacement { get; set; }
    internal Func<FitToTimeModel, Task<IReadOnlyList<FitOption>?>> AskFit { get; set; }

    private bool proposingRundownChange;

    private Task<TrackProposal?> ShowReplaceDialog(ReplaceTrackModel model)
    {
        var dialog = new ReplaceTrackDialog(model, media => preview.PlayAsync(this, media, PreviewPoint.Full, lifetime.Token),
            () => preview.StopAsync(this))
        { Owner = this };
        return Task.FromResult(dialog.ShowDialog() == true ? dialog.Choice : null);
    }

    // Les propositions se chargent dès que la catégorie est choisie, fenêtre ouverte.
    private Task<IReadOnlyList<FitOption>?> ShowFitDialog(FitToTimeModel model)
    {
        var dialog = new FitToTimeDialog(model) { Owner = this };
        return Task.FromResult(dialog.ShowDialog() == true ? model.Checked : null);
    }

    /// <summary>Ligne que le remplacement accepte : à venir, pas partie, pas verrouillée ; un titre ou une ligne « à choisir ».</summary>
    private bool CanReplace(RundownRow row) =>
        rundownRows.IndexOf(row) >= rundownNext && !row.HasStarted && !row.IsPlayed &&
        row.Priority != RundownPriority.Required && row.Kind is RundownItemKind.Track or RundownItemKind.Note;

    private async void RundownReplaceClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is RundownRow row)
            await ReplaceRundownRowAsync(row);
    }

    internal async Task ReplaceRundownRowAsync(RundownRow row)
    {
        ObserveRundownStarts();
        if (rundownStore is not { } store || proposingRundownChange || !CanReplace(row))
            return;
        proposingRundownChange = true;
        try
        {
            var document = openRundown?.Id;
            var categories = await store.Categories.ListAsync(lifetime.Token);
            var filler = store.Playlist;
            var rules = await filler.LoadRulesAsync(lifetime.Token);
            RefreshRundownEstimates();
            var now = rundownClock.Now;
            var at = EstimatedStart(row) ?? now;
            var airDate = openRundown?.AirDate ?? store.Today;
            var planned = RundownPlays(row);
            string? replacedKey = row.IsPlayable ? PlaylistGenerator.TitleKey(row.Media.Id, row.Media.WorkId) : null;
            TimeSpan? target = row.IsTrack ? row.Duration : null;

            async Task<IReadOnlyList<TrackProposal>> Load(long category, CancellationToken token)
            {
                var pool = await filler.LoadPoolAsync([category], categories, airDate, at - rules.Lookback, now, rules, token);
                return [.. PlaylistSuggester.Suggest(pool.Candidates, category, pool.Parents, target, replacedKey,
                        [.. pool.History, .. planned], rules, at)
                    .Select(suggestion => new TrackProposal(pool.Media[suggestion.Candidate.MediaId], suggestion))];
            }

            var choices = FitCategories(categories);
            var model = new ReplaceTrackModel(row.Display.Title, choices, Load);
            model.Category = choices.FirstOrDefault(c => row.IsPlayable && c.Id == row.Media.CategoryId);
            if (await AskReplacement(model) is not { } choice)
                return;

            ObserveRundownStarts();
            int index = rundownRows.IndexOf(row);
            if (document != openRundown?.Id || index < 0 || !CanReplace(row))
            {
                Error.Text = FitText.Changed;
                return;
            }
            var replacement = new RundownRow(MediaRowFor(choice.Media, categories)) { Transition = row.Transition };
            if (row.IsTrack)
                replacement.Fixed = row.Fixed;
            replacement.Priority = row.Priority;
            RecordRundownUndo();
            ReleaseFixed(row);
            BeginRundownEdit(index);
            rundownRows[index] = replacement;
            FinishRundownEdit(replacement);
            Error.Text = string.Format(FitText.Replaced, choice.Title);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Remplacement rapide impossible : {ErrorType}", error.GetType().Name);
            Error.Text = FitText.Unavailable;
        }
        finally
        {
            proposingRundownChange = false;
        }
    }

    private async void RundownFitClick(object sender, RoutedEventArgs e) => await FitRundownToTimeAsync();

    internal async Task FitRundownToTimeAsync()
    {
        ObserveRundownStarts();
        if (rundownStore is not { } store || proposingRundownChange)
            return;
        proposingRundownChange = true;
        try
        {
            var document = openRundown?.Id;
            var live = CurrentForecastInput(out _);
            // Instantané : la fenêtre refait la prévision sur l'état du conducteur au moment de la proposition.
            var rows = rundownRows.ToList();
            var input = live with { Entries = rows, Points = [.. live.Points] };
            var plan = RundownFit.Plan(input, index => Removable(rows[index]),
                index => rows[index].Priority == RundownPriority.CutCandidate);
            if (plan is null)
            {
                Error.Text = FitText.NoFixed;
                return;
            }
            string fixedTime = TimeZoneInfo.ConvertTime(plan.Point.At, time.LocalTimeZone).ToString("HH:mm:ss");
            string drift = FitFormat.Signed(plan.Drift);
            switch (plan.Kind)
            {
                case RundownFitKind.None:
                    Error.Text = string.Format(FitText.FitOk, drift, fixedTime);
                    return;
                case RundownFitKind.Unreachable:
                    Error.Text = string.Format(FitText.FitUnreachable, drift, fixedTime);
                    return;
            }

            var fixedRow = rows[plan.Point.Index];
            FitToTimeModel model;
            if (plan.Kind == RundownFitKind.Remove)
            {
                var removals = plan.Remove.Select(index => new FitOption(rows[index].Title, Detail(rows[index]), index, null)).ToList();
                model = new FitToTimeModel(plan, fixedTime, removals, picked =>
                    RundownFit.Forecast(input, [.. picked.Select(option => option.RowIndex!.Value)])?.Drift);
            }
            else
            {
                var categories = await store.Categories.ListAsync(lifetime.Token);
                var filler = store.Playlist;
                var rules = await filler.LoadRulesAsync(lifetime.Token);
                var now = input.Now;
                var upcoming = input.Schedule().Upcoming;
                int offset = plan.Point.Index - input.Next;
                var at = offset >= 0 && offset < upcoming.Count ? upcoming[offset].At : now; // arrivée prévue sur la ligne calée
                var airDate = openRundown?.AirDate ?? store.Today;
                var planned = RundownPlays(null);
                async Task<IReadOnlyList<TrackProposal>> Load(long category, CancellationToken token)
                {
                    var pool = await filler.LoadPoolAsync([category], categories, airDate, at - rules.Lookback, now, rules, token);
                    return [.. PlaylistSuggester.FillGap(pool.Candidates, category, pool.Parents, plan.Missing, input.Crossfade,
                            RundownFit.Tolerance, [.. pool.History, .. planned], rules, at)
                        .Select(suggestion => new TrackProposal(pool.Media[suggestion.Candidate.MediaId], suggestion))];
                }
                var choices = FitCategories(categories);
                model = new FitToTimeModel(plan, fixedTime, [], picked => RundownFit.Forecast(input, null,
                    [.. picked.Select(option => (IRundownEntry)new RundownRow(MediaRowFor(option.Addition!.Media, categories)))])?.Drift,
                    choices, Load);
                // Catégorie du dernier titre avant l'heure fixe, à défaut la première.
                var last = rows.Take(plan.Point.Index).LastOrDefault(row => row.IsPlayable && row.Media.CategoryId is not null);
                model.Category = choices.FirstOrDefault(c => c.Id == last?.Media.CategoryId) ?? choices.FirstOrDefault();
                if (await AskFit(model) is { Count: > 0 } additions)
                    ApplyAdditions(document, fixedRow, additions, categories);
                return;
            }

            if (await AskFit(model) is { Count: > 0 } picked)
                ApplyRemovals(document, rows, picked);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Ajustement à l'heure fixe impossible : {ErrorType}", error.GetType().Name);
            Error.Text = FitText.Unavailable;
        }
        finally
        {
            proposingRundownChange = false;
        }

        static string Detail(RundownRow row) => row.Priority == RundownPriority.CutCandidate
            ? $"{row.DurationText} · {FitText.CutMark}" : row.DurationText;
    }

    /// <summary>Une ligne que l'ajustement peut retirer : ni verrouillée, ni partie, ni jouée.</summary>
    private static bool Removable(RundownRow row) =>
        row.Priority != RundownPriority.Required && !row.HasStarted && !row.IsPlayed;

    private void ApplyRemovals(long? document, IReadOnlyList<RundownRow> snapshot, IReadOnlyList<FitOption> picked)
    {
        ObserveRundownStarts();
        var targets = picked.Select(option => snapshot[option.RowIndex!.Value]).ToList();
        if (document != openRundown?.Id || targets.Exists(row => rundownRows.IndexOf(row) < rundownNext || !Removable(row)))
        {
            Error.Text = FitText.Changed;
            return;
        }
        RecordRundownUndo();
        BeginRundownEdit(targets.Min(row => rundownRows.IndexOf(row)));
        foreach (var row in targets)
            rundownRows.Remove(row);
        FinishRundownEdit(null);
        Error.Text = string.Format(FitText.FitRemoved, targets.Count);
    }

    private void ApplyAdditions(long? document, RundownRow fixedRow, IReadOnlyList<FitOption> picked,
        IReadOnlyList<Category> categories)
    {
        ObserveRundownStarts();
        int index = rundownRows.IndexOf(fixedRow);
        if (document != openRundown?.Id || index < rundownNext)
        {
            Error.Text = FitText.Changed;
            return;
        }
        RecordRundownUndo();
        BeginRundownEdit(index);
        RundownRow? last = null;
        foreach (var option in picked)
        {
            last = new RundownRow(MediaRowFor(option.Addition!.Media, categories));
            rundownRows.Insert(index++, last);
        }
        FinishRundownEdit(last);
        Error.Text = string.Format(FitText.FitAdded, picked.Count);
    }

    /// <summary>Heure estimée de départ d'une ligne à venir ; nulle si elle sera sautée ou n'est plus à venir.</summary>
    private DateTimeOffset? EstimatedStart(RundownRow row)
    {
        int offset = rundownRows.IndexOf(row) - rundownNext;
        return rundownSchedule is { } schedule && offset >= 0 && offset < schedule.Upcoming.Count && !schedule.Upcoming[offset].Skipped
            ? schedule.Upcoming[offset].At : null;
    }

    /// <summary>Les titres du conducteur comme diffusions, passées ou prévues, sauf <paramref name="except"/>.</summary>
    private List<PlaylistPlay> RundownPlays(RundownRow? except)
    {
        List<PlaylistPlay> plays = [];
        foreach (var row in rundownRows)
        {
            if (row == except || !row.IsPlayable || row.IsAdBreak)
                continue;
            if ((row.StartedAt ?? EstimatedStart(row)) is not { } at)
                continue;
            plays.Add(new(PlaylistGenerator.TitleKey(row.Media.Id, row.Media.WorkId), PlaylistGenerator.ArtistKey(row.Media.Artist), at));
        }
        return plays;
    }

    private static List<FitCategory> FitCategories(IReadOnlyList<Category> categories) =>
        [.. categories.OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(category => new FitCategory(category.Id, category.Name))];

    private static MediaRow MediaRowFor(MediaItem media, IReadOnlyList<Category> categories) =>
        new(media, categories.FirstOrDefault(category => category.Id == media.CategoryId) is { } found
            ? new CategoryChoice(found, found.Name, found.Name)
            : new CategoryChoice(null, LibraryText.Unclassified, LibraryText.Unclassified));
}
