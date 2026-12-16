using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AntennaLive.Audio;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class LibraryWindow : Window
{
    private readonly LibraryViewModel model;

    private readonly StudioOutput output;
    private CancellationTokenSource? previewRequest;
    private bool ownsPreview;
    private Point dragOrigin;
    private MediaRow? dragRow;
    internal event Action<IReadOnlyList<MediaRow>>? AddToRundownRequested;

    public LibraryWindow(LibraryViewModel model, StudioOutput output)
    {
        InitializeComponent();
        this.output = output;
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
        Closed += async (_, _) =>
        {
            model.Close();
            await StopPreviewAsync();
        };
    }

    private async void PreviewStartClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.Start);

    private async void PreviewIntroClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.IntroEnd);

    private async void PreviewEndClick(object sender, RoutedEventArgs e) => await PreviewAsync(PreviewPoint.End);

    private async void PreviewStopClick(object sender, RoutedEventArgs e) => await StopPreviewAsync();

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
        if (output.Mode != OutputMode.XUsb)
        {
            PreviewStatus.Text = LibraryText.PreviewUnavailable;
            return;
        }

        previewRequest?.Cancel();
        using var request = new CancellationTokenSource();
        previewRequest = request;
        ownsPreview = true;
        PreviewStatus.Text = "";
        try
        {
            await output.PreviewAsync(row.Track.Path, row.Track.Markers, point, request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                PreviewStatus.Text = LibraryText.PreviewError;
        }
        finally
        {
            if (ReferenceEquals(previewRequest, request))
                previewRequest = null;
        }
    }

    private async void EditMarkersClick(object sender, RoutedEventArgs e)
    {
        if (Tracks.SelectedItems.Count != 1 || Tracks.SelectedItem is not MediaRow row)
        {
            PreviewStatus.Text = LibraryText.SelectOneTrack;
            return;
        }

        PreviewStatus.Text = "";
        var dialog = new MarkersDialog(row.Track) { Owner = this };
        if (dialog.ShowDialog() == true && await model.SaveMarkersAsync(row.Track, dialog.Markers) is { } updated)
            Tracks.SelectedItem = updated;
    }

    private async Task StopPreviewAsync()
    {
        previewRequest?.Cancel();
        if (!ownsPreview)
            return;

        try
        {
            var stopped = output.StopPreviewAsync();
            ownsPreview = false;
            PreviewStatus.Text = "";
            await stopped;
        }
        catch (InvalidOperationException) { PreviewStatus.Text = LibraryText.PreviewError; }
    }

    private void TrackPress(object sender, MouseButtonEventArgs e)
    {
        dragOrigin = e.GetPosition(Tracks);
        var hit = e.OriginalSource as DependencyObject;
        var container = hit is Visual ? ItemsControl.ContainerFromElement(Tracks, hit) as DataGridRow : null;
        dragRow = container?.Item as MediaRow;
    }

    private void TrackDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || dragRow is not { } row)
            return;
        var position = e.GetPosition(Tracks);
        if (Math.Abs(position.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance)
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

    private async void AssignClick(object sender, RoutedEventArgs e) =>
        await model.AssignAsync(Tracks.SelectedItems.Cast<MediaRow>().Select(r => r.Track.Id).ToArray());

    private async void CategoryClick(object sender, RoutedEventArgs e)
    {
        var current = model.Target?.Value;
        var edit = sender == Edit ? current : null;
        var parent = sender == NewChild ? current : null;
        var dialog = new CategoryDialog(edit, parent) { Owner = this };
        if (dialog.ShowDialog() == true)
            await model.SaveCategoryAsync(edit?.Id, parent?.Id, dialog.CategoryName.Text, dialog.Hex.Text);
    }

    private async void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (model.Target?.Value is { } category &&
            MessageBox.Show(this, string.Format(LibraryText.ConfirmDelete, category.Name), LibraryText.Library,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.DeleteAsync(category);
    }
}
