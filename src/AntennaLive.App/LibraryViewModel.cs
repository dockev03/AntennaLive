using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AntennaLive.App;

public sealed record CategoryChoice(Category? Value, string Label, string FullName)
{
    public string Color => Value?.Color ?? "#AFBED2";
}

public sealed record MediaRow(MediaItem Track, CategoryChoice Category)
{
    public bool HasIntroEnd => Track.Markers.IntroEnd.HasValue;
}

public sealed partial class LibraryViewModel(MediaRepository media, CategoryRepository categories,
    MediaImporter importer, AsRunRepository? asRun = null) : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();
    private MediaRow[] allRows = [];
    private CancellationTokenSource? searchCancellation;

    internal Task<AsRunSummary>? LoadHistoryAsync(long mediaId, CancellationToken token) =>
        asRun?.SummarizeAsync(mediaId, token);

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

    public IReadOnlyList<CategoryChoice> Choices { get; private set => SetProperty(ref field, value); } = [];

    public CategoryChoice? Target
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasCategory));
                OnPropertyChanged(nameof(CanAddChild));
            }
        }
    }

    public bool HasCategory => Target?.Value is not null;
    public bool CanAddChild => Target?.Value is { ParentId: null };

    public IReadOnlyList<MediaRow> Rows { get; private set => SetProperty(ref field, value); } = [];

    public string Status { get; internal set => SetProperty(ref field, value); } = "";

    public bool IsReady { get; private set => SetProperty(ref field, value); } = true;

    public void Close()
    {
        searchCancellation?.Cancel();
        lifetime.Cancel();
        lifetime.Dispose();
    }

    public Task LoadAsync() => RunAsync(token => ReloadAsync(null, token));

    private async Task ReloadAsync(long? selectedId, CancellationToken token)
    {
        var all = await categories.ListAsync(token);
        var unclassified = new CategoryChoice(null, LibraryText.Unclassified, LibraryText.Unclassified);
        var choices = new List<CategoryChoice> { unclassified };
        var children = all.ToLookup(c => c.ParentId);
        foreach (var root in children[null])
        {
            choices.Add(new(root, root.Name, root.Name));
            foreach (var child in children[root.Id])
                choices.Add(new(child, string.Format(LibraryText.ChildIndent, child.Name),
                    string.Format(LibraryText.Hierarchy, root.Name, child.Name)));
        }

        var byId = choices.Skip(1).ToDictionary(c => c.Value!.Id);
        var tracks = await media.ListAsync(token);
        var rows = await Task.Run(() => tracks.Select(t => new MediaRow(t,
            t.CategoryId is long id ? byId.GetValueOrDefault(id, unclassified) : unclassified)).ToArray(), token);
        token.ThrowIfCancellationRequested();
        Choices = choices;
        Target = choices.FirstOrDefault(c => c.Value?.Id == selectedId) ?? unclassified;
        allRows = rows;
        await (SearchTask = FilterAsync());
    }

    private async Task FilterAsync()
    {
        searchCancellation?.Cancel();
        if (lifetime.IsCancellationRequested)
            return;

        using var request = new CancellationTokenSource();
        searchCancellation = request;
        var source = allRows;
        var words = MediaSearch.Words(Search);
        try
        {
            var results = words.Length == 0 ? source : await Task.Run(() => source.Where(row =>
            {
                request.Token.ThrowIfCancellationRequested();
                return MediaSearch.Matches(row.Track.Title, row.Track.Artist, row.Category.FullName,
                    row.Track.Year, words);
            }).ToArray(), request.Token);
            if (!request.IsCancellationRequested)
                Rows = results;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(searchCancellation, request))
                searchCancellation = null;
        }
    }

    internal Func<CancellationToken, Task>? RefreshStudioTags { get; set; }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task ImportAsync(string[] paths, CancellationToken cancellationToken) => RunAsync(async token =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken);
        var categoryId = Target?.Value?.Id;
        Status = LibraryText.Importing;
        var progress = new Progress<ImportResult>(result =>
        {
            if (!linked.IsCancellationRequested && ImportCommand.IsRunning)
                Status = Format(result);
        });
        try
        {
            Status = Format(await importer.ImportAsync(paths, categoryId, progress, linked.Token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Status = LibraryText.Cancelled;
        }
        await ReloadAsync(categoryId, token);
        if (RefreshStudioTags is { } refresh)
            await refresh(token);
    });

    private static string Format(ImportResult result) =>
        string.Format(LibraryText.Summary, result.Saved, result.Skipped, result.Failed);

    public Task AssignAsync(long[] ids) => RunAsync(async token =>
    {
        if (ids.Length == 0)
        {
            Status = LibraryText.SelectTracks;
            return;
        }

        long? categoryId = Target?.Value?.Id;
        await media.AssignAsync(ids, categoryId, token);
        await ReloadAsync(categoryId, token);
        Status = LibraryText.Assigned;
    });

    public async Task<MediaRow?> SaveMarkersAsync(MediaItem item, PlaybackMarkers markers, bool? introLoop = null)
    {
        MediaRow? updated = null;
        await RunAsync(async token =>
        {
            bool saved = await media.SaveMarkersAsync(item, markers, introLoop ?? item.IntroLoop, token);
            await ReloadAsync(Target?.Value?.Id, token);
            Status = saved ? LibraryText.Saved : LibraryText.MarkersChanged;
            updated = Rows.FirstOrDefault(row => row.Track.Id == item.Id);
        });
        return updated;
    }

    public Task SaveCategoryAsync(long? id, long? parentId, string name, string color) => RunAsync(async token =>
    {
        if (id.HasValue)
            await categories.UpdateAsync(id.Value, name, color, token);
        else
            id = await categories.AddAsync(name, parentId, color, token);
        await ReloadAsync(id, token);
        Status = LibraryText.Saved;
    });

    public Task DeleteAsync(Category category) => RunAsync(async token =>
    {
        if (Choices.Any(c => c.Value?.ParentId == category.Id))
        {
            Status = LibraryText.HasChildren;
            return;
        }
        await categories.DeleteAsync(category.Id, token);
        await ReloadAsync(category.ParentId, token);
        Status = LibraryText.Deleted;
    });

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (!IsReady || lifetime.IsCancellationRequested)
            return;
        IsReady = false;
        try
        {
            await action(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ArgumentException) { Status = LibraryText.Invalid; }
        catch (Exception) { Status = LibraryText.Error; }
        finally { IsReady = true; }
    }
}
