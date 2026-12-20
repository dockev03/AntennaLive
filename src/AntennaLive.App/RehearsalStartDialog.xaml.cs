using System.Globalization;
using System.Windows;

namespace AntennaLive.App;

/// <summary>Heure de départ de la répétition (CON-26) : l'heure actuelle par défaut, modifiable.</summary>
public partial class RehearsalStartDialog : Window
{
    public RehearsalStartDialog(TimeOnly now)
    {
        InitializeComponent();
        StartText.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Loaded += (_, _) =>
        {
            StartText.Focus();
            StartText.SelectAll();
        };
    }

    public TimeOnly StartTime { get; private set; }

    /// <summary>Accepte « 9:30 », « 09:30 » et « 09:30:15 ».</summary>
    internal static bool TryParse(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out time);

    private void BeginClick(object sender, RoutedEventArgs e)
    {
        if (!TryParse(StartText.Text, out var time))
        {
            Error.Text = RehearsalText.TimeInvalid;
            return;
        }
        StartTime = time;
        DialogResult = true;
    }
}
