using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Droits d'un titre et tempo imposé (MED-22, MED-20).</summary>
public partial class MediaRightsDialog : Window
{
    public MediaRightsDialog(MediaItem track)
    {
        InitializeComponent();
        TrackTitle.Text = track.Title;
        IsrcBox.Text = track.Isrc is { } isrc ? Isrc.Format(isrc) : "";
        LabelBox.Text = track.Label ?? "";
        ComposerBox.Text = track.Composer ?? "";
        BpmBox.Text = track.BpmManual?.ToString(CultureInfo.CurrentCulture) ?? "";
        Loaded += (_, _) => IsrcBox.Focus();
    }

    public MediaRights Value { get; private set; } = new(null, null, null, null);

    /// <summary>Lit les champs ; <c>null</c> avec le message d'erreur si l'un d'eux est invalide.</summary>
    internal static MediaRights? Parse(string isrc, string label, string composer, string bpm, out string? error)
    {
        error = null;
        string? code = null;
        if (!string.IsNullOrWhiteSpace(isrc))
        {
            code = Isrc.Normalize(isrc);
            if (code is null)
            {
                error = LibraryText.IsrcInvalid;
                return null;
            }
        }

        long? tempo = null;
        if (!string.IsNullOrWhiteSpace(bpm))
        {
            if (!long.TryParse(bpm.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out long parsed) || parsed is < 1 or > 999)
            {
                error = LibraryText.BpmInvalid;
                return null;
            }
            tempo = parsed;
        }

        return new(code, label, composer, tempo);
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (Parse(IsrcBox.Text, LabelBox.Text, ComposerBox.Text, BpmBox.Text, out var error) is not { } value)
        {
            Error.Text = error;
            return;
        }
        Value = value;
        DialogResult = true;
    }
}
