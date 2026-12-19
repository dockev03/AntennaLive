using AntennaLive.Audio;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Réglage du retour H24 (AZC-12) : flux, tranche d'écoute et paire X-USB, et affichage du pied et du badge.</summary>
public sealed class H24ReturnSettingsTests : IAsyncDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly StudioDatabase database;
    private readonly SettingRepository settings;

    public H24ReturnSettingsTests()
    {
        database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        settings = new SettingRepository(database);
    }

    [Fact]
    public async Task SettingsSurviveARestartAndStartCut()
    {
        await database.InitializeAsync(default);
        var preferences = new H24ReturnPreferences(settings);
        Assert.True(await preferences.LoadAsync(default));
        Assert.False(preferences.Current.IsConfigured);
        Assert.Equal(29, preferences.Current.Pair);

        var saved = new H24ReturnSettings(new Uri("https://radio.test/listen/radio/radio.mp3"), 25, 27);
        await preferences.SaveAsync(saved, default);
        var reloaded = new H24ReturnPreferences(settings);
        Assert.True(await reloaded.LoadAsync(default));
        Assert.Equal(saved, reloaded.Current);
    }

    [Fact]
    public async Task AnUnreadableSettingKeepsTheReturnCut()
    {
        await database.InitializeAsync(default);
        await settings.SetAsync(H24ReturnPreferences.Key, """{"Stream":"ftp://radio.test/x","Channel":25,"Pair":29}""", default);
        var preferences = new H24ReturnPreferences(settings);
        Assert.False(await preferences.LoadAsync(default));
        Assert.False(preferences.Current.IsConfigured);

        await settings.SetAsync(H24ReturnPreferences.Key, "[]", default);
        Assert.False(await preferences.LoadAsync(default));
        await Assert.ThrowsAsync<ArgumentException>(() => preferences.SaveAsync(new H24ReturnSettings(Pair: 30), default));
    }

    [Theory]
    [InlineData("http://radio.test:8000/radio.mp3", true)]
    [InlineData("https://radio.test/listen/radio/radio.aac", true)]
    [InlineData("ftp://radio.test/radio.mp3", false)]
    [InlineData("https://dj:secret@radio.test/radio.mp3", false)] // Jamais d'identifiants : l'adresse est affichée et journalisée.
    public void OnlyCompleteHttpStreamsAreAccepted(string text, bool accepted) =>
        Assert.Equal(accepted, H24ReturnSettings.IsStream(new Uri(text)));

    [Fact]
    public void TheDialogReadsEmptyFieldsAsCutOrPflOnly()
    {
        Assert.Equal(new H24ReturnSettings(null, null, 29), H24ReturnDialog.TryRead(" ", "", 29));
        Assert.Equal(new H24ReturnSettings(new Uri("http://radio.test/radio.mp3"), 25, 29),
            H24ReturnDialog.TryRead(" http://radio.test/radio.mp3 ", "25", 29));
        Assert.Null(H24ReturnDialog.TryRead("radio.test", "25", 29));
        Assert.Null(H24ReturnDialog.TryRead("http://radio.test/radio.mp3", "33", 29));
        Assert.Null(H24ReturnDialog.TryRead("http://radio.test/radio.mp3", "vingt", 29));
    }

    [Fact]
    public void ChannelAndPairMustNotBelongToAPlayerOrAMicrophone()
    {
        var stream = new Uri("http://radio.test/radio.mp3");
        var channels = new X32ChannelMap([9, 10, 13, 14, 15, 16, 17, 18, null, null]);
        int[] microphones = [1, 2];
        var routes = RoutingMatrix.Default;
        Assert.Equal(H24ReturnConflict.None, H24ReturnRules.Check(new(stream, 25, 29), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.None, H24ReturnRules.Check(new(stream, null, 29), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.PlayerChannel, H24ReturnRules.Check(new(stream, 9, 29), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.MicrophoneChannel, H24ReturnRules.Check(new(stream, 2, 29), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.PlayerPair, H24ReturnRules.Check(new(stream, 25, 1), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.PlayerPair, H24ReturnRules.Check(new(stream, 25, 31), channels, microphones, routes));
        Assert.Equal(H24ReturnConflict.Invalid, H24ReturnRules.Check(new(stream, 25, 28), channels, microphones, routes));
        Assert.Equal(H24ReturnText.PlayerPair, H24ReturnDialog.Describe(H24ReturnConflict.PlayerPair));
        Assert.Null(H24ReturnDialog.Describe(H24ReturnConflict.None));
    }

    [Fact]
    public void ThePanelShowsConnectionThenAlertsOnlyOnLossOrFailure()
    {
        var panel = new H24ReturnPanel();
        panel.Apply(new H24ReturnSnapshot(H24ReturnStatus.Connecting, true, false, true, 25, true));
        Assert.True(panel.IsConfigured);
        Assert.Equal(H24ReturnText.Connecting, panel.StatusText);
        Assert.Equal(LightState.Warning, panel.Level);
        Assert.Equal(LightState.Off, panel.AlertLevel);
        Assert.Equal(string.Format(H24ReturnText.FaderRaised, 25), panel.Fader);

        panel.Apply(new H24ReturnSnapshot(H24ReturnStatus.Receiving, true, false, true, 25, false));
        Assert.Equal(LightState.Ok, panel.Level);
        Assert.Equal("", panel.Alert);

        panel.Apply(new H24ReturnSnapshot(H24ReturnStatus.Lost, true, true, true, null, null));
        Assert.Equal(LightState.Error, panel.AlertLevel);
        Assert.Equal(H24ReturnText.AlertLost, panel.Alert);
        Assert.Equal(H24ReturnText.NoChannel, panel.Fader);
        Assert.True(panel.IsPflOn);

        panel.Apply(new H24ReturnSnapshot(H24ReturnStatus.Failed, true, false, false, 25, null));
        Assert.Equal(H24ReturnText.AlertFailed, panel.Alert);
        Assert.Equal(H24ReturnText.PflUnavailable, panel.PflHelp);
        Assert.Equal(string.Format(H24ReturnText.FaderUnknown, 25), panel.Fader);
    }

    [Fact]
    public void APflRefusedByTheServiceIsNotShownAsOn()
    {
        var asked = new List<bool>();
        var panel = new H24ReturnPanel { PflChanged = on => { asked.Add(on); return false; } };
        panel.IsPflOn = true;
        Assert.Equal([true], asked);
        Assert.False(panel.IsPflOn);
    }

    public ValueTask DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        folder.Delete(true);
        return ValueTask.CompletedTask;
    }
}
