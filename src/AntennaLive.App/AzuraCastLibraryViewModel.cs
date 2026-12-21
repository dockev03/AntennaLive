using System.IO;
using System.Collections.ObjectModel;
using System.Globalization;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Ligne de la vue « Médiathèque AzuraCast » : le titre distant, son état sur le poste et le titre local rattaché.</summary>
public sealed class AzuraCastLibraryRow
{
    internal AzuraCastLibraryRow(AzuraCastMediaRow row, AzuraCastTrackState state, string? localTitle)
    {
        Row = row;
        State = state;
        LocalTitle = localTitle ?? "";
    }

    internal AzuraCastMediaRow Row { get; }
    internal AzuraCastTrackState State { get; }
    public long Id => Row.Id;
    public string Title => Row.Title;
    public string Artist => Row.Artist ?? "";
    public string Path => Row.Path;
    public string LocalTitle { get; }
    public string Duration => Row.LengthTicks is long ticks ? Format(TimeSpan.FromTicks(ticks)) : "";

    public string StateText => State switch
    {
        AzuraCastTrackState.Linked => AzuraCastLibraryText.StateLinked,
        AzuraCastTrackState.Found => AzuraCastLibraryText.StateFound,
        AzuraCastTrackState.Removed => AzuraCastLibraryText.StateRemoved,
        AzuraCastTrackState.Invalid => AzuraCastLibraryText.StateInvalid,
        _ => AzuraCastLibraryText.StateMissing
    };

    /// <summary>Points saisis dans AzuraCast, en clair : « cue in 0:03.5 · fondu 2.0 s avant la fin ».</summary>
    public string Cues
    {
        get
        {
            var parts = new List<string>();
            if (Row.CueInTicks is long cueIn)
                parts.Add(string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.CueIn, Format(TimeSpan.FromTicks(cueIn))));
            if (Row.CueOutTicks is long cueOut)
                parts.Add(string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.CueOut, Format(TimeSpan.FromTicks(cueOut))));
            if (Row.CrossStartNextTicks is long segue)
                parts.Add(string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.Segue, Format(TimeSpan.FromTicks(segue))));
            if (Row.FadeOutTicks is long fade)
                parts.Add(string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.FadeOut, TimeSpan.FromTicks(fade).TotalSeconds));
            return string.Join(" · ", parts);
        }
    }

    internal static string Format(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"m\:ss\.f", CultureInfo.InvariantCulture);
}

/// <summary>Filtre d'état de la vue.</summary>
public sealed record AzuraCastStateChoice(string Label, int? State);

/// <summary>
/// Vue de la médiathèque AzuraCast (AZC-03, ADR-39) : copie locale de la liste, état de chaque titre, réglages du dossier et
/// du planning. Les actions passent par <see cref="AzuraCastLibrarySync"/> ; toutes sont refusées en direct.
/// </summary>
internal sealed class AzuraCastLibraryViewModel : ObservableObject
{
    internal const int MaxRows = 2000;

    private readonly AzuraCastLibrarySync sync;
    private readonly AzuraCastMediaRepository remote;
    private readonly MediaRepository media;
    private readonly AzuraCastLibraryPreferences preferences;
    private readonly StudioAir air;
    private readonly SynchronizationContext? context = SynchronizationContext.Current;
    private List<AzuraCastLibraryRow> all = [];
    private CancellationTokenSource? closing = new();

    public AzuraCastLibraryViewModel(AzuraCastLibrarySync sync, AzuraCastMediaRepository remote, MediaRepository media,
        AzuraCastLibraryPreferences preferences, StudioAir air)
    {
        this.sync = sync;
        this.remote = remote;
        this.media = media;
        this.preferences = preferences;
        this.air = air;
        States =
        [
            new(AzuraCastLibraryText.FilterAll, null),
            new(AzuraCastLibraryText.StateLinked, (int)AzuraCastTrackState.Linked),
            new(AzuraCastLibraryText.StateFound, (int)AzuraCastTrackState.Found),
            new(AzuraCastLibraryText.StateMissing, (int)AzuraCastTrackState.Missing),
            new(AzuraCastLibraryText.StateRemoved, (int)AzuraCastTrackState.Removed)
        ];
        StateFilter = States[0];
        Days = [.. Enum.GetValues<DayOfWeek>().OrderBy(day => ((int)day + 6) % 7).Select(day => new DayChoice(day))];
        ReadSettings();
        sync.Changed += OnSyncChanged;
        air.Changed += OnSyncChanged;
        RefreshStatus();
    }

