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
    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Condition non atteinte.");
            await Task.Delay(20);
        }
    }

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
            // Fichier introuvable : la forme d'onde annonce l'échec, les temps restent saisissables (MED-08).
            var missingWave = (WaveformControl)markers.FindName("Wave");
            await WaitAsync(() => missingWave.Message == LibraryText.WaveformError);
            markers.Close();

            string wav = Path.Combine(folder.FullName, "edit.wav");
            using (var writer = new NAudio.Wave.WaveFileWriter(wav, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 1)))
                for (int i = 0; i < 48000 * 3; i++)
                    writer.WriteSample(i % 48 < 24 ? 0.5f : -0.5f);
            var editable = track with
            {
                Path = wav,
                Markers = default,
                IntroLoop = false,
                DetectedGrid = new BeatGrid(87, TimeSpan.FromMilliseconds(100)),
                GridConfidence = 0.92
            };
            var editor = new MarkersDialog(editable);
            hide(editor);
            editor.Show();
            var wave = (WaveformControl)editor.FindName("Wave");
            await WaitAsync(() => wave.Peaks is not null);
            Assert.Equal(3000, wave.Peaks!.Length);
            Assert.Equal(editable.AutoCues, wave.AutoCues);

            var cueIn = (TextBox)editor.FindName("CueIn");
            var cueOut = (TextBox)editor.FindName("CueOut");
            var error = (TextBlock)editor.FindName("Error");
            cueIn.Text = "00:00:00.500";
            Assert.Equal(TimeSpan.FromMilliseconds(500), wave.Markers.CueIn);
            cueIn.Text = "00:00:00.5"; // à moitié saisi : la forme d'onde garde le dernier repère valide
            Assert.Equal(TimeSpan.FromMilliseconds(500), wave.Markers.CueIn);
            cueIn.Text = "00:00:02.000";
            cueOut.Text = "00:00:01.000";
            Assert.Equal(LibraryText.MarkersOutOfOrder, error.Text);
            cueOut.Text = "00:00:02.500";
            Assert.Equal("", error.Text);

            // Grille de temps (AUD-17) : affichée, fiable, réglable puis rendue à la détection.
            void Click(string name) => ((Button)editor.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var reset = (Button)editor.FindName("GridResetButton");
            Assert.Equal(editable.DetectedGrid, wave.Grid);
            Assert.True(wave.GridReliable);
            Assert.False(reset.IsEnabled);
            Assert.Contains("87", ((TextBlock)editor.FindName("GridState")).Text);
            Click("GridDoubleButton");
            Assert.Equal(174, wave.Grid!.Value.Bpm);
            Assert.Equal(TimeSpan.FromMilliseconds(100), wave.Grid.Value.Anchor);
            Assert.True(reset.IsEnabled);
            Assert.Equal(174.ToString("0.00", System.Globalization.CultureInfo.CurrentCulture),
                ((TextBox)editor.FindName("GridBpm")).Text);
            Click("GridLaterButton");
            Assert.Equal(TimeSpan.FromMilliseconds(110), wave.Grid.Value.Anchor);
            wave.EditCursor = TimeSpan.FromSeconds(2);
            Click("GridDownbeatButton");
            Assert.True(BeatGrid.IsDownbeat(wave.Grid.Value.IndexAt(TimeSpan.FromSeconds(2.0001))));
            Click("GridResetButton");
            Assert.Equal(editable.DetectedGrid, wave.Grid);
            Assert.False(reset.IsEnabled);
            editor.Close();
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
