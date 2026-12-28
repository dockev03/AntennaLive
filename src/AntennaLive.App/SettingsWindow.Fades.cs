using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Rubrique Son : fondus par défaut (AUD-05). Réglage d'exploitation, sans code Admin (ADR-56).</summary>
public partial class SettingsWindow
{
    private async Task LoadFadesAsync(CancellationToken token)
    {
        bool valid = await fadePreferences.LoadAsync(token);
        ShowFades();
        if (valid)
            return;
        FadeStatus.Text = Strings.FadeLoadError;
        Warn(FadeEditor, SoundItem);
    }

    private void ShowFades()
    {
        var fades = players.DefaultFades;
        FadeIn.Text = fades.FadeIn.TotalMilliseconds.ToString("F0");
        FadeOut.Text = fades.FadeOut.TotalMilliseconds.ToString("F0");
        Crossfade.Text = fades.Crossfade.TotalMilliseconds.ToString("F0");
        Curve.SelectedIndex = (int)fades.Curve;
    }

    private async void SaveFadesClick(object sender, RoutedEventArgs e)
    {
        FadeStatus.Foreground = Themed("ErrorTextBrush");
        if (!int.TryParse(FadeIn.Text, out int attack) || attack < 0 ||
            !int.TryParse(FadeOut.Text, out int release) || release < 0 ||
            !int.TryParse(Crossfade.Text, out int overlap) || overlap < 0)
        {
            FadeStatus.Text = Strings.InvalidFades;
            return;
        }

        FadeEditor.IsEnabled = false;
        FadeStatus.Text = "";
        try
        {
            await fadePreferences.SaveAsync(new FadeSettings(TimeSpan.FromMilliseconds(attack), TimeSpan.FromMilliseconds(release),
                TimeSpan.FromMilliseconds(overlap), (FadeCurve)Curve.SelectedIndex), closing);
            ClearWarning(FadeEditor);
            FadeStatus.Foreground = Themed("AccentBrush");
            FadeStatus.Text = Strings.FadesSaved;
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { FadeStatus.Text = Strings.FadeSaveError; }
        finally { FadeEditor.IsEnabled = true; }
    }
}
