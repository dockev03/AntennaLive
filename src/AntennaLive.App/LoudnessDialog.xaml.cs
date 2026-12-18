using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Réglages de la normalisation (MED-10) et du seuil de silence (MED-09).</summary>
public partial class LoudnessDialog : Window
{
    private readonly LoudnessPreferences preferences;

    public LoudnessDialog(LoudnessPreferences preferences)
    {
        InitializeComponent();
        this.preferences = preferences;
        var current = preferences.Current;
        Enabled.IsChecked = current.Enabled;
        Target.Text = Format(current.TargetLufs);
        MaxBoost.Text = Format(current.MaxBoostDb);
        Silence.Text = Format(current.SilenceThresholdDb);
    }

    private static string Format(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Lit la saisie, virgule ou point décimal. Nul si un champ est illisible ou hors limites.</summary>
    internal static LoudnessSettings? TryRead(bool enabled, string target, string maxBoost, string silence)
    {
        if (!TryParse(target, out double lufs) || !TryParse(maxBoost, out double boost) ||
            !TryParse(silence, out double threshold))
            return null;
        var value = new LoudnessSettings(enabled, lufs, boost, threshold);
        return value.IsValid ? value : null;
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (TryRead(Enabled.IsChecked == true, Target.Text, MaxBoost.Text, Silence.Text) is not { } value)
        {
            Error.Text = LoudnessText.Invalid;
            return;
        }
        SaveButton.IsEnabled = false;
        try
        {
            await preferences.SaveAsync(value, CancellationToken.None);
            DialogResult = true;
        }
        catch (Exception)
        {
            Error.Text = LoudnessText.SaveError;
            SaveButton.IsEnabled = true;
        }
    }
}
