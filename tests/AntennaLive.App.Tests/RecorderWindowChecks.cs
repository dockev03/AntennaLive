using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Barre de l'enregistreur rapide (CAR-10) avec le vrai thème. Appelé par <see cref="RundownWindowTests"/>.</summary>
internal static class RecorderWindowChecks
{
    private sealed class NoInputs : IRecordingInputs
    {
        public IReadOnlyList<RecordingDevice> List() => [new("usb", "Micro USB")];
        public IRecordingInput Open(string? id) => throw new InvalidOperationException();
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 28, 17, 45, 2, TimeSpan.FromHours(1));
    }

    public static async Task VerifyAsync(Action<Window> hide)
    {
        var folder = Directory.CreateTempSubdirectory();
        await using var players = new StudioPlayers();
        using var quick = new QuickRecorder(new NoInputs());
        try
        {
            var database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
            await database.InitializeAsync(default);
            var settings = new SettingRepository(database);
            var media = new MediaRepository(database);
            var cartridges = new CartridgeViewModel(new CartridgeRepository(database), players, () => true,
                new CartridgePreferences(settings));
            await cartridges.LoadAsync();
            var recorder = new RecorderViewModel(quick, settings, new CategoryRepository(database), new MediaImporter(media), media,
                new Clock(), folder.FullName);
            await recorder.LoadAsync();

            using var air = new AirBuffer(new NoInputs(), Path.Combine(folder.FullName, "airbuffer"), new Clock());
            var airBuffer = new AirBufferViewModel(air, settings);
            await airBuffer.LoadAsync();

            var window = new CartridgeWindow(cartridges, () => throw new InvalidOperationException(), recorder: recorder,
                airBuffer: airBuffer, openReplay: () => { });
            hide(window);
            window.Show();
            window.UpdateLayout();
            Assert.True(((Border)window.FindName("RecorderBar")).IsVisible);
            Assert.Equal(RecorderText.Start, ((Button)window.FindName("RecordButton")).Content);
            Assert.Equal(2, ((ComboBox)window.FindName("RecorderInputs")).Items.Count);

            Assert.True(((Border)window.FindName("AirBufferBar")).IsVisible);
            Assert.Equal(AirBufferText.Off, ((TextBlock)window.FindName("AirBufferStatus")).Text);
            Assert.Equal(2, ((ComboBox)window.FindName("AirBufferInputs")).Items.Count);
            Assert.Equal(8, ((ComboBox)window.FindName("AirBufferDurations")).Items.Count);

            Assert.True(((Button)window.FindName("ReplayButton")).IsVisible);

            // ANI-13 : la fenêtre de réécoute s'ouvre avec le vrai thème, sur un tampon vide.
            var replay = new AirReplayViewModel(new LocalAirSource(Path.Combine(folder.FullName, "airbuffer")),
                new CategoryRepository(database), new MediaImporter(media), media, folder.FullName,
                Path.Combine(folder.FullName, "preview"), new ReplayClock());
            var replayWindow = new AirReplayWindow(replay);
            hide(replayWindow);
            replayWindow.Show();
            replayWindow.UpdateLayout();
            await replay.Loaded;
            Assert.False(((Button)replayWindow.FindName("SendButton")).IsEnabled);
            Assert.Equal(AirReplayText.NoSound, replay.Message);
            replayWindow.Close();

            await recorder.ToggleAsync();
            window.UpdateLayout();
            Assert.Equal(RecorderText.StartError, recorder.Status);
            window.Close();
            cartridges.Close();
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            folder.Delete(true);
        }
    }
}
