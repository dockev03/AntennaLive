using System.Collections.ObjectModel;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

/// <summary>Catégorie proposée dans les fenêtres de remplacement et d'ajustement.</summary>
public sealed record FitCategory(long Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Un titre proposé, avec ce que l'animateur doit en voir pour choisir.</summary>
public sealed record TrackProposal(MediaItem Media, PlaylistSuggestion Suggestion)
{
    public string Title => Media.Title;
    public string Artist => Media.Artist ?? "";
    public string DurationText => RundownRow.FormatDuration(Suggestion.Candidate.Duration);
    public string DifferenceText => FitFormat.Signed(Suggestion.Difference);
    public string Rule => Suggestion.Breaks switch
    {
        PlaylistRelaxation.TitleRest => FitText.BreaksRest,
        PlaylistRelaxation.ArtistSeparation => FitText.BreaksArtist,
        _ => ""
    };
}

internal static class FitFormat
{
    /// <summary>Écart signé, « +0:12 » ou « -1:05 », arrondi à la seconde.</summary>
    public static string Signed(TimeSpan value)
    {
        var rounded = TimeSpan.FromSeconds(Math.Round(value.TotalSeconds));
        return (rounded < TimeSpan.Zero ? "-" : "+") + RundownRow.FormatDuration(rounded.Duration());
    }
}

/// <summary>
/// Remplacement rapide (CON-25) : propositions de la catégorie choisie, rechargées à chaque changement de catégorie. Les
/// propositions sont calculées par l'appelant (lectures hors du thread de l'interface).
/// </summary>
public sealed class ReplaceTrackModel(string title, IReadOnlyList<FitCategory> categories,
    Func<long, CancellationToken, Task<IReadOnlyList<TrackProposal>>> load) : ObservableObject
{
    private CancellationTokenSource? loading;

    public string Title { get; } = string.Format(FitText.ReplaceTitle, title);
    public IReadOnlyList<FitCategory> Categories { get; } = categories;
    public ObservableCollection<TrackProposal> Proposals { get; } = [];

    private FitCategory? category;
    public FitCategory? Category
    {
        get => category;
        set
        {
            if (SetProperty(ref category, value))
                _ = LoadAsync();
        }
    }

    private TrackProposal? selected;
    public TrackProposal? Selected { get => selected; set => SetProperty(ref selected, value); }

    private string status = "";
    public string Status { get => status; set => SetProperty(ref status, value); }

    /// <summary>Recharge les propositions de la catégorie choisie ; une recherche plus récente annule la précédente.</summary>
    public async Task LoadAsync()
    {
        loading?.Cancel();
        Proposals.Clear();
        Selected = null;
        if (Category is not { } category)
        {
            Status = "";
            return;
        }
        var cancel = loading = new CancellationTokenSource();
        Status = FitText.Loading;
        try
        {
            var found = await load(category.Id, cancel.Token);
            if (cancel.IsCancellationRequested)
                return;
            foreach (var proposal in found)
                Proposals.Add(proposal);
            Selected = Proposals.FirstOrDefault();
            Status = Proposals.Count == 0 ? FitText.NoSuggestion : "";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Propositions de remplacement indisponibles : {ErrorType}", error.GetType().Name);
            Status = FitText.Unavailable;
        }
    }

    public void Close() => loading?.Cancel();
}

/// <summary>Une ligne de la proposition d'ajustement : une ligne à retirer, ou un titre à ajouter.</summary>
public sealed class FitOption(string title, string detail, int? rowIndex, TrackProposal? addition) : ObservableObject
{
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    /// <summary>Index de la ligne à retirer dans le conducteur, au moment de la proposition.</summary>
    public int? RowIndex { get; } = rowIndex;
    public TrackProposal? Addition { get; } = addition;

    private bool isChecked = true;
    public bool IsChecked { get => isChecked; set => SetProperty(ref isChecked, value); }
}

/// <summary>
/// Ajustement à l'heure fixe (CON-23) : la proposition de <see cref="RundownFit"/>, à cocher, avec l'écart obtenu refait
/// par la prévision réelle à chaque changement. En cas de manque, les titres se rechargent avec la catégorie.
/// </summary>
public sealed class FitToTimeModel : ObservableObject
{
    private readonly Func<IReadOnlyList<FitOption>, TimeSpan?> evaluate;
    private readonly Func<long, CancellationToken, Task<IReadOnlyList<TrackProposal>>>? load;
    private CancellationTokenSource? loading;

    public FitToTimeModel(RundownFitPlan plan, string fixedTime, IReadOnlyList<FitOption> removals,
        Func<IReadOnlyList<FitOption>, TimeSpan?> evaluate, IReadOnlyList<FitCategory>? categories = null,
        Func<long, CancellationToken, Task<IReadOnlyList<TrackProposal>>>? load = null)
    {
        Plan = plan;
        this.evaluate = evaluate;
        this.load = load;
        Title = string.Format(FitText.FitTitle, fixedTime);
        Summary = plan.Kind == RundownFitKind.Add
            ? string.Format(FitText.FitMissing, RundownRow.FormatDuration(Rounded(plan.Missing)))
            : string.Format(FitText.FitOverflow, RundownRow.FormatDuration(Rounded(plan.Drift)));
        Categories = categories ?? [];
        foreach (var option in removals)
            Add(option);
        Refresh();
    }

    public RundownFitPlan Plan { get; }
    public string Title { get; }
    public string Summary { get; }
    public bool IsAddition => Plan.Kind == RundownFitKind.Add;
    public IReadOnlyList<FitCategory> Categories { get; }
    public ObservableCollection<FitOption> Options { get; } = [];

    private FitCategory? category;
    public FitCategory? Category
    {
        get => category;
        set
        {
            if (SetProperty(ref category, value))
                _ = LoadAsync();
        }
    }

    private string result = "";
    public string Result { get => result; set => SetProperty(ref result, value); }

    private string status = "";
    public string Status { get => status; set => SetProperty(ref status, value); }

    public IReadOnlyList<FitOption> Checked => [.. Options.Where(option => option.IsChecked)];

    public async Task LoadAsync()
    {
        loading?.Cancel();
        foreach (var option in Options)
            option.PropertyChanged -= OptionChanged;
        Options.Clear();
        Refresh();
        if (load is null || Category is not { } category)
            return;
        var cancel = loading = new CancellationTokenSource();
        Status = FitText.Loading;
        try
        {
            var found = await load(category.Id, cancel.Token);
            if (cancel.IsCancellationRequested)
                return;
            foreach (var proposal in found)
                Add(new FitOption(proposal.Title, $"{proposal.Artist} · {proposal.DurationText}", null, proposal));
            Status = Options.Count == 0 ? FitText.NoSuggestion : "";
            Refresh();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning("Propositions d'ajustement indisponibles : {ErrorType}", error.GetType().Name);
            Status = FitText.Unavailable;
        }
    }

    public void Close() => loading?.Cancel();

    private void Add(FitOption option)
    {
        option.PropertyChanged += OptionChanged;
        Options.Add(option);
    }

    private void OptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FitOption.IsChecked))
            Refresh();
    }

    private void Refresh() =>
        Result = evaluate(Checked) is { } drift ? string.Format(FitText.FitResult, FitFormat.Signed(drift)) : "";

    private static TimeSpan Rounded(TimeSpan value) => TimeSpan.FromSeconds(Math.Round(value.Duration().TotalSeconds));
}
