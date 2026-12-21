using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Envoi de la sélection vers AzuraCast (AZC-10).</summary>
internal partial class AzuraCastSendWindow : Window
{
    private readonly AzuraCastSendViewModel model;

    public AzuraCastSendWindow(AzuraCastSendViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        Closed += (_, _) => model.Close();
    }

    public void Prepare(IReadOnlyList<MediaItem> items) => model.Load(items);

    private async void SendClick(object sender, RoutedEventArgs e) => await model.SendAsync();

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
