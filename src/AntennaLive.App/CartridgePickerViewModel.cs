using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public sealed record PickerRow(MediaItem Track, string Category)
{
    public string Duration => CartridgeState.Format(Track.Duration)[..^2];
}

/// <summary>Recherche rapide de la médiathèque pour charger une cartouche (CAR-02), avec la règle de la médiathèque.</summary>
public sealed class CartridgePickerViewModel(MediaRepository media, CategoryRepository categories) : ObservableObject
{
    public const int MaxResults = 50;

    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? searchCancellation;
    private PickerRow[] all = [];

    public string Search
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                SearchTask = FilterAsync();
        }
    } = "";

    internal Task SearchTask { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<PickerRow> Results { get; private set => SetProperty(ref field, value); } = [];
    public PickerRow? Selected { get; set => SetProperty(ref field, value); }
    public string Note { get; private set => SetProperty(ref field, value); } = "";

    public void Close()
    {
        searchCancellation?.Cancel();
        lifetime.Cancel();
    }

    public async Task LoadAsync()
    {
        try
        {
            var token = lifetime.Token;
            var names = new Dictionary<long, string>();
            var list = await categories.ListAsync(token);
            var byId = list.ToDictionary(c => c.Id);
            foreach (var category in list)
                names[category.Id] = category.ParentId is long parent && byId.TryGetValue(parent, out var root)
                    ? string.Format(LibraryText.Hierarchy, root.Name, category.Name) : category.Name;
            var tracks = (await media.ListAsync(token)).Concat(await media.ListChroniclesAsync(token)).ToArray();
            all = tracks.Select(t => new PickerRow(t, t.CategoryId is long id && names.TryGetValue(id, out var name)
                ? name : LibraryText.Unclassified)).ToArray();
            await (SearchTask = FilterAsync());
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Note = CartridgeText.LoadError; }
    }

    private async Task FilterAsync()
    {
        searchCancellation?.Cancel();
        using var request = new CancellationTokenSource();
        searchCancellation = request;
        var source = all;
        var words = MediaSearch.Words(Search);
        try
        {
            var matches = await Task.Run(() => source.Select(row =>
            {
                request.Token.ThrowIfCancellationRequested();
                return (Row: row, Match: MediaSearch.Match(row.Track.Title, row.Track.Artist, row.Category, row.Track.Year, words));
            }).Where(entry => entry.Match != SearchMatch.None).OrderByDescending(entry => entry.Match)
                .Select(entry => entry.Row).Take(MaxResults + 1).ToArray(), request.Token);
            if (request.IsCancellationRequested)
                return;
            bool more = matches.Length > MaxResults;
            Results = more ? matches[..MaxResults] : matches;
            Selected = Results.FirstOrDefault();
            Note = more ? string.Format(CartridgeText.MoreResults, MaxResults)
                : Results.Count == 0 ? CartridgeText.NoResult : "";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(searchCancellation, request))
                searchCancellation = null;
        }
    }
}
