using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Doublons (MED-23) et versions suggérées (MED-27) de la médiathèque.</summary>
public partial class DuplicatesWindow : Window
{
    private readonly DuplicatesViewModel model;

    public DuplicatesWindow(DuplicatesViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Loaded += async (_, _) => await model.LoadAsync();
        Closed += (_, _) => model.Close();
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await model.RefreshAsync();

    private async void ConfirmClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DuplicateGroupRow group)
            await model.ConfirmAsync(group);
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
