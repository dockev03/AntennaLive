using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartWallPreferencesTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<(SettingRepository Settings, CartWallPreferences Preferences)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        return (settings, new CartWallPreferences(settings));
    }

    [Fact]
    public async Task DefaultsToThreeHundredMilliseconds()
    {
        var (_, preferences) = await OpenAsync();
        Assert.True(await preferences.LoadAsync(default));
        Assert.Equal(TimeSpan.FromMilliseconds(300), preferences.StopFade);
    }

    [Fact]
    public async Task SavedValueIsReadBackAndZeroMeansHardStop()
    {
        var (settings, preferences) = await OpenAsync();
        await preferences.SaveAsync(1200, default);
        var other = new CartWallPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(1200, other.StopFadeMilliseconds);

        await preferences.SaveAsync(0, default);
        await other.LoadAsync(default);
        Assert.Equal(TimeSpan.Zero, other.StopFade);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5001)]
    public async Task OutOfRangeValuesAreRefusedAndNothingIsSaved(int value)
    {
        var (settings, preferences) = await OpenAsync();
        await Assert.ThrowsAnyAsync<ArgumentException>(() => preferences.SaveAsync(value, default));
        Assert.Null(await settings.GetAsync(CartWallPreferences.Key, default));
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("-5")]
    [InlineData("99999")]
    public async Task CorruptOrOutOfRangeStoredValueFallsBackToTheDefault(string json)
    {
        var (settings, preferences) = await OpenAsync();
        await settings.SetAsync(CartWallPreferences.Key, json, default);
        Assert.False(await preferences.LoadAsync(default));
        Assert.Equal(CartWallPreferences.DefaultStopFadeMilliseconds, preferences.StopFadeMilliseconds);
    }

    [Fact]
    public async Task TheOpenProfileIsStoredAndReadBack()
    {
        var (settings, preferences) = await OpenAsync();
        Assert.True(await preferences.LoadAsync(default));
        Assert.Equal(0, preferences.ProfileId);

        await preferences.SaveProfileAsync(7, default);
        var other = new CartWallPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(7, other.ProfileId);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => preferences.SaveProfileAsync(-1, default));
    }

    [Theory]
    [InlineData("\"abc\"")]
    [InlineData("-3")]
    public async Task CorruptStoredProfileFallsBackToTheFirstProfileWithoutTouchingTheFade(string json)
    {
        var (settings, preferences) = await OpenAsync();
        await preferences.SaveAsync(900, default);
        await settings.SetAsync(CartWallPreferences.ProfileKey, json, default);
        var other = new CartWallPreferences(settings);
        Assert.False(await other.LoadAsync(default));
        Assert.Equal(0, other.ProfileId);
        Assert.Equal(900, other.StopFadeMilliseconds);
    }

    public void Dispose() => directory.Delete(true);
}
