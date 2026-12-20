using System.Windows;

namespace AntennaLive.App;

/// <summary>Compte rendu de la répétition (CON-26) : lecture seule, rien n'est enregistré.</summary>
public partial class RehearsalReportWindow : Window
{
    public RehearsalReportWindow(string text)
    {
        InitializeComponent();
        ReportBox.Text = text;
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(ReportBox.Text); }
        catch (System.Runtime.InteropServices.COMException) { } // Presse-papiers occupé : sans importance.
    }
}
