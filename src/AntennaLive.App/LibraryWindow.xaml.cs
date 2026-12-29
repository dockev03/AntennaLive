using AntennaLive.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AntennaLive.Audio;
using AntennaLive.Library;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class LibraryWindow : Window
{
    private readonly LibraryViewModel model;
    private readonly LoudnessPreferences? loudness;
    private readonly StudioOutput output;
    private readonly WatchedFolderService? watchedFolders;

    internal StudioPreview Preview { get; set; }
    private string shownReason = "";
    private bool catalogRefreshRequested;
    private Point dragOrigin;
    private MediaRow? dragRow;
    internal Func<CancellationToken, Task>? RefreshStudioTags { set => model.RefreshStudioTags = value; }
    internal Func<AntennaLive.Core.MediaItem, CancellationToken, Task>? MediaRelinked { set => model.MediaRelinked = value; }
    internal event Action<IReadOnlyList<MediaRow>>? AddToRundownRequested;
    internal event Action<MediaRow, Point>? TrackTouchDropped;

    private readonly Func<DuplicatesWindow>? duplicates;
    private DuplicatesWindow? duplicatesWindow;
    private readonly Func<AzuraCastLibraryWindow>? azuraCast;
    private AzuraCastLibraryWindow? azuraCastWindow;
    private readonly Func<AzuraCastSendWindow>? azuraCastSend;
    private AzuraCastSendWindow? azuraCastSendWindow;

    public LibraryWindow(LibraryViewModel model, StudioOutput output, LoudnessPreferences? loudness = null,
        IServiceProvider? services = null, WatchedFolderService? watchedFolders = null)
    {
        InitializeComponent();
        azuraCast = services?.GetService(typeof(Func<AzuraCastLibraryWindow>)) as Func<AzuraCastLibraryWindow>;
        AzuraCastButton.Visibility = SimplifiedView.Resolve(azuraCast is not null, AzuraCastButton);
        azuraCastSend = services?.GetService(typeof(Func<AzuraCastSendWindow>)) as Func<AzuraCastSendWindow>;
        AzuraCastSendButton.Visibility = SimplifiedView.Resolve(azuraCastSend is not null, AzuraCastSendButton);
        duplicates = services?.GetService(typeof(Func<DuplicatesWindow>)) as Func<DuplicatesWindow>;
        DuplicatesButton.Visibility = SimplifiedView.Resolve(duplicates is not null, DuplicatesButton);
        this.loudness = loudness;
        this.output = output;
        this.watchedFolders = watchedFolders;
        WatchFoldersButton.Visibility = SimplifiedView.Resolve(watchedFolders is not null, WatchFoldersButton);
        LoudnessButton.Visibility = SimplifiedView.Resolve(loudness is not null, LoudnessButton);
        processing = services?.GetService(typeof(ProcessingPreferences)) as ProcessingPreferences;
        ProcessingButton.Visibility = SimplifiedView.Resolve(processing is not null, ProcessingButton);
        Preview = new StudioPreview(output);
        // Un choix dans un menu le referme, après l'action elle-même.
        foreach (var menu in new[] { ToolsMenu, TransferMenu, ClassifyMenu })
            menu.Child.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => menu.IsOpen = false));
        DataContext = this.model = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.Rows))
                PortalColumn.Visibility = IntroColumn.Visibility =
                    model.Rows.Any(row => row.Track.Portal is not null) ? Visibility.Visible : Visibility.Collapsed;
        };
        GridDrag.EnableTouch(Tracks, source => GridDrag.Cell(Tracks, source)?.DataContext as MediaRow, (row, screen) =>
        {
            if (!new Rect(RenderSize).Contains(PointFromScreen(screen)))
                TrackTouchDropped?.Invoke(row, screen);
        });
        var refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        long revision = watchedFolders?.Revision ?? 0;
        refresh.Tick += async (_, _) =>
        {
            if (!model.IsReady)
                return;
            if (catalogRefreshRequested || (watchedFolders is not null && revision != watchedFolders.Revision))
            {
                catalogRefreshRequested = false;
                revision = watchedFolders?.Revision ?? 0;
                await model.RefreshCatalogAsync();
            }
            else
                model.RefreshValidity();
        };
        Loaded += async (_, _) =>
        {
            await model.LoadAsync();
            if (IsVisible)
                refresh.Start();
        };
        Closed += (_, _) => refresh.Stop();
        Closed += async (_, _) =>
        {
            model.Close();
            await StopPreviewAsync();
        };
    }

    /// <summary>Boutons de pré-écoute grisés sans X-USB ni casque, avec la raison affichée (PER-02).</summary>
    internal void ShowPreviewAvailability(bool available, string reason)
    {
        PreviewButtons.IsEnabled = available;
        if (!available)
            PreviewStatus.Text = reason;
        else if (PreviewStatus.Text == shownReason)
            PreviewStatus.Text = "";
        shownReason = available ? "" : reason;
    }

    internal void RefreshCatalog() => catalogRefreshRequested = true;

    /// <summary>Le portail a changé des chroniques : relire au prochain tour.</summary>
    internal void RequestCatalogRefresh() => catalogRefreshRequested = true;

    private void MenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Popup menu })
            menu.IsOpen = !menu.IsOpen;
    }

    /// <summary>Le cadre du bas porte le nom de la sélection ; sans elle, ses actions sont grisées (PER-17).</summary>
    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int count = Tracks.SelectedItems.Count;
        SelectionActions.IsEnabled = PreviewStart.IsEnabled = PreviewEnd.IsEnabled = count > 0;
        SelectionTitle.Text = count switch
        {
            0 => LibraryText.NoSelection,
            1 => ((MediaRow)Tracks.SelectedItems[0]!).Track.Title,
            _ => string.Format(LibraryText.SelectedCount, count)
        };
    }

    private async void CheckFilesClick(object sender, RoutedEventArgs e)
    {
        var selected = (Tracks.SelectedItem as MediaRow)?.Track.Id;
        await model.CheckFilesAsync();
        Tracks.SelectedItem = model.Rows.FirstOrDefault(row => row.Track.Id == selected);
    }

    private async void RelinkClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        if (Tracks.SelectedItem is not MediaRow { IsFileMissing: true } row || Tracks.SelectedItems.Count != 1)
            return;

        var picker = new OpenFileDialog
        {
            Title = LibraryText.Relink,
            Filter = LibraryText.Filter,
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true)
            return;
        await model.RelinkAsync(row, picker.FileName);
        Tracks.SelectedItem = model.Rows.FirstOrDefault(item => item.Track.Id == row.Track.Id);
    }

    private void ImportReportClick(object sender, RoutedEventArgs e)
    {
        if (model.LatestImport is { } report)
            new ImportReportWindow(report) { Owner = this }.Show();
        else
            model.Status = LibraryText.NoImportReport;
    }

    private async void ExportCsvClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = TransferText.CsvExportTitle,
            Filter = TransferText.CsvFilter,
            DefaultExt = ".csv",
            FileName = "mediatheque.csv"
        };
        if (dialog.ShowDialog(this) == true)
            await model.ExportCsvAsync(dialog.FileName, Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track.Id).ToArray());
    }

    private async void ImportCsvClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        var dialog = new OpenFileDialog { Title = TransferText.ImportCsv, Filter = TransferText.CsvFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || await model.PreviewCsvAsync(dialog.FileName) is not { } plan)
            return;

        string summary = TransferReports.CsvSummary(plan);
        var rows = TransferReports.CsvRows(plan);
        if (plan.Updates.Count == 0)
        {
            model.Status = TransferText.CsvNothing;
            if (rows.Count > 0)
                new ListReportWindow(TransferText.CsvReportTitle, summary, rows) { Owner = this }.ShowDialog();
            return;
        }
        if (new ListReportWindow(TransferText.CsvReportTitle, summary, rows, confirm: true) { Owner = this }.ShowDialog() == true)
            await model.ApplyCsvAsync(plan);
    }

    private async void ListToLibraryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = TransferText.ListToLibrary, Filter = TransferText.PlaylistFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || await model.ListPlaylistFilesAsync(dialog.FileName) is not { } listed)
            return;

        var files = listed.Files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0)
            model.Status = TransferText.PlaylistEmpty;
        else
        {
            await model.ImportCommand.ExecuteAsync(files);
            if (listed.Issues.Count > 0)
                model.Status = string.Format(TransferText.PlaylistImportStatus, model.Status, listed.Issues.Count);
        }
        ShowPlaylistReport(files.Length, listed.Issues);
    }

    private async void ListToRundownClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = TransferText.ListToRundown, Filter = TransferText.PlaylistFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || await model.ResolvePlaylistAsync(dialog.FileName) is not { } playlist)
            return;

        if (playlist.Rows.Count == 0)
            model.Status = TransferText.PlaylistEmpty;
        else
        {
            AddToRundownRequested?.Invoke(playlist.Rows);
            model.Status = string.Format(TransferText.PlaylistAdded, playlist.Rows.Count);
        }
        ShowPlaylistReport(playlist.Rows.Count, playlist.Issues);
    }

    private void ShowPlaylistReport(int files, IReadOnlyList<PlaylistIssue> issues)
    {
        if (issues.Count > 0)
            new ListReportWindow(TransferText.PlaylistReportTitle, TransferReports.PlaylistSummary(files, issues),
                TransferReports.PlaylistRows(issues))
            { Owner = this }.Show();
    }

    private void WatchFoldersClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (watchedFolders is not null)
            new WatchedFoldersDialog(watchedFolders, model.Choices, model.Target) { Owner = this }.ShowDialog();
    }

    private async void EditValidityClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        if (Tracks.SelectedItem is not MediaRow row)
        {
            model.Status = LibraryText.SelectTracks;
            return;
        }
        var dialog = new MediaValidityDialog(row.Track.Validity) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await model.SaveValidityAsync(row.Track.Id, dialog.Value);
            Tracks.SelectedItem = model.Rows.FirstOrDefault(item => item.Track.Id == row.Track.Id);
        }
    }

    private async void EditRightsClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        if (Tracks.SelectedItems.Count != 1 || Tracks.SelectedItem is not MediaRow row)
        {
            model.Status = LibraryText.SelectOneTrack;
            return;
        }
        var dialog = new MediaRightsDialog(row.Track) { Owner = this };
        if (dialog.ShowDialog() == true && await model.SaveRightsAsync(row.Track.Id, dialog.Value) is { } updated)
            Tracks.SelectedItem = updated;
    }

    private async void DetectBpmClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        var selected = Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track).ToArray();
        if (selected.Length == 0)
        {
            model.Status = LibraryText.SelectTracks;
            return;
        }
        await model.DetectBpmAsync(selected);
    }

    private void DuplicatesClick(object sender, RoutedEventArgs e)
    {
        if (duplicatesWindow is { IsLoaded: true })
        {
            duplicatesWindow.Activate();
            return;
        }
        if (duplicates is null)
            return;
        duplicatesWindow = duplicates();
        duplicatesWindow.Owner = this;
        duplicatesWindow.Closed += async (_, _) =>
        {
            duplicatesWindow = null;
            await model.RefreshCatalogAsync();
        };
        duplicatesWindow.Show();
    }

    private async void GroupVersionsClick(object sender, RoutedEventArgs e)
    {
        if (!RefusePortal())
            await model.GroupVersionsAsync(Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track.Id).ToArray());
    }

    private async void UngroupVersionsClick(object sender, RoutedEventArgs e)
    {
        if (!RefusePortal())
            await model.UngroupVersionsAsync(Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track.Id).ToArray());
    }

    private async void PreviewStartClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.Start);

    private async void PreviewIntroClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.IntroEnd);

    private async void PreviewEndClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.End);

    private async void PreviewStopClick(object sender, RoutedEventArgs e) => await StopPreviewAsync();

    private void MetadataClick(object sender, RoutedEventArgs e)
    {
        if (Tracks.SelectedItem is not MediaRow row)
        {
            PreviewStatus.Text = LibraryText.SelectTracks;
            return;
        }

        var track = row.Track;
        (string Label, object? Value)[] tags =
        [
            (LibraryText.Title, track.Title),
            (LibraryText.Artist, track.Artist),
            (LibraryText.Album, track.Album),
            (LibraryText.Year, track.Year),
            (LibraryText.Genre, track.Genre),
            (LibraryText.TrackNumber, track.TrackNumber),
            (LibraryText.TrackCount, track.TrackCount),
            (LibraryText.DiscNumber, track.DiscNumber),
            (LibraryText.DiscCount, track.DiscCount),
            (LibraryText.AlbumArtist, track.AlbumArtist),
            (LibraryText.Composer, track.Composer),
            (LibraryText.Bpm, BpmLine(track.BpmValue)),
            (LibraryText.Isrc, track.Isrc is { } isrc ? Isrc.Format(isrc) : null),
            (LibraryText.Label, track.Label),
            (LibraryText.Comment, track.Comment)
        ];
        var lines = tags.Where(tag => tag.Value is not null).Select(tag => $"{tag.Label} : {tag.Value}").ToList();
        var others = model.OtherVersions(track);
        if (others.Count > 0)
            lines.Add($"{DuplicatesText.OtherVersions} : " + string.Join(" ; ",
                others.Select(other => $"{other.Title} ({other.Duration:mm\\:ss})")));
        MessageBox.Show(this, string.Join(Environment.NewLine, lines), LibraryText.Metadata, MessageBoxButton.OK);
    }

    private static string? BpmLine(BpmChoice choice) => choice.Source switch
    {
        BpmSource.Manual => string.Format(LibraryText.BpmFromManual, choice.Value),
        BpmSource.Tag => string.Format(LibraryText.BpmFromTag, choice.Value),
        BpmSource.Detected => string.Format(LibraryText.BpmFromDetection, choice.Value),
        _ => null
    };

    /// <summary>Un son du portail suit le portail : rien ne s'y modifie au studio.</summary>
    private bool RefusePortal()
    {
        if (!Tracks.SelectedItems.OfType<MediaRow>().Any(row => row.Track.Portal is not null))
            return false;
        model.Status = PortalText.Locked;
        return true;
    }

    private void AddToRundownClick(object sender, RoutedEventArgs e)
    {
        var selected = Tracks.SelectedItems.Cast<MediaRow>().ToHashSet();
        if (selected.Count > 0)
            AddToRundownRequested?.Invoke(Tracks.Items.OfType<MediaRow>().Where(selected.Contains).ToArray());
    }

    private async Task PreviewAsync(PreviewPoint point)
    {
        if (Tracks.SelectedItem is not MediaRow row)
        {
            PreviewStatus.Text = LibraryText.SelectTracks;
            return;
        }
        PreviewStatus.Text = "";
        PreviewStatus.Text = await Preview.PlayAsync(this, row.Track, point, CancellationToken.None);
    }

    private async void EditTagsClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        if (Tracks.SelectedItems.Count != 1 || Tracks.SelectedItem is not MediaRow row)
        {
            model.Status = LibraryText.SelectOneTrack;
            return;
        }

        var dialog = new MediaTagsDialog(row.Track.Tags) { Owner = this };
        if (dialog.ShowDialog() == true && await model.SaveTagsAsync(row.Track.Id, dialog.Tags) is { } updated)
            Tracks.SelectedItem = updated;
    }

    private async void MarkFrenchClick(object sender, RoutedEventArgs e)
    {
        if (!RefusePortal())
            await SetFrenchAsync(true);
    }

    private async void UnmarkFrenchClick(object sender, RoutedEventArgs e)
    {
        if (!RefusePortal())
            await SetFrenchAsync(false);
    }

    private async Task SetFrenchAsync(bool french)
    {
        var ids = Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track.Id).ToArray();
        if (ids.Length == 0)
        {
            model.Status = LibraryText.SelectTracks;
            return;
        }

        await model.SetFrenchAsync(ids, french);
    }

    private async void EditNoteClick(object sender, RoutedEventArgs e)
    {
        if (Tracks.SelectedItems.Count != 1 || Tracks.SelectedItem is not MediaRow row)
        {
            model.Status = LibraryText.SelectOneTrack;
            return;
        }

        var dialog = new MediaNoteDialog(row.Track.Title, await model.LoadNoteAsync(row.Track.Id)) { Owner = this };
        if (dialog.ShowDialog() == true)
            await model.SaveNoteAsync(row.Track.Id, dialog.NoteText);
    }

    private async void SaveFilterClick(object sender, RoutedEventArgs e)
    {
        var dialog = new FilterNameDialog(model.SelectedFilter?.Name ?? "") { Owner = this };
        if (dialog.ShowDialog() == true)
            await model.SaveFilterAsync(dialog.FilterNameText);
    }

    private async void DeleteFilterClick(object sender, RoutedEventArgs e) => await model.DeleteFilterAsync();

    private async void EditMarkersClick(object sender, RoutedEventArgs e)
    {
        if (RefusePortal())
            return;
        if (Tracks.SelectedItems.Count != 1 || Tracks.SelectedItem is not MediaRow row)
        {
            PreviewStatus.Text = LibraryText.SelectOneTrack;
            return;
        }

        PreviewStatus.Text = "";
        var dialog = new MarkersDialog(row.Track, Preview, output) { Owner = this };
        using var historyLifetime = new CancellationTokenSource();
        dialog.Loaded += async (_, _) =>
        {
            if (model.LoadHistoryAsync(row.Track.Id, historyLifetime.Token) is not { } query)
                return;
            try
            {
                var summary = await query;
                if (historyLifetime.IsCancellationRequested)
                    return;
                dialog.DiffusionHistory.Text = string.Format(AsRunText.History, summary.Count,
                    summary.LastLocal?.ToString("G") ?? AsRunText.Never);
            }
            catch (OperationCanceledException) when (historyLifetime.IsCancellationRequested) { return; }
            catch (Exception)
            {
                if (historyLifetime.IsCancellationRequested)
                    return;
                dialog.DiffusionHistory.Text = AsRunText.ReadError;
            }
            dialog.DiffusionHistory.Visibility = Visibility.Visible;
        };
        dialog.Closed += (_, _) => historyLifetime.Cancel();
        if (dialog.ShowDialog() == true && await model.SaveMarkersAsync(row.Track, dialog.Markers, dialog.IntroLoopEnabled,
                dialog.GridChanged ? new GridEdit(dialog.ManualGrid) : null) is { } updated)
            Tracks.SelectedItem = updated;
    }

    // Médiathèque AzuraCast (AZC-03) : une seule fenêtre ; la médiathèque locale se relit à sa fermeture.
    private void AzuraCastClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (azuraCastWindow is not null)
        {
            azuraCastWindow.Activate();
            return;
        }
        if (azuraCast is null)
            return;
        azuraCastWindow = azuraCast();
        azuraCastWindow.Owner = this;
        azuraCastWindow.Closed += async (_, _) =>
        {
            azuraCastWindow = null;
            await model.LoadAsync();
        };
        azuraCastWindow.Show();
    }

    // Envoi vers AzuraCast (AZC-10) : fenêtre non modale, l'antenne reste accessible.
    private void AzuraCastSendClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (azuraCastSendWindow is not null)
        {
            azuraCastSendWindow.Activate();
            return;
        }
        var selected = Tracks.SelectedItems.Cast<MediaRow>().Select(row => row.Track).ToArray();
        if (selected.Length == 0)
        {
            model.Status = AzuraCastSendText.NothingSelected;
            return;
        }
        if (azuraCastSend is null)
            return;
        azuraCastSendWindow = azuraCastSend();
        azuraCastSendWindow.Owner = this;
        azuraCastSendWindow.Closed += (_, _) => azuraCastSendWindow = null;
        azuraCastSendWindow.Prepare(selected);
        azuraCastSendWindow.Show();
    }

    private readonly ProcessingPreferences? processing;

    private void ProcessingClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (processing is not null && new ProcessingDialog(processing) { Owner = this }.ShowDialog() == true)
            model.Status = ProcessingText.Saved;
    }

    private void LoudnessClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (loudness is not null && new LoudnessDialog(loudness) { Owner = this }.ShowDialog() == true)
            model.Status = LoudnessText.Saved;
    }

    private async Task StopPreviewAsync() => PreviewStatus.Text = await Preview.StopAsync(this);

    private void TrackPress(object sender, MouseButtonEventArgs e)
    {
        dragOrigin = e.GetPosition(Tracks);
        dragRow = GridDrag.Cell(Tracks, e.OriginalSource)?.DataContext as MediaRow;
    }

    private void TrackDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragRow is not { } row)
            return;
        if (!GridDrag.PastThreshold(dragOrigin, e.GetPosition(Tracks)))
            return;

        dragRow = null;
        DragDrop.DoDragDrop(Tracks, new DataObject(typeof(MediaRow), row), DragDropEffects.Copy);
    }

    private void TargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = model.IsReady && e.AllowedEffects.HasFlag(DragDropEffects.Copy) && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        OnDragOver(sender, e);
        if (e.Effects == DragDropEffects.Copy && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            await model.ImportCommand.ExecuteAsync(paths);
    }

    private async void FilesClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = LibraryText.Filter, Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            await model.ImportCommand.ExecuteAsync(dialog.FileNames);
    }

    private async void FoldersClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Multiselect = true };
        if (dialog.ShowDialog(this) == true)
            await model.ImportCommand.ExecuteAsync(dialog.FolderNames);
    }

    private async void AssignClick(object sender, RoutedEventArgs e)
    {
        if (!RefusePortal())
            await model.AssignAsync(Tracks.SelectedItems.Cast<MediaRow>().Select(r => r.Track.Id).ToArray());
    }

    private async void CategoryClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        var current = model.Target?.Value;
        var edit = sender == Edit ? current : null;
        var parent = sender == NewChild ? current : null;
        var profile = edit is null ? null : await model.ProcessingOfAsync(edit.Id);
        var dialog = new CategoryDialog(edit, parent, profile) { Owner = this };
        if (dialog.ShowDialog() == true)
            await model.SaveCategoryAsync(edit?.Id, parent?.Id, dialog.CategoryName.Text, dialog.Hex.Text,
                dialog.SelectedProcessing);
    }

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (model.Target?.Value is { } category &&
            MessageBox.Show(this, string.Format(LibraryText.ConfirmDelete, category.Name), LibraryText.Library,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.DeleteAsync(category);
    }
}
