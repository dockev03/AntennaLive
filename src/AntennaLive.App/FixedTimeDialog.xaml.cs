using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Heure à laquelle un titre du conducteur est calé, dure ou souple (CON-14).</summary>
public partial class FixedTimeDialog : Window
{
    public FixedTimeDialog(string title, FixedTime? current)
    {
        InitializeComponent();
        ItemTitle.Text = title;
        Remove.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        if (current is { } wanted)
        {
            Hour.Text = RundownRow.FormatFixed(wanted.Time);
            Mode.SelectedIndex = (int)wanted.Mode;
        }
        Loaded += (_, _) =>
        {
            Hour.Focus();
            Hour.SelectAll();
        };
    }

    /// <summary>Nulle si l'animateur retire l'heure.</summary>
    public FixedTime? Value { get; private set; }

    /// <summary>Accepte « 18:00 », « 8:30 » ou « 18:00:30 ».</summary>
    internal static bool TryParse(string text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text.Trim(), ["H:mm", "H:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!TryParse(Hour.Text, out var time))
        {
            Error.Text = RundownText.FixedInvalid;
            return;
        }
        Value = new(time, (FixedTimeMode)Mode.SelectedIndex);
        DialogResult = true;
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        Value = null;
        DialogResult = true;
    }
}
