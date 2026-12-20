using System.Windows;

namespace AntennaLive.App;

/// <summary>Ajustement à la prochaine heure fixe (CON-23) : l'animateur coche ce qu'il retient de la proposition.</summary>
public partial class FitToTimeDialog : Window
{
    private readonly FitToTimeModel model;

    internal FitToTimeDialog(FitToTimeModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        CategoryPanel.Visibility = model.IsAddition ? Visibility.Visible : Visibility.Collapsed;
        Closed += (_, _) => model.Close();
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
