using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Fenêtres de la normalisation (MED-10) et de la boucle d'intro (MED-09) avec le vrai thème. Appelé par
/// <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class LoudnessWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        var folder = Directory.CreateTempSubdirectory();
        await using var players = new StudioPlayers();
        try
        {
            var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
            await database.InitializeAsync(default);
            var preferences = new LoudnessPreferences(new SettingRepository(database), players, new MediaRepository(database));
            Assert.True(await preferences.LoadAsync(default));

            var settings = new LoudnessDialog(preferences);
            hide(settings);
            settings.Show();
            Assert.Equal("-18", ((TextBox)settings.FindName("Target")).Text);
            Assert.True(((CheckBox)settings.FindName("Enabled")).IsChecked);
            settings.Close();

            var track = new MediaItem(1, "a.wav", "Titre", null, null, null, null, TimeSpan.FromSeconds(10).Ticks, null)
            {
                Markers = new(IntroEnd: TimeSpan.FromSeconds(4)),
                IntroLoop = true,
                Loudness = new(-14.5, -1),
                AutoCues = new(TimeSpan.FromSeconds(1), null)
            };
            var markers = new MarkersDialog(track);
            hide(markers);
            markers.Show();
            Assert.True(((CheckBox)markers.FindName("IntroLoop")).IsChecked);
            var analysis = ((TextBlock)markers.FindName("Analysis")).Text;
            Assert.Contains("LUFS", analysis);
            Assert.Contains("00:00:01", analysis);
            markers.Close();
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
