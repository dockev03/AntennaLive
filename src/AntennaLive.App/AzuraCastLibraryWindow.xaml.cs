using System.Windows;
using Microsoft.Win32;

namespace AntennaLive.App;

/// <summary>Vue « Médiathèque AzuraCast » (AZC-03, ADR-39), ouverte depuis la médiathèque.</summary>
internal partial class AzuraCastLibraryWindow : Window
{
    private readonly AzuraCastLibraryViewModel model;
    private readonly Func<CartridgePickerViewModel> picker;

    public AzuraCastLibraryWindow(AzuraCastLibraryViewModel model, Func<CartridgePickerViewModel> picker)
    {
        InitializeComponent();
        DataContext = this.model = model;
        this.picker = picker;
        Loaded += async (_, _) => await model.LoadAsync();
        Closed += (_, _) => model.Close();
    }

    private IReadOnlyList<AzuraCastLibraryRow> Selection => [.. Tracks.SelectedItems.OfType<AzuraCastLibraryRow>()];

    private AzuraCastLibraryRow? Single()
    {
        if (Selection is [var row])
            return row;
        MessageBox.Show(this, AzuraCastLibraryText.SelectOne, Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return null;
    }

    private async void SyncClick(object sender, RoutedEventArgs e) => await model.SyncAsync();

    private async void ImportClick(object sender, RoutedEventArgs e) => await model.ImportAsync(Selection);

    private async void AttachClick(object sender, RoutedEventArgs e)
    {
        if (Single() is not { } row)
            return;
        var dialog = new OpenFileDialog { Filter = AzuraCastLibraryText.AttachFilter };
        if (dialog.ShowDialog(this) == true)
            await model.AttachAsync(row, dialog.FileName);
    }

    private async void MergeClick(object sender, RoutedEventArgs e)
    {
        if (Single() is not { } row)
            return;
        var dialog = new CartridgePickerDialog(picker(), AzuraCastLibraryText.MergePickerTitle) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.ChosenMediaId is long mediaId)
            await model.MergeAsync(row, mediaId);
    }

    private async void DetachClick(object sender, RoutedEventArgs e)
    {
        if (Single() is { } row)
            await model.DetachAsync(row);
    }

    private async void PurgeClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, AzuraCastLibraryText.PurgeConfirm, AzuraCastLibraryText.PurgeTitle, MessageBoxButton.YesNo,
                MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            await model.PurgeAsync();
    }

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog();
        if (dialog.ShowDialog(this) == true)
            model.Folder = dialog.FolderName;
    }

    private async void SaveClick(object sender, RoutedEventArgs e) => await model.SaveSettingsAsync();
}
