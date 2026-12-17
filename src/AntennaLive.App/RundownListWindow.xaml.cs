using System.Windows;

namespace AntennaLive.App;

/// <summary>Conducteurs enregistrés (CON-16). La fenêtre principale continue de jouer pendant qu'elle est ouverte.</summary>
public partial class RundownListWindow : Window
{
    private readonly RundownListViewModel model;

    internal RundownListWindow(RundownListViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
    }

    private async void NewClick(object sender, RoutedEventArgs e) => await model.CreateAsync();
    private async void SaveClick(object sender, RoutedEventArgs e) => await model.SaveAsync();
    private async void DuplicateClick(object sender, RoutedEventArgs e) => await model.DuplicateAsync();
    private async void DeleteClick(object sender, RoutedEventArgs e) => await model.DeleteAsync();

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        if (await model.OpenAsync())
            Close();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
