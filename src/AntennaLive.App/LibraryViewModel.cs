using System.Globalization;
using AntennaLive.Audio;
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

public sealed record TagChoice(string Label, string? Name);

public sealed record DecadeChoice(string Label, long? Year);

/// <summary>Droits et tempo saisis dans la fenêtre Droits (MED-22, MED-20) ; les textes vides retirent la valeur.</summary>
public sealed record MediaRights(string? Isrc, string? Label, string? Composer, long? Bpm);

/// <summary>Grille réglée à la main dans l'éditeur (AUD-17) ; nulle, retour à la grille détectée.</summary>
public sealed record GridEdit(BeatGrid? Grid);

public sealed record MediaRow(MediaItem Track, CategoryChoice Category)
{
    public bool IsOutsideValidity { get; init; }
    public MediaFileState FileState { get; init; }
    public bool IsFileMissing => FileState == MediaFileState.Missing;
    public string FileStatus => FileState switch
    {
        MediaFileState.Missing => LibraryText.FileMissing,
        MediaFileState.Inaccessible => LibraryText.FileInaccessible,
        _ => ""
    };

    /// <summary>Tempo affiché (MED-20) : « ~ » devant une valeur détectée plutôt que lue du tag ou saisie.</summary>
    public string BpmDisplay => Track.BpmValue switch
    {
        { Value: null } => "",
        { Source: BpmSource.Detected } choice => $"~{choice.Value}",
        var choice => choice.Value.ToString()!
    };

    /// <summary>Titres regroupés avec celui-ci comme versions (MED-27), lui compris ; 0 hors groupe.</summary>
    public int VersionCount { get; init; }

    /// <summary>Mention de version du titre (« Radio Edit »), ou « Original » quand le titre n'en porte pas.</summary>
    public string VersionDisplay => Track.WorkId is null ? "" : string.Format(DuplicatesText.VersionDisplay,
        MediaIdentity.SplitVersion(Track.Title).Mark ?? DuplicatesText.OriginalVersion, VersionCount);

    public string TagDisplay => string.Join(", ", Track.Tags);

    public bool HasIntroEnd => Track.Markers.IntroEnd.HasValue;

    /// <summary>Chronique du portail (POR-08) : heure prévue, secours, validité. Vide pour un média local.</summary>
    public string PortalInfo
    {
        get
        {
            if (Track.Portal is not { IsChronicle: true } sound)
                return "";
            var parts = new List<string>();
            if (sound.Kind == PortalSound.Fallback)
                parts.Add(PortalText.Fallback);
            if (!sound.Active)
                parts.Add(PortalText.Unavailable);
            if (sound.DueAt is { } due)
                parts.Add(string.Format(sound.Strict ? PortalText.StrictAt : PortalText.DueAt, due.ToLocalTime()));
            if (sound.WindowEnd is { } last)
                parts.Add(string.Format(PortalText.StartBefore, last.ToLocalTime()));
            if (sound.ExpiresAt is { } end)
                parts.Add(string.Format(PortalText.ExpiresAt, end.ToLocalTime()));
            return string.Join(" · ", parts);
        }
    }

    public string PortalIntro => Track.Portal?.Intro ?? "";
}

