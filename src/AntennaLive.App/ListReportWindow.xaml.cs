using System.Windows;

namespace AntennaLive.App;

/// <summary>Une ligne d'un rapport d'import CSV ou de playlist : gravité, référence (ligne ou fichier) et explication.</summary>
internal sealed record ReportRow(string Severity, string Reference, string Reason);

/// <summary>
/// Rapport en liste (MED-24, MED-28). Avec <c>confirmLabel</c>, la fenêtre est un aperçu modal : « Appliquer » ferme avec
/// <c>true</c>, tout autre geste avec <c>false</c>.
/// </summary>
public partial class ListReportWindow : Window
{
    internal ListReportWindow(string title, string summary, IReadOnlyList<ReportRow> rows, bool confirm = false)
    {
        InitializeComponent();
        Title = title;
        Summary.Text = summary;
        Findings.ItemsSource = rows;
        if (confirm)
        {
            ApplyButton.Visibility = Visibility.Visible;
            CloseButton.Content = TransferText.Cancel;
        }
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
