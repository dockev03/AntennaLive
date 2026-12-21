using System.Windows;

namespace AntennaLive.App;

/// <summary>Grille H24 en lecture seule (AZC-11) : suit le panneau AzuraCast, sans requête propre.</summary>
public partial class H24ScheduleWindow : Window
{
    public H24ScheduleWindow(AzuraCastPanel panel)
    {
        InitializeComponent();
        DataContext = panel;
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