public sealed partial class LibraryViewModel(MediaRepository media, CategoryRepository categories,
    MediaImporter importer, AsRunRepository? asRun = null, StudioPlayers? players = null,
    MediaNoteRepository? notes = null, MediaVersionRepository? versions = null,
    MediaFilterRepository? filters = null, MediaCsvService? csv = null, PlaylistLoader? playlists = null) : ObservableObject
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
                Refilter();
        }
    } = "";

    internal Task SearchTask { get; private set; } = Task.CompletedTask;

    private static readonly TagChoice AllTags = new(LibraryText.AllTags, null);
    private static readonly DecadeChoice AllDecades = new(LibraryText.AllDecades, null);

    public IReadOnlyList<TagChoice> TagChoices { get; private set => SetProperty(ref field, value); } = [AllTags];

    public IReadOnlyList<DecadeChoice> DecadeChoices { get; private set => SetProperty(ref field, value); } = [AllDecades];

    public TagChoice? TagFilter
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                Refilter();
        }
    } = AllTags;

    public DecadeChoice? DecadeFilter
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                Refilter();
        }
    } = AllDecades;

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

    public bool MissingOnly
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
                Refilter();
        }
    }

    /// <summary>Plage de tempo (MED-25) ; un titre sans tempo connu est écarté dès qu'une borne est posée.</summary>
    public long? BpmMin
    {
        get;
        set
        {
            if (SetProperty(ref field, value is > 0 ? value : null))
                Refilter();
        }
    }

    public long? BpmMax
    {
        get;
        set
        {
            if (SetProperty(ref field, value is > 0 ? value : null))
                Refilter();
        }
    }

    public bool CanManageFilters => filters is not null;

    public IReadOnlyList<MediaFilter> SavedFilters { get; private set => SetProperty(ref field, value); } = [];

    /// <summary>Filtre rappelé ; il se vide dès qu'un réglage de recherche change à la main.</summary>
    public MediaFilter? SelectedFilter
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
                return;
            OnPropertyChanged(nameof(HasSelectedFilter));
            if (value is not null && !applying)
                ApplyFilter(value.Criteria);
        }
    }

    public bool HasSelectedFilter => SelectedFilter is not null;

    private bool applying;

    private void Refilter()
    {
        if (applying)
            return;
        if (SelectedFilter is not null)
        {
            // Vider le choix sans rappeler le filtre : le réglage change déjà à la main.
            applying = true;
            SelectedFilter = null;
            applying = false;
        }
        SearchTask = FilterAsync();
    }

    /// <summary>Réglages actuels de la recherche, tels qu'on les enregistre (MED-25).</summary>
    public MediaFilterCriteria CurrentCriteria => new()
    {
        Search = Search.Trim(),
        Tag = TagFilter?.Name,
        Decade = DecadeFilter?.Year,
        MissingOnly = MissingOnly,
        BpmMin = BpmMin,
        BpmMax = BpmMax
    };

    private void ApplyFilter(MediaFilterCriteria criteria)
    {
        applying = true;
        try
        {
            Search = criteria.Search;
            var tag = TagChoices.FirstOrDefault(choice => choice.Name == criteria.Tag);
            var decade = DecadeChoices.FirstOrDefault(choice => choice.Year == criteria.Decade);
            TagFilter = tag ?? AllTags;
            DecadeFilter = decade ?? AllDecades;
            MissingOnly = criteria.MissingOnly;
            BpmMin = criteria.BpmMin;
            BpmMax = criteria.BpmMax;
            Status = (criteria.Tag is not null && tag is null) || (criteria.Decade is not null && decade is null)
                ? LibraryText.FilterPartlyApplied : "";
        }
        finally
        {
            applying = false;
        }
        SearchTask = FilterAsync();
    }

    /// <summary>Enregistre les réglages actuels sous ce nom ; un nom déjà pris est remplacé.</summary>
    public Task SaveFilterAsync(string name) => RunAsync(async token =>
    {
        if (filters is null)
            return;
        var saved = await filters.SaveAsync(name, CurrentCriteria, token);
        await LoadFiltersAsync(token);
        applying = true;
        SelectedFilter = SavedFilters.FirstOrDefault(filter => filter.Id == saved.Id);
        applying = false;
        Status = string.Format(LibraryText.FilterSaved, saved.Name);
    });

    public Task DeleteFilterAsync() => RunAsync(async token =>
    {
        if (filters is null || SelectedFilter is not { } filter)
            return;
        await filters.DeleteAsync(filter.Id, token);
        await LoadFiltersAsync(token);
        Status = string.Format(LibraryText.FilterDeleted, filter.Name);
    });

    private async Task LoadFiltersAsync(CancellationToken token)
    {
        if (filters is null)
            return;
        var list = await filters.ListAsync(token);
        token.ThrowIfCancellationRequested();
        var current = SelectedFilter?.Id;
        SavedFilters = list;
        applying = true;
        SelectedFilter = list.FirstOrDefault(filter => filter.Id == current);
        applying = false;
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

    internal Task RefreshCatalogAsync() => RunAsync(token => ReloadAsync(Target?.Value?.Id, token));

    internal Task SaveValidityAsync(long id, MediaValidity validity) => RunAsync(async token =>
    {
        await media.SaveValidityAsync(id, validity, token);
        players?.SetMediaValidity(id, validity);
        await ReloadAsync(Target?.Value?.Id, token);
        Status = LibraryText.Saved;
    });

    /// <summary>Droits saisis à la main (MED-22) et tempo imposé (MED-20, vide : le tag puis la détection).</summary>
    public async Task<MediaRow?> SaveRightsAsync(long id, MediaRights rights)
    {
        MediaRow? updated = null;
        await RunAsync(async token =>
        {
            bool saved = await media.SaveRightsAsync(id, rights.Isrc, rights.Label, rights.Composer, token)
                && await media.SaveBpmAsync(id, rights.Bpm, token);
            MediaDecorations.Shared?.Invalidate(id);
            await ReloadAsync(Target?.Value?.Id, token);
            Status = saved ? LibraryText.Saved : LibraryText.MediaUnavailable;
            updated = Rows.FirstOrDefault(row => row.Track.Id == id);
        });
        return updated;
    }

    /// <summary>
    /// Lance la détection du tempo sur ces titres (MED-20), un à la fois et hors du thread de l'interface ; le résultat
    /// devient le tempo du titre, même s'il a un tag. Un titre sans pulsation nette reste inchangé.
    /// </summary>
    public Task DetectBpmAsync(IReadOnlyList<MediaItem> items) => RunAsync(async token =>
    {
        int found = 0;
        for (int i = 0; i < items.Count; i++)
        {
            Status = string.Format(LibraryText.DetectingBpm, i + 1, items.Count);
            try
            {
                if (await AudioAnalyzer.DetectBpmAsync(items[i].Path, token) is int bpm
                    && await media.SaveBpmAsync(items[i].Id, bpm, token))
                {
                    found++;
                    MediaDecorations.Shared?.Invalidate(items[i].Id);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Un fichier illisible n'arrête pas les autres : il reste sans tempo détecté.
            }
        }
        await ReloadAsync(Target?.Value?.Id, token);
        Status = string.Format(LibraryText.BpmDetected, found, items.Count);
    });

    public bool CanManageVersions => versions is not null;

    /// <summary>Regroupe ces titres comme versions d'une même œuvre (MED-27).</summary>
    public Task GroupVersionsAsync(IReadOnlyCollection<long> ids) => RunAsync(async token =>
    {
        if (versions is null || ids.Count < 2)
        {
            Status = DuplicatesText.SelectTwoTracks;
            return;
        }
        bool grouped = await versions.GroupAsync(ids, token) is not null;
        await ReloadAsync(Target?.Value?.Id, token);
        Status = grouped ? DuplicatesText.Grouped : DuplicatesText.GroupFailed;
    });

    public Task UngroupVersionsAsync(IReadOnlyCollection<long> ids) => RunAsync(async token =>
    {
        if (versions is null || ids.Count == 0)
        {
            Status = LibraryText.SelectTracks;
            return;
        }
        await versions.UngroupAsync(ids, token);
        await ReloadAsync(Target?.Value?.Id, token);
        Status = DuplicatesText.Ungrouped;
    });

    /// <summary>Les autres versions du même titre (MED-27), dans l'ordre de la liste.</summary>
    public IReadOnlyList<MediaItem> OtherVersions(MediaItem track) => track.WorkId is long work
        ? allRows.Where(row => row.Track.WorkId == work && row.Track.Id != track.Id).Select(row => row.Track).ToArray()
        : [];

    internal void RefreshValidity()
    {
        MediaRow[]? updated = null;
        for (int i = 0; i < allRows.Length; i++)
        {
            var row = allRows[i];
            bool outside = players?.CanStartMedia(row.Track.Id) == false;
            if (row.IsOutsideValidity != outside)
            {
                updated ??= (MediaRow[])allRows.Clone();
                updated[i] = row with { IsOutsideValidity = outside };
            }
        }
        if (updated is not null)
        {
            allRows = updated;
            SearchTask = FilterAsync();
        }
    }

    public Task LoadAsync() => RunAsync(token => ReloadAsync(null, token));

    internal Task CheckFilesAsync() => RunAsync(async token =>
    {
        Status = LibraryText.CheckingFiles;
        await ReloadAsync(Target?.Value?.Id, token);
        Status = string.Format(LibraryText.FilesChecked, allRows.Count(row => row.IsFileMissing),
            allRows.Count(row => row.FileState == MediaFileState.Inaccessible));
    });

    internal Func<MediaItem, CancellationToken, Task>? MediaRelinked { get; set; }
    internal ImportResult? LatestImport => importer.LatestReport;

    internal Task RelinkAsync(MediaRow row, string path) => RunAsync(async token =>
    {
        Status = LibraryText.CheckingReplacement;
        var report = await new MediaRelinker(media).RelinkAsync(row.Track, path, token);
        Status = report.Result switch
        {
            MediaRelinkResult.Saved => LibraryText.RelinkSaved,
            MediaRelinkResult.PathInUse => LibraryText.RelinkPathInUse,
            MediaRelinkResult.MarkersOutsideFile => LibraryText.RelinkMarkersOutsideFile,
            MediaRelinkResult.InvalidFile => LibraryText.ImportReason(report.Issues[0].Finding),
            _ => LibraryText.RelinkChanged
        };
        if (report.Result == MediaRelinkResult.Saved)
        {
            if (report.Issues.Count > 0)
                Status += " " + string.Join(" ", report.Issues.Select(issue => LibraryText.ImportReason(issue.Finding)));
            if (MediaRelinked is { } notify &&
                (await media.FindAsync([row.Track.Id], CancellationToken.None)).SingleOrDefault() is { } updated)
                await notify(updated, CancellationToken.None);
        }
        await ReloadAsync(Target?.Value?.Id, token);
    });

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
        var local = await media.ListAsync(token);
        var fileStates = await MediaFileAvailability.CheckAsync(local, token);
        var tracks = local.Concat(await media.ListChroniclesAsync(token)).ToList();
        var (rows, tags, decades) = await Task.Run(() =>
        {
            var versionCounts = tracks.Where(t => t.WorkId is not null).GroupBy(t => t.WorkId!.Value)
                .ToDictionary(group => group.Key, group => group.Count());
            var rows = tracks.Select(t => new MediaRow(t,
                t.CategoryId is long id ? byId.GetValueOrDefault(id, unclassified) : unclassified)
            {
                IsOutsideValidity = players?.CanStartMedia(t.Id) == false,
                FileState = fileStates.GetValueOrDefault(t.Id),
                VersionCount = t.WorkId is long work ? versionCounts.GetValueOrDefault(work) : 0
            }).ToArray();
            var tags = tracks.SelectMany(track => track.Tags).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)
                .Select(name => new TagChoice(name, name)).Prepend(AllTags).ToArray();
            var decades = tracks.Select(track => track.Decade).OfType<long>().Distinct().Order()
                .Select(year => new DecadeChoice(string.Format(LibraryText.DecadeFormat,
                    year is >= 1900 and < 2000 ? year % 100 : year), year)).Prepend(AllDecades).ToArray();
            return (rows, tags, decades);
        }, token);
        token.ThrowIfCancellationRequested();
        Choices = choices;
        Target = choices.FirstOrDefault(c => c.Value?.Id == selectedId) ?? unclassified;
        allRows = rows;
        var tagFilter = TagFilter;
        var decadeFilter = DecadeFilter;
        if (!TagChoices.SequenceEqual(tags))
            TagChoices = tags;
        if (!DecadeChoices.SequenceEqual(decades))
            DecadeChoices = decades;
        applying = true;
        TagFilter = tags.FirstOrDefault(choice => choice == tagFilter) ?? AllTags;
        DecadeFilter = decades.FirstOrDefault(choice => choice == decadeFilter) ?? AllDecades;
        applying = false;
        await LoadFiltersAsync(token);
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
        var criteria = CurrentCriteria;
        var tag = criteria.Tag;
        var decade = criteria.Decade;
        bool missingOnly = criteria.MissingOnly;
        try
        {
            var results = words.Length == 0 && tag is null && decade is null && !missingOnly && !criteria.HasBpmRange ? source : await Task.Run(() =>
            {
                // Les réponses exactes passent avant les approchées (MED-26), l'ordre de la liste est sinon conservé.
                var exact = new List<MediaRow>();
                var fuzzy = new List<MediaRow>();
                foreach (var row in source)
                {
                    request.Token.ThrowIfCancellationRequested();
                    if ((missingOnly && !row.IsFileMissing) || (tag is not null && !row.Track.Tags.Contains(tag, StringComparer.Ordinal)) ||
                        (decade is not null && row.Track.Decade != decade) || !criteria.BpmMatches(row.Track.BpmValue.Value))
                        continue;
                    switch (MediaSearch.Match(row.Track.Title, row.Track.Artist, row.Category.FullName,
                        row.Track.Year, words, row.Track.Tags))
                    {
                        case SearchMatch.Exact: exact.Add(row); break;
                        case SearchMatch.Fuzzy: fuzzy.Add(row); break;
                    }
                }
                exact.AddRange(fuzzy);
                return exact.ToArray();
            }, request.Token);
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
                Status = LibraryText.FormatImport(result);
        });
        try
        {
            Status = LibraryText.FormatImport(await importer.ImportAsync(paths, categoryId, progress, linked.Token));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Status = LibraryText.Cancelled;
        }
        await ReloadAsync(categoryId, token);
        if (RefreshStudioTags is { } refresh)
            await refresh(token);
    });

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

    /// <param name="grid">Grille réglée à la main (AUD-17), si elle a changé ; une grille nulle revient à la détection.</param>
    public async Task<MediaRow?> SaveMarkersAsync(MediaItem item, PlaybackMarkers markers, bool? introLoop = null,
        GridEdit? grid = null)
    {
        MediaRow? updated = null;
        await RunAsync(async token =>
        {
            bool saved = await media.SaveMarkersAsync(item, markers, introLoop ?? item.IntroLoop, token);
            if (grid is { } edit)
                saved &= await media.SaveBeatGridAsync(item.Id, edit.Grid,
                    BeatGrid.ImposedBpm(item.Grid, edit.Grid), token);
            await ReloadAsync(Target?.Value?.Id, token);
            Status = saved ? LibraryText.Saved : LibraryText.MarkersChanged;
            updated = Rows.FirstOrDefault(row => row.Track.Id == item.Id);
        });
        return updated;
    }

    public bool CanEditNotes => notes is not null;

    /// <summary>Note animateur du titre (MED-14), vide si aucune.</summary>
    public async Task<string> LoadNoteAsync(long id)
    {
        string? text = null;
        await RunAsync(async token => text = notes is null ? null : await notes.GetAsync(id, token));
        return text ?? "";
    }

    public Task SaveNoteAsync(long id, string text) => RunAsync(async token =>
    {
        bool saved = notes is not null && await notes.SaveAsync(id, text, token);
        Status = saved ? LibraryText.NoteSaved : LibraryText.MediaUnavailable;
    });

    public async Task<MediaRow?> SaveTagsAsync(long id, string[] tags)
    {
        MediaRow? updated = null;
        await RunAsync(async token =>
        {
            bool saved = await media.SaveTagsAsync(id, tags, token);
            await ReloadAsync(Target?.Value?.Id, token);
            Status = saved ? LibraryText.Saved : LibraryText.MediaUnavailable;
            updated = Rows.FirstOrDefault(row => row.Track.Id == id);
        });
        return updated;
    }

    /// <summary>Pose ou retire l'étiquette FR sur la sélection (STA-02).</summary>
    public Task SetFrenchAsync(long[] ids, bool french) => RunAsync(async token =>
    {
        int changed = await media.SetTagAsync(ids, FrenchTrack.Tag, french, token);
        await ReloadAsync(Target?.Value?.Id, token);
        Status = string.Format(CultureInfo.CurrentCulture,
            french ? LibraryText.FrenchMarked : LibraryText.FrenchUnmarked, changed);
    });

    /// <summary>
    /// Enregistre la catégorie et son traitement audio (AUD-14) ; <paramref name="processing"/> nul = hérité de la
    /// parente (Aucun pour une catégorie racine). Vaut pour les fichiers ouverts ensuite.
    /// </summary>
    public Task SaveCategoryAsync(long? id, long? parentId, string name, string color,
        ProcessingProfile? processing = null) => RunAsync(async token =>
    {
        if (id.HasValue)
            await categories.UpdateAsync(id.Value, name, color, token);
        else
            id = await categories.AddAsync(name, parentId, color, token);
        await categories.SetProcessingAsync(id.Value, processing, token);
        await ReloadAsync(id, token);
        Status = LibraryText.Saved;
    });

    /// <summary>Profil propre de la catégorie (AUD-14), nul = hérité ; nul aussi si la base ne répond pas.</summary>
    public async Task<ProcessingProfile?> ProcessingOfAsync(long categoryId)
    {
        try
        {
            return (await categories.ListProcessingAsync(lifetime.Token))
                .FirstOrDefault(row => row.Id == categoryId).Profile;
        }
        catch (Exception)
        {
            Status = LibraryText.Error;
            return null;
        }
    }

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
