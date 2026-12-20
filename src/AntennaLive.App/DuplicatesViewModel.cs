using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Un groupe à vérifier : des doublons (MED-23) ou des versions à regrouper (MED-27).</summary>
public sealed record DuplicateGroupRow(IReadOnlyList<long> Ids, string Header, IReadOnlyList<string> Members);

/// <summary>
/// Fenêtre Doublons et versions : recherche à la demande, hors du thread de l'interface, sur la copie de la base.
/// Elle ne supprime ni ne fusionne aucun média : un doublon est seulement signalé ou écarté.
/// </summary>
public sealed class DuplicatesViewModel(MediaRepository media, MediaVersionRepository versions) : ObservableObject
{
    private readonly CancellationTokenSource lifetime = new();

    public bool ShowVersions
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ActionLabel));
                OnPropertyChanged(nameof(Hint));
                Refresh = RefreshAsync();
            }
        }
    }

    public string ActionLabel => ShowVersions ? DuplicatesText.GroupAsVersions : DuplicatesText.NotDuplicate;

    public string Hint => ShowVersions ? DuplicatesText.VersionsHint : DuplicatesText.DuplicatesHint;

    public IReadOnlyList<DuplicateGroupRow> Groups { get; private set => SetProperty(ref field, value); } = [];

    public string Status { get; private set => SetProperty(ref field, value); } = "";

    public bool IsReady { get; private set => SetProperty(ref field, value); } = true;

    internal Task Refresh { get; private set; } = Task.CompletedTask;

    public void Close()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }

    public Task LoadAsync() => Refresh = RefreshAsync();

    public async Task RefreshAsync()
    {
        if (!IsReady || lifetime.IsCancellationRequested)
            return;
        IsReady = false;
        Status = DuplicatesText.Loading;
        try
        {
            var token = lifetime.Token;
            bool versionsMode = ShowVersions;
            var groups = versionsMode
                ? await Task.Run(async () => (await SuggestAsync(token)).ToArray(), token)
                : await Task.Run(async () => (await FindAsync(token)).ToArray(), token);
            token.ThrowIfCancellationRequested();
            Groups = groups;
            Status = groups.Length == 0 ? DuplicatesText.NothingFound : string.Format(DuplicatesText.Found, groups.Length);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            Status = DuplicatesText.Error;
        }
        finally
        {
            IsReady = true;
        }
    }

    /// <summary>« Pas un doublon » (la paire n'est plus signalée) ou « Regrouper comme versions », selon l'onglet.</summary>
    public async Task ConfirmAsync(DuplicateGroupRow group)
    {
        if (!IsReady || lifetime.IsCancellationRequested)
            return;
        string message;
        try
        {
            if (ShowVersions)
                message = await versions.GroupAsync(group.Ids, lifetime.Token) is null
                    ? DuplicatesText.GroupFailed : DuplicatesText.Grouped;
            else
            {
                await versions.MarkNotDuplicateAsync(group.Ids, lifetime.Token);
                message = DuplicatesText.NotDuplicateSaved;
            }
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { return; }
        catch (Exception)
        {
            Status = DuplicatesText.Error;
            return;
        }
        await RefreshAsync();
        if (Status != DuplicatesText.Error)
            Status = message;
    }

    private async Task<IEnumerable<DuplicateGroupRow>> FindAsync(CancellationToken token)
    {
        var candidates = await versions.DuplicateCandidatesAsync(token);
        var skipped = await versions.NotDuplicatesAsync(token);
        var found = DuplicateFinder.Find(candidates, skipped, token);
        var byId = await TracksAsync(found.SelectMany(group => group.Ids), token);
        return found.Select(group => new DuplicateGroupRow(group.Ids,
            group.Reasons switch
            {
                DuplicateReason.Metadata => DuplicatesText.ReasonMetadata,
                DuplicateReason.Audio => DuplicatesText.ReasonAudio,
                _ => DuplicatesText.ReasonBoth
            }, Lines(group.Ids, byId)));
    }

    private async Task<IEnumerable<DuplicateGroupRow>> SuggestAsync(CancellationToken token)
    {
        var suggestions = VersionSuggester.Suggest(await versions.VersionCandidatesAsync(token));
        var byId = await TracksAsync(suggestions.SelectMany(group => group.Ids), token);
        return suggestions.Select(group => new DuplicateGroupRow(group.Ids,
            string.Format(DuplicatesText.SuggestionHeader, group.BaseTitle, group.Ids.Count), Lines(group.Ids, byId)));
    }

    private async Task<Dictionary<long, MediaItem>> TracksAsync(IEnumerable<long> ids, CancellationToken token)
    {
        var wanted = ids.Distinct().ToArray();
        return wanted.Length == 0 ? [] : (await media.FindAsync(wanted, token)).ToDictionary(track => track.Id);
    }

    private static string[] Lines(IReadOnlyList<long> ids, Dictionary<long, MediaItem> byId) => ids
        .Where(byId.ContainsKey).Select(id => byId[id]).Select(track => string.Format(DuplicatesText.MemberLine,
            track.Title, track.Artist ?? DuplicatesText.NoArtist, track.Duration, track.Path)).ToArray();
}
