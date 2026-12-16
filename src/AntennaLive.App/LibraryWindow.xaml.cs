using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class LibraryWindow : Window
{
    private readonly LibraryViewModel model;

    public LibraryWindow(LibraryViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
        Closed += (_, _) => model.Close();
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
