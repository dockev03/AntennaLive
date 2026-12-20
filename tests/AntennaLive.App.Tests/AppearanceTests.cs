using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Apparence (PER-04) : thème et police enregistrés, valeur illisible ou hors bornes = défauts.</summary>
public sealed class AppearancePreferencesTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }

    private async Task<(SettingRepository Settings, AppearancePreferences Preferences)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        return (settings, new AppearancePreferences(settings));
    }

    [Fact]
    public async Task NothingSavedGivesTheDarkThemeAtFullSize()
    {
        var (_, preferences) = await OpenAsync();
        Assert.True(await preferences.LoadAsync(default));
        Assert.Equal(new Appearance(AppTheme.Dark, 100), preferences.Current);
    }

    [Fact]
    public async Task SavedAppearanceIsReadBack()
    {
        var (settings, preferences) = await OpenAsync();
        await preferences.SaveAsync(new Appearance(AppTheme.Light, 120), default);
        var other = new AppearancePreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(new Appearance(AppTheme.Light, 120), other.Current);
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("""{"Version":2,"Theme":"Light","FontPercent":100}""")]
    [InlineData("""{"Version":1,"Theme":"Rose","FontPercent":100}""")]
    [InlineData("""{"Version":1,"Theme":"Light","FontPercent":250}""")]
    [InlineData("""{"Version":1,"Theme":"Light","FontPercent":105}""")]
    public async Task UnreadableOrOutOfBoundsValueFallsBackToTheDefaults(string json)
    {
        var (settings, preferences) = await OpenAsync();
        await settings.SetAsync(AppearancePreferences.Key, json, default);
        Assert.False(await preferences.LoadAsync(default));
        Assert.Equal(Appearance.Default, preferences.Current);
    }

    [Fact]
    public async Task InvalidAppearanceIsNeverSaved()
    {
        var (_, preferences) = await OpenAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => preferences.SaveAsync(new Appearance(AppTheme.Dark, 95), default));
    }
}

