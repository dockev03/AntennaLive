using System.Windows;
using System.Windows.Controls;

namespace AntennaLive.App;

/// <summary>Colonne régie du cartoucheur (ADR-53) : son contexte est le <see cref="RegieColumnModel"/>.</summary>
public partial class RegieColumnView : UserControl
{
    private IncidentWindow? incidentWindow;

    public RegieColumnView() => InitializeComponent();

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
