using System.Globalization;
using System.Windows;

namespace AntennaLive.App;

/// <summary>Saisie d'une note de main courante (ANI-11). L'heure affichée est celle du clic sur « Incident… ».</summary>
public partial class IncidentWindow : Window
{
    private readonly RegieColumnModel model;
    private readonly IncidentDraft draft;

    internal IncidentWindow(RegieColumnModel model, IncidentDraft draft)
    {
        InitializeComponent();
        this.model = model;
        this.draft = draft;
        Time.Text = draft.At.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
        Loaded += (_, _) => NoteBox.Focus();
    }

    private void CancelClick(object sender, RoutedEventArgs e) => Close();

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NoteBox.Text))
        {
            Error.Text = RegieText.IncidentEmpty;
            return;
        }
        SaveButton.IsEnabled = false;
        if (await model.SaveIncidentAsync(draft, NoteBox.Text, CancellationToken.None))
        {
            Close();
            return;
        }
        Error.Text = RegieText.IncidentSaveFailed;
        SaveButton.IsEnabled = true;
    }
}
