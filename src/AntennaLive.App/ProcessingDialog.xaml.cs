using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Réglages du traitement par catégorie (AUD-14) et de l'atténuation par jingle (CW-13), en mode Admin.</summary>
public partial class ProcessingDialog : Window
{
    private readonly ProcessingPreferences preferences;
    private readonly Dictionary<ProcessingProfile, ProcessingParameters> edited;
    private ProcessingProfile shown;
    private bool switching;

    public ProcessingDialog(ProcessingPreferences preferences)
    {
        InitializeComponent();
        this.preferences = preferences;
        var current = preferences.Processing;
        edited = new()
        {
            [ProcessingProfile.Voice] = current.Voice,
            [ProcessingProfile.Music] = current.Music,
            [ProcessingProfile.Advert] = current.Advert
        };
        Enabled.IsChecked = current.Enabled;
        DuckDepth.Text = Format(preferences.Duck.DepthDb);
        var choices = ProcessingChoice.For(child: false).Where(c => c.Profile is not (null or ProcessingProfile.None)).ToList();
        shown = ProcessingProfile.Voice;
        Show(edited[shown]);
        switching = true;
        Profile.ItemsSource = choices;
        Profile.SelectedItem = choices[0];
        switching = false;
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    private void Show(ProcessingParameters value)
    {
        HighPass.Text = Format(value.HighPassHz);
        Presence.Text = Format(value.PresenceDb);
        PresenceFrequency.Text = Format(value.PresenceHz);
        Threshold.Text = Format(value.ThresholdDb);
        Ratio.Text = Format(value.Ratio);
        Attack.Text = Format(value.AttackMs);
        Release.Text = Format(value.ReleaseMs);
    }

    private ProcessingParameters? ReadShown() => TryRead(HighPass.Text, Presence.Text, PresenceFrequency.Text,
        Threshold.Text, Ratio.Text, Attack.Text, Release.Text);

    /// <summary>Lit la saisie d'un profil, virgule ou point décimal. Nul si un champ est illisible ou hors limites.</summary>
    internal static ProcessingParameters? TryRead(string highPass, string presence, string presenceHz, string threshold,
        string ratio, string attack, string release)
    {
        if (!TryParse(highPass, out double hp) || !TryParse(presence, out double gain) ||
            !TryParse(presenceHz, out double hz) || !TryParse(threshold, out double thr) ||
            !TryParse(ratio, out double r) || !TryParse(attack, out double att) || !TryParse(release, out double rel) ||
            att != Math.Round(att) || rel != Math.Round(rel) || Math.Abs(att) > int.MaxValue || Math.Abs(rel) > int.MaxValue)
            return null;
        var value = new ProcessingParameters(hp, gain, hz, thr, r, (int)att, (int)rel);
        return value.IsValid ? value : null;
    }

    /// <summary>Profondeur de l'atténuation (CW-13). Nul si illisible ou hors limites.</summary>
    internal static DuckSettings? TryReadDuck(string depth) =>
        TryParse(depth, out double db) && new DuckSettings(db) is { IsValid: true } value ? value : null;

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private void ProfileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (switching || Profile.SelectedItem is not ProcessingChoice { Profile: { } next } || next == shown)
            return;
        if (ReadShown() is not { } value)
        {
            // La saisie du profil affiché doit être juste avant d'en changer : rien ne se perd sans prévenir.
            Error.Text = ProcessingText.Invalid;
            switching = true;
            Profile.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : Profile.SelectedItem;
            switching = false;
            return;
        }
        Error.Text = "";
        edited[shown] = value;
        shown = next;
        Show(edited[shown]);
    }

    private void ResetProfileClick(object sender, RoutedEventArgs e)
    {
        Show(shown switch
        {
            ProcessingProfile.Voice => ProcessingParameters.DefaultVoice,
            ProcessingProfile.Music => ProcessingParameters.DefaultMusic,
            _ => ProcessingParameters.DefaultAdvert
        });
        Error.Text = "";
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (ReadShown() is not { } value || TryReadDuck(DuckDepth.Text) is not { } duck)
        {
            Error.Text = ProcessingText.Invalid;
            return;
        }
        edited[shown] = value;
        var settings = new ProcessingSettings(Enabled.IsChecked == true, edited[ProcessingProfile.Voice],
            edited[ProcessingProfile.Music], edited[ProcessingProfile.Advert]);
        SaveButton.IsEnabled = false;
        try
        {
            await preferences.SaveAsync(settings, duck, CancellationToken.None);
            DialogResult = true;
        }
        catch (Exception)
        {
            Error.Text = ProcessingText.SaveError;
            SaveButton.IsEnabled = true;
        }
    }
}
