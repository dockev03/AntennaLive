using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Colonne régie du cartoucheur (ADR-53) : son contexte est le <see cref="RegieColumnModel"/>.</summary>
public partial class RegieColumnView : UserControl
{
    private IncidentWindow? incidentWindow;
    private LinersWindow? linersWindow;

    public RegieColumnView() => InitializeComponent();

    private void LinersClick(object sender, RoutedEventArgs e)
    {
        if (linersWindow is not null)
        {
            linersWindow.Activate();
            return;
        }
        linersWindow = new LinersWindow { Owner = Window.GetWindow(this), DataContext = DataContext };
        linersWindow.Closed += (_, _) => linersWindow = null;
        linersWindow.Show();
    }

    // Fenêtre non modale : pendant le direct, le reste du studio doit rester utilisable.
    private void IncidentClick(object sender, RoutedEventArgs e)
    {
        if (incidentWindow is not null)
        {
            incidentWindow.Activate();
            return;
        }
        if (DataContext is not RegieColumnModel model || model.BeginIncident() is not { } draft)
            return;
        incidentWindow = new IncidentWindow(model, draft) { Owner = Window.GetWindow(this) };
        incidentWindow.Closed += (_, _) => incidentWindow = null;
        incidentWindow.Show();
    }
}
