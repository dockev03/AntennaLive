using System.Windows;
using System.Windows.Threading;
using AntennaLive.Library;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class WatchedFoldersDialog : Window
{
    private readonly WatchedFolderService service;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<FolderRow> rows = [];

    public WatchedFoldersDialog(WatchedFolderService service, IReadOnlyList<CategoryChoice> categories, CategoryChoice? selected)
    {
        InitializeComponent();
        this.service = service;
        Category.ItemsSource = categories;
        Category.SelectedItem = selected ?? categories.FirstOrDefault();
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) => { Refresh(); timer.Start(); };
        Closed += (_, _) => { timer.Stop(); lifetime.Cancel(); lifetime.Dispose(); };
    }

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) == true)
            await ChangeAsync(token => service.AddAsync(dialog.FolderName, (Category.SelectedItem as CategoryChoice)?.Value?.Id, token));
    }

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (Folders.SelectedItem is FolderRow selected)
            await ChangeAsync(token => service.RemoveAsync(selected.Folder.Path, token));
    }

    private async Task ChangeAsync(Func<CancellationToken, Task> change)
    {
        Actions.IsEnabled = false;
        try
        {
            await change(lifetime.Token);
            Status.Text = "";
            Refresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Status.Text = LibraryText.Error; }
        finally { Actions.IsEnabled = true; }
    }

    private void Refresh()
    {
        var states = service.States;
        var categories = Category.Items.Cast<CategoryChoice>();
        var next = service.Folders.Select(folder => new FolderRow(folder,
            categories.FirstOrDefault(choice => choice.Value?.Id == folder.CategoryId)?.FullName ?? LibraryText.Unclassified,
            states.GetValueOrDefault(folder.Path))).ToArray();
        if (next.SequenceEqual(rows))
            return;
        var selected = (Folders.SelectedItem as FolderRow)?.Folder.Path;
        Folders.ItemsSource = rows = next;
        Folders.SelectedItem = next.FirstOrDefault(row => row.Folder.Path == selected);
    }

    private sealed record FolderRow(WatchedFolder Folder, string Category, WatchedFolderState State)
    {
        public string Label => $"{Folder.Path} | {Category} | {State switch
        {
            WatchedFolderState.Watching => LibraryText.WatchActive,
            WatchedFolderState.Unavailable => LibraryText.WatchUnavailable,
            WatchedFolderState.ImportFailed => LibraryText.WatchFailed,
            _ => LibraryText.WatchScanning
        }}";
    }
}
