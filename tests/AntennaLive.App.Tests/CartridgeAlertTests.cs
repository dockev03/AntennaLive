using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartridgeAlertTests : IDisposable
{
    private static readonly RundownAlertThresholds Defaults = new(10, 3);
    private static readonly TimeSpan Minute = TimeSpan.FromSeconds(60);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static CartridgeState Playing(double remaining, CartridgePhase phase = CartridgePhase.Playing) =>
        new(phase, TimeSpan.FromSeconds(remaining), .5);

    [Theory]
    [InlineData(10.1, (int)RundownAlertLevel.None)]
    [InlineData(10, (int)RundownAlertLevel.Orange)]
    [InlineData(3.1, (int)RundownAlertLevel.Orange)]
    [InlineData(3, (int)RundownAlertLevel.Red)]
    [InlineData(0, (int)RundownAlertLevel.Red)]
    public void OrangeAtTenSecondsAndRedAtThreeWithRedTakingPriority(double remaining, int expected) =>
        Assert.Equal((RundownAlertLevel)expected, CartridgeAlert.Level(Playing(remaining), Minute, Defaults));

    [Theory]
    [InlineData(CartridgePhase.Ready)]
    [InlineData(CartridgePhase.Paused)]
    [InlineData(CartridgePhase.Empty)]
    [InlineData(CartridgePhase.Unavailable)]
    public void NoAlertUnlessTheCartridgeIsOnAir(CartridgePhase phase) =>
        Assert.Equal(RundownAlertLevel.None, CartridgeAlert.Level(Playing(2, phase), Minute, Defaults));

    [Fact]
    public void AnAlertAlsoAppliesWhileTheFileIsFading() =>
        Assert.Equal(RundownAlertLevel.Red, CartridgeAlert.Level(Playing(2, CartridgePhase.Ending), Minute, Defaults));

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void AFileNoLongerThanTheOrangeThresholdNeverAlerts(double duration) =>
        Assert.Equal(RundownAlertLevel.None,
            CartridgeAlert.Level(Playing(2), TimeSpan.FromSeconds(duration), Defaults));

    [Fact]
    public void AFileJustLongerThanTheOrangeThresholdAlerts() =>
        Assert.Equal(RundownAlertLevel.Orange,
            CartridgeAlert.Level(Playing(9), TimeSpan.FromSeconds(10.5), Defaults));

    [Theory]
    [InlineData(12, "0:12")]
    [InlineData(11.2, "0:12")]
    [InlineData(2.01, "0:03")]
    [InlineData(0.2, "0:01")]
    [InlineData(0, "0:00")]
    [InlineData(65, "1:05")]
    public void TheEndLabelRoundsUpToWholeSeconds(double remaining, string expected) =>
        Assert.Equal(expected, CartridgeAlert.FormatWhole(TimeSpan.FromSeconds(remaining)));

    private static CartridgeSlotViewModel Slot(CartridgeAlertSettings? settings = null)
    {
        var slot = new CartridgeSlotViewModel(1) { Alerts = settings ?? CartridgeAlertSettings.Default };
        slot.Assign(new CartridgeSlot(1, 1, "a.wav", "Chronique", null, Minute, null));
        return slot;
    }

    [Fact]
    public void TheCardShowsEndsInOrangeThenRedAndFallsBackWhenPaused()
    {
        var slot = Slot();
        slot.Apply(Playing(30));
        Assert.Equal(CartridgeText.OnAir, slot.StateText);
        Assert.False(slot.IsOrangeAlert || slot.IsRedAlert);

        slot.Apply(Playing(9.2));
        Assert.True(slot.IsOrangeAlert);
        Assert.False(slot.IsRedAlert);
        Assert.Equal(string.Format(CartridgeText.EndsIn, "0:10"), slot.StateText);

        slot.Apply(Playing(2.5));
        Assert.True(slot.IsRedAlert);
        Assert.False(slot.IsOrangeAlert);
        Assert.Equal("FIN DANS 0:03", slot.StateText);

        slot.Apply(Playing(2.5, CartridgePhase.Paused));
        Assert.False(slot.IsRedAlert);
        Assert.Equal(CartridgeText.Paused, slot.StateText);
    }

    [Fact]
    public void OnlyTheRedAlertBlinksAndOnlyWhenAllowed()
    {
        var slot = Slot();
        slot.Apply(Playing(8));
        Assert.False(slot.IsBlinking);
        slot.Apply(Playing(2));
        Assert.True(slot.IsBlinking);

        var steady = Slot(new CartridgeAlertSettings(10, 3, false));
        steady.Apply(Playing(2));
        Assert.True(steady.IsRedAlert);
        Assert.False(steady.IsBlinking);
    }

    [Fact]
    public void TheRescueButtonFollowsTheState()
    {
        var slot = Slot();
        slot.Apply(new CartridgeState(CartridgePhase.Ready, Minute, 0));
        Assert.True(slot.IsReady);
        Assert.Equal("▶", slot.PlayGlyph);
        slot.Apply(Playing(30));
        Assert.False(slot.IsReady);
        Assert.Equal("⏸", slot.PlayGlyph);
        Assert.Equal(string.Format(CartridgeText.RescueName, 1), slot.PlayName);
    }

    [Theory]
    [InlineData(10, 3, true)]
    [InlineData(3, 10, false)]
    [InlineData(5, 5, false)]
    [InlineData(10, 0, false)]
    public void SettingsRequireOrangeAboveRedAboveZero(int orange, int red, bool valid) =>
        Assert.Equal(valid, new CartridgeAlertSettings(orange, red, true).IsValid);

    [Fact]
    public async Task AlertSettingsDefaultToTenAndThreePersistAndRejectInvalidValues()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var preferences = new CartridgePreferences(settings);
        Assert.True(await preferences.LoadAlertsAsync(default));
        Assert.Equal(new CartridgeAlertSettings(10, 3, true), preferences.Alerts);

        await preferences.SaveAlertsAsync(new(20, 5, false), default);
        var reopened = new CartridgePreferences(settings);
        Assert.True(await reopened.LoadAlertsAsync(default));
        Assert.Equal(new CartridgeAlertSettings(20, 5, false), reopened.Alerts);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => preferences.SaveAlertsAsync(new(3, 10, true), default));
        Assert.Equal(new CartridgeAlertSettings(20, 5, false), preferences.Alerts);

        await settings.SetAsync(CartridgePreferences.AlertsKey, "{\"OrangeSeconds\":2,\"RedSeconds\":9,\"Blink\":true}", default);
        var invalid = new CartridgePreferences(settings);
        Assert.False(await invalid.LoadAlertsAsync(default));
        Assert.Equal(CartridgeAlertSettings.Default, invalid.Alerts);

        await settings.SetAsync(CartridgePreferences.AlertsKey, "\"pas un objet\"", default);
        var unreadable = new CartridgePreferences(settings);
        Assert.False(await unreadable.LoadAlertsAsync(default));
        Assert.Equal(CartridgeAlertSettings.Default, unreadable.Alerts);
    }

    [Fact]
    public async Task TheViewModelAppliesSavedAlertsToItsCards()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var model = new CartridgeViewModel(new CartridgeRepository(database), new AntennaLive.Audio.StudioPlayers(), () => true,
            new CartridgePreferences(new SettingRepository(database)));
        await model.LoadAsync();
        Assert.Equal((10, 3, true), (model.AlertOrangeSeconds, model.AlertRedSeconds, model.AlertBlink));

        await model.ApplyAlertsAsync(20, 6, false);
        Assert.Equal(CartridgeText.AlertsSaved, model.Status);
        Assert.Equal((20, 6, false), (model.AlertOrangeSeconds, model.AlertRedSeconds, model.AlertBlink));
        Assert.All(model.Slots, slot => Assert.Equal(20, slot.Alerts.OrangeSeconds));

        await model.ApplyAlertsAsync(4, 9, true);
        Assert.Equal(CartridgeText.InvalidAlerts, model.Status);
        Assert.Equal(20, model.AlertOrangeSeconds);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}