    public ObservableCollection<AzuraCastLibraryRow> Rows { get; } = [];
    public IReadOnlyList<AzuraCastStateChoice> States { get; }
    public IReadOnlyList<DayChoice> Days { get; }

    public string Search { get; set { if (SetProperty(ref field, value)) Filter(); } } = "";
    public AzuraCastStateChoice StateFilter { get; set { if (SetProperty(ref field, value)) Filter(); } }
    public string Folder { get; set => SetProperty(ref field, value); } = "";
    public string UploadFolder { get; set => SetProperty(ref field, value); } = "";
    public bool Scheduled { get; set => SetProperty(ref field, value); }
    public string Times { get; set => SetProperty(ref field, value); } = "";
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public string Message { get; private set => SetProperty(ref field, value); } = "";
    public string Count { get; private set => SetProperty(ref field, value); } = "";
    public bool IsOnAir { get; private set => SetProperty(ref field, value); }
    public bool CanAct { get; private set => SetProperty(ref field, value); } = true;

    public async Task LoadAsync()
    {
        if (closing is not { } source)
            return;
        var token = source.Token;
        string station = sync.Station;
        string folder = preferences.Current.Folder;
        try
        {
            var rows = station.Length == 0 ? [] : await remote.ListAsync(station, token);
            var linked = rows.Where(row => row.MediaId is not null).Select(row => row.MediaId!.Value).ToList();
            var titles = (await media.FindAsync(linked, token)).ToDictionary(item => item.Id, item => item.Title);
            all = await Task.Run(() => rows.Select(row => new AzuraCastLibraryRow(row, StateOf(row, folder),
                row.MediaId is long id && titles.TryGetValue(id, out var title) ? title : null)).ToList(), token);
            Filter();
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal static AzuraCastTrackState StateOf(AzuraCastMediaRow row, string folder)
    {
        if (row.Removed)
            return AzuraCastTrackState.Removed;
        if (row.MediaId is not null)
            return AzuraCastTrackState.Linked;
        if (folder.Length == 0)
            return AzuraCastTrackState.Missing;
        return AzuraCastLibraryRules.LocalPath(folder, row.Path) is not { } path ? AzuraCastTrackState.Invalid
            : File.Exists(path) ? AzuraCastTrackState.Found : AzuraCastTrackState.Missing;
    }

    private void Filter()
    {
        string search = Search.Trim();
        var shown = all.Where(row => StateFilter.State is not { } state || (int)row.State == state)
            .Where(row => search.Length == 0 || row.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                row.Artist.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
                row.Path.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        Rows.Clear();
        foreach (var row in shown.Take(MaxRows))
            Rows.Add(row);
        Count = string.Format(CultureInfo.CurrentCulture,
            shown.Count > MaxRows ? AzuraCastLibraryText.CountLimited : AzuraCastLibraryText.Count, shown.Count, all.Count, MaxRows);
    }

    public async Task SyncAsync() => await After(await sync.SyncAsync(Token));

    public async Task ImportAsync(IReadOnlyList<AzuraCastLibraryRow> rows)
    {
        if (rows.Count == 0)
            return;
        var report = await sync.ImportAsync([.. rows.Select(row => row.Id)], Token);
        if (report.Status == LibrarySyncStatus.Done)
        {
            Message = string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.Imported, report.Imported,
                report.Downloaded, report.Failed);
            await LoadAsync();
        }
        else
            Message = TextOf(report.Status);
    }

    public async Task AttachAsync(AzuraCastLibraryRow row, string path) => await After(await sync.AttachFileAsync(row.Id, path, Token));
    public async Task MergeAsync(AzuraCastLibraryRow row, long mediaId) => await After(await sync.MergeAsync(row.Id, mediaId, Token));
    public async Task DetachAsync(AzuraCastLibraryRow row) => await After(await sync.DetachAsync(row.Id, Token));
    public async Task PurgeAsync() => await After(await sync.PurgeRemovedAsync(Token));

    public async Task<bool> SaveSettingsAsync()
    {
        var times = AzuraCastLibrarySettings.ParseTimes(Times);
        var settings = new AzuraCastLibrarySettings(Folder, Scheduled,
            [.. Days.Where(day => day.Selected).Select(day => day.Day)], times ?? [], UploadFolder);
        if (times is null || !await preferences.SaveAsync(settings, Token))
        {
            Message = AzuraCastLibraryText.SettingsInvalid;
            return false;
        }
        Message = AzuraCastLibraryText.SettingsSaved;
        ReadSettings();
        await LoadAsync();
        return true;
    }

    public void Close()
    {
        sync.Changed -= OnSyncChanged;
        air.Changed -= OnSyncChanged;
        Interlocked.Exchange(ref closing, null)?.Cancel();
    }

    private CancellationToken Token => closing?.Token ?? new CancellationToken(true);

    private async Task After(LibrarySyncStatus status)
    {
        Message = TextOf(status);
        if (status == LibrarySyncStatus.Done)
            await LoadAsync();
    }

    private void ReadSettings()
    {
        var settings = preferences.Current;
        Folder = settings.Folder;
        UploadFolder = settings.UploadFolderOrDefault;
        Scheduled = settings.Scheduled;
        Times = AzuraCastLibrarySettings.FormatTimes(settings.TimesOrEmpty);
        foreach (var day in Days)
            day.Selected = settings.DaysOrEmpty.Contains(day.Day);
    }

    private void OnSyncChanged()
    {
        if (context is null)
            RefreshStatus();
        else
            context.Post(_ => RefreshStatus(), null);
    }

    private void RefreshStatus()
    {
        var snapshot = sync.Snapshot;
        IsOnAir = air.IsOnAir;
        CanAct = !IsOnAir && snapshot.Status != LibrarySyncStatus.Running;
        string last = snapshot.LastSync is { } at
            ? string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.LastSync, at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
            : AzuraCastLibraryText.NeverSynced;
        string report = snapshot.Report is { } done
            ? string.Format(CultureInfo.CurrentCulture, AzuraCastLibraryText.Report, done.Added, done.Removed, done.Linked,
                done.Updated, done.Found, done.Missing)
            : "";
        string state = IsOnAir ? AzuraCastLibraryText.OnAir
            : snapshot.Status == LibrarySyncStatus.Done ? "" : TextOf(snapshot.Status);
        string pending = snapshot.Pending ? AzuraCastLibraryText.Pending : "";
        Status = string.Join(" ", new[] { last, report, state, pending }.Where(part => part.Length > 0));
    }

    internal static string TextOf(LibrarySyncStatus status) => status switch
    {
        LibrarySyncStatus.Running => AzuraCastLibraryText.Running,
        LibrarySyncStatus.Done => AzuraCastLibraryText.Done,
        LibrarySyncStatus.OnAir => AzuraCastLibraryText.OnAir,
        LibrarySyncStatus.Busy => AzuraCastLibraryText.Busy,
        LibrarySyncStatus.NotConfigured => AzuraCastLibraryText.NotConfigured,
        LibrarySyncStatus.NoFolder => AzuraCastLibraryText.NoFolder,
        LibrarySyncStatus.Unauthorized => AzuraCastLibraryText.Unauthorized,
        LibrarySyncStatus.StationNotFound => AzuraCastLibraryText.StationNotFound,
        LibrarySyncStatus.Unreachable => AzuraCastLibraryText.Unreachable,
        LibrarySyncStatus.Failed => AzuraCastLibraryText.Failed,
        _ => ""
    };
}

/// <summary>Case à cocher d'un jour du planning.</summary>
public sealed class DayChoice(DayOfWeek day) : ObservableObject
{
    public DayOfWeek Day { get; } = day;
    public string Label { get; } = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(day);
    public bool Selected { get; set => SetProperty(ref field, value); }
}
