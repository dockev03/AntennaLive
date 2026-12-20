using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Règles de rotation et de séparation de la génération automatique (CON-22), en minutes.</summary>
public partial class PlaylistRulesDialog : Window
{
    internal PlaylistRulesDialog(PlaylistRules rules)
    {
        InitializeComponent();
        TitleRestBox.Text = ((int)rules.TitleRest.TotalMinutes).ToString(CultureInfo.InvariantCulture);
        ArtistSeparationBox.Text = ((int)rules.ArtistSeparation.TotalMinutes).ToString(CultureInfo.InvariantCulture);
        Loaded += (_, _) => TitleRestBox.Focus();
    }

    internal PlaylistRules Result { get; private set; } = PlaylistRules.Default;

    /// <summary>Deux nombres entiers de minutes, dans les bornes de <see cref="PlaylistRules"/> ; nul sinon.</summary>
    internal static PlaylistRules? Parse(string titleRest, string artistSeparation)
    {
        if (!int.TryParse(titleRest.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int rest) ||
            !int.TryParse(artistSeparation.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int separation))
            return null;
        var rules = new PlaylistRules(TimeSpan.FromMinutes(rest), TimeSpan.FromMinutes(separation));
        return rules.IsValid ? rules : null;
    }

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (Parse(TitleRestBox.Text, ArtistSeparationBox.Text) is not { } rules)
        {
            Error.Text = ClockText.RulesInvalid;
            return;
        }
        Result = rules;
        DialogResult = true;
    }
}
