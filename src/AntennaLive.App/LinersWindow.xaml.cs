using System.Windows;

namespace AntennaLive.App;

/// <summary>Cartes de liners d'OnAir-Desk (OAD-13) : fenêtre non modale, contexte <see cref="RegieColumnModel"/>.</summary>
public partial class LinersWindow : Window
{
    public LinersWindow() => InitializeComponent();

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
