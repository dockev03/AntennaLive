using System.Windows;
using Serilog;

namespace AntennaLive.App;

/// <summary>Thème et taille de police (PER-04). Pris en compte au démarrage suivant : rien ne bouge en pleine émission.</summary>
public partial class AppearanceWindow : Window
{
    private readonly AppearancePreferences preferences;

    internal AppearanceWindow(AppearancePreferences preferences, bool loadFailed)
    {
        InitializeComponent();
        this.preferences = preferences;
        foreach (var percent in Appearance.FontPercents)
            FontChoice.Items.Add(string.Format(AppearanceText.Percent, percent));
        var current = preferences.Current;
        DarkChoice.IsChecked = current.Theme == AppTheme.Dark;
        LightChoice.IsChecked = current.Theme == AppTheme.Light;
        FontChoice.SelectedIndex = Appearance.FontPercents.ToList().IndexOf(current.FontPercent);
        if (loadFailed)
            Note.Text = AppearanceText.LoadError;
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        var theme = LightChoice.IsChecked == true ? AppTheme.Light : AppTheme.Dark;
        int index = Math.Max(FontChoice.SelectedIndex, 0);
        try
        {
            await preferences.SaveAsync(new Appearance(theme, Appearance.FontPercents[index]), CancellationToken.None);
            Note.Text = AppearanceText.Saved;
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Apparence : enregistrement impossible");
            Note.Text = AppearanceText.SaveError;
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