/// <summary>Application du thème clair et de l'échelle de police (PER-04).</summary>
public sealed partial class AppearanceApplyTests
{
    private static string AppDirectory([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AntennaLive.App"));

    [GeneratedRegex("<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]{6})\"")]
    private static partial Regex BrushDefinition();

    [GeneratedRegex("<sys:Double x:Key=\"(FontSize\\w+)\">([\\d.]+)</sys:Double>")]
    private static partial Regex FontDefinition();

    private static string[] BrushKeys(string file) => [.. BrushDefinition().Matches(File.ReadAllText(Path.Combine(AppDirectory(), file)))
        .Select(m => m.Groups[1].Value).Order()];

    [Fact]
    public void LightPaletteDefinesExactlyTheBrushesOfTheDarkTheme() =>
        Assert.Equal(BrushKeys("Theme.xaml"), BrushKeys("Theme.Light.xaml"));

    [Fact]
    public void ScaledFontKeysAreExactlyTheFontSizesOfTheTheme()
    {
        var theme = File.ReadAllText(Path.Combine(AppDirectory(), "Theme.xaml"));
        var defined = FontDefinition().Matches(theme).Select(m => m.Groups[1].Value).Order();
        Assert.Equal(defined, ThemeApplier.FontSizeKeys.Order());
    }

    [Theory]
    [InlineData(12, 0.9, 11)]
    [InlineData(14, 1.1, 15.5)]
    [InlineData(48, 1.3, 62.5)]
    [InlineData(20, 1.0, 20)]
    public void FontSizesAreScaledToTheHalfPoint(double size, double scale, double expected) =>
        Assert.Equal(expected, ThemeApplier.ScaleFont(size, scale));

    [Fact]
    public void FontScaleMultipliesEveryThemeSize()
    {
        var resources = new ResourceDictionary();
        foreach (var key in ThemeApplier.FontSizeKeys)
            resources[key] = 20.0;
        ThemeApplier.Apply(resources, StationIdentity.Default("Radio"), new Appearance(AppTheme.Dark, 120));
        Assert.All(ThemeApplier.FontSizeKeys, key => Assert.Equal(24.0, resources[key]));
    }

    [Fact]
    public void FullSizeAndDarkThemeLeaveTheResourcesUntouched()
    {
        var resources = new ResourceDictionary { ["FontSizeBody"] = 14.0 };
        ThemeApplier.Apply(resources, StationIdentity.Default("Radio"), Appearance.Default);
        Assert.Equal(14.0, resources["FontSizeBody"]);
        Assert.Single(resources.Keys.Cast<object>());
    }

    [Fact]
    public void PaletteBrushesReplaceTheThemeAndAreFrozen()
    {
        var resources = new ResourceDictionary();
        var palette = new ResourceDictionary { ["TextBrush"] = new SolidColorBrush(Color.FromRgb(1, 2, 3)), ["Other"] = 5 };
        ThemeApplier.ApplyPalette(resources, palette);
        Assert.Equal(Color.FromRgb(1, 2, 3), ((SolidColorBrush)resources["TextBrush"]).Color);
        Assert.True(((Freezable)resources["TextBrush"]).IsFrozen);
        Assert.False(resources.Contains("Other"));
    }

    [Fact]
    public void AnAccentTooBrightForTheLightThemeIsIgnoredThereButKeptOnTheDarkOne()
    {
        var station = new StationIdentity("Radio", null, "#FFFFE0");
        var dark = new ResourceDictionary();
        ThemeApplier.ApplyAccent(dark, station, AppTheme.Dark);
        Assert.True(dark.Contains("AccentBrush"));

        var light = new ResourceDictionary();
        ThemeApplier.ApplyAccent(light, station, AppTheme.Light);
        Assert.False(light.Contains("AccentBrush"));

        ThemeApplier.ApplyAccent(light, new StationIdentity("Radio", null, "#FF8800"), AppTheme.Light);
        Assert.True(light.Contains("AccentBrush"));
    }
}

/// <summary>Disposition réglable (PER-05) : écran de chaque module et découpage du 34", sans écran réel.</summary>
public sealed class LayoutEditingTests
{
    private static StudioLayout Default() => StudioLayout.CreateDefault([ScreenLayoutTests.Wide, ScreenLayoutTests.Small]);

    [Fact]
    public void DefaultSplitIsHalfAndHalf()
    {
        var layout = Default();
        Assert.True(layout.SharesScreen);
        Assert.Equal(0.5, layout.RundownShare);
    }

    [Theory]
    [InlineData(0.6, 0.6)]
    [InlineData(0.1, StudioLayout.MinSplit)]
    [InlineData(0.95, StudioLayout.MaxSplit)]
    public void SplitIsClampedAndTheTwoModulesStillTouch(double requested, double expected)
    {
        var layout = Default().WithSplit(requested);
        Assert.True(layout.IsValid);
        Assert.Equal(expected, layout.RundownShare!.Value, 6);
        var plan = LayoutPlanner.Plan(layout, [ScreenLayoutTests.Wide, ScreenLayoutTests.Small]);
        var left = plan.Find(StudioModule.Rundown)!.Bounds;
        var right = plan.Find(StudioModule.CartWall)!.Bounds;
        Assert.Equal(left.Right, right.X);
        Assert.Equal(ScreenLayoutTests.Wide.WorkArea.Right, right.Right);
    }

    [Fact]
    public void NotANumberSplitChangesNothing()
    {
        var layout = Default();
        Assert.Same(layout, layout.WithSplit(double.NaN));
    }

    [Fact]
    public void MovingTheCartWallToTheOtherScreenGivesBothTheirFullScreen()
    {
        var layout = Default().WithMonitor(StudioModule.CartWall, ScreenLayoutTests.Small.Id);
        Assert.False(layout.SharesScreen);
        Assert.Null(layout.RundownShare);
        Assert.Equal(RelativeRect.Full, layout.Find(StudioModule.Rundown)!.Area);
        Assert.Equal(RelativeRect.Full, layout.Find(StudioModule.CartWall)!.Area);
        Assert.True(layout.IsValid);
    }

    [Fact]
    public void BringingThemBackTogetherSharesTheScreenHalfAndHalf()
    {
        var apart = Default().WithMonitor(StudioModule.CartWall, ScreenLayoutTests.Small.Id);
        var together = apart.WithMonitor(StudioModule.CartWall, ScreenLayoutTests.Wide.Id);
        Assert.Equal(0.5, together.RundownShare);
        Assert.Equal(new RelativeRect(0.5, 0, 0.5, 1), together.Find(StudioModule.CartWall)!.Area);
    }

    [Fact]
    public void SplitDoesNothingWhenTheModulesAreOnDifferentScreens()
    {
        var apart = Default().WithMonitor(StudioModule.CartWall, ScreenLayoutTests.Small.Id);
        Assert.Same(apart, apart.WithSplit(0.6));
    }

    [Fact]
    public void LibraryKeepsItsWindowSizeWhenItChangesScreen()
    {
        var before = Default().Find(StudioModule.Library)!;
        var after = Default().WithMonitor(StudioModule.Library, ScreenLayoutTests.Wide.Id).Find(StudioModule.Library)!;
        Assert.Equal(ScreenLayoutTests.Wide.Id, after.MonitorId);
        Assert.Equal(before.Area, after.Area);
        Assert.False(after.Fullscreen);
    }

    [Fact]
    public void TheRundownAlwaysOpensAtStartup()
    {
        var layout = Default().WithOpenAtStartup(StudioModule.Rundown, false).WithOpenAtStartup(StudioModule.Library, true);
        Assert.True(layout.Find(StudioModule.Rundown)!.OpenAtStartup);
        Assert.True(layout.Find(StudioModule.Library)!.OpenAtStartup);
    }

    [Fact]
    public void ChangingTheSameScreenAgainIsANoOp()
    {
        var layout = Default();
        Assert.Same(layout, layout.WithMonitor(StudioModule.Cartridges, ScreenLayoutTests.Small.Id));
    }
}
