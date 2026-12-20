using System.Windows;
using Microsoft.Win32;

namespace AntennaLive.App;

/// <summary>Conducteurs enregistrés (CON-16). La fenêtre principale continue de jouer pendant qu'elle est ouverte.</summary>
public partial class RundownListWindow : Window
{
    private readonly RundownListViewModel model;
    private readonly CancellationTokenSource lifetime = new();

    internal RundownListWindow(RundownListViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            lifetime.Dispose();
        };
    }

    private async void NewClick(object sender, RoutedEventArgs e) => await model.CreateAsync();
    private async void SaveClick(object sender, RoutedEventArgs e) => await model.SaveAsync();
    private async void DuplicateClick(object sender, RoutedEventArgs e) => await model.DuplicateAsync();
    private async void DeleteClick(object sender, RoutedEventArgs e) => await model.DeleteAsync();

    private async void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = RundownText.ExchangeFilter };
        if (dialog.ShowDialog(this) == true)
            await model.ImportAsync(dialog.FileName, ChooseMedia, lifetime.Token);
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = RundownText.ExchangeFilter, DefaultExt = ".json" };
        if (dialog.ShowDialog(this) == true)
            await model.ExportAsync(dialog.FileName, lifetime.Token);
    }

    private string? ChooseMedia(RundownFileRow row)
    {
        var dialog = new OpenFileDialog
        {
            Filter = LibraryText.Filter,
            Title = string.Format(RundownText.LocateMedia, row.Title)
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ClockTemplatesClick(object sender, RoutedEventArgs e)
    {
        if (model.CreateClockModel() is { } clocks)
            new ClockTemplatesWindow(clocks) { Owner = this }.ShowDialog();
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        if (await model.OpenAsync())
            Close();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
