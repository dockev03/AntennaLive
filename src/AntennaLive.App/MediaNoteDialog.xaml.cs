using System.Windows;

namespace AntennaLive.App;

/// <summary>Édition de la note animateur d'un titre (MED-14).</summary>
public partial class MediaNoteDialog : Window
{
    public MediaNoteDialog(string title, string note)
    {
        InitializeComponent();
        TrackTitle.Text = title;
        Note.Text = note;
        Loaded += (_, _) => Note.Focus();
    }

    public string NoteText => Note.Text;

    private void SaveClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
