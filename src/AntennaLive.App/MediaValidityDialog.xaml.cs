using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MediaValidityDialog : Window
{
    private const string Format = "dd/MM/yyyy";

    public MediaValidityDialog(MediaValidity validity)
    {
        InitializeComponent();
        FromBox.Text = validity.From?.ToString(Format, CultureInfo.InvariantCulture) ?? "";
        ToBox.Text = validity.To?.ToString(Format, CultureInfo.InvariantCulture) ?? "";
        Loaded += (_, _) => FromBox.Focus();
    }

    public MediaValidity Value { get; private set; }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (TryDate(FromBox.Text, out var from) && TryDate(ToBox.Text, out var to) && new MediaValidity(from, to).IsOrdered)
        {
            Value = new(from, to);
            DialogResult = true;
        }
        else
            Error.Text = LibraryText.ValidityError;
    }

    private static bool TryDate(string text, out DateOnly? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!DateOnly.TryParseExact(text.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return false;
        result = date;
        return true;
    }
}
