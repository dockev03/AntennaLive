using System.Windows;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class ScreenLayoutTests
{
    // 34" : 3440 x 1440 ; 24" : 1920 x 1080, à sa droite. La barre des tâches retire 40 px au 34".
    internal static readonly MonitorInfo Wide = new("WIDE", new PixelRect(0, 0, 3440, 1440), new PixelRect(0, 0, 3440, 1400), true);
    internal static readonly MonitorInfo Small = new("SMALL", new PixelRect(3440, 0, 1920, 1080), new PixelRect(3440, 0, 1920, 1080), false);

    [Fact]
    public void HalvesOfAnOddWidthTouchWithoutGapOrOverlap()
    {
        var area = new PixelRect(0, 0, 3441, 1400);
        var left = new RelativeRect(0, 0, 0.5, 1).ToPixels(area);
        var right = new RelativeRect(0.5, 0, 0.5, 1).ToPixels(area);
        Assert.Equal(left.Right, right.X);
        Assert.Equal(area.Right, right.Right);
    }

    [Theory]
    [InlineData(-0.1, 0, 0.5, 1)]
    [InlineData(0, 0, 0.05, 1)]
    [InlineData(0.6, 0, 0.5, 1)]
    [InlineData(double.NaN, 0, 0.5, 1)]
    public void InvalidFractionsAreRejected(double x, double y, double width, double height) =>
        Assert.False(new RelativeRect(x, y, width, height).IsValid);

    [Fact]
    public void DefaultPutsRundownAndCartWallOnHalvesOfTheBigScreenAndCartridgesOnTheOther()
    {
        // L'ordre de l'énumération ne compte pas : le plus grand écran est le 34".
        var layout = StudioLayout.CreateDefault([Small, Wide]);
        var plan = LayoutPlanner.Plan(layout, [Small, Wide]);

        Assert.Equal(new PixelRect(0, 0, 1720, 1400), plan.Find(StudioModule.Rundown)!.Bounds);
        Assert.Equal(new PixelRect(1720, 0, 1720, 1400), plan.Find(StudioModule.CartWall)!.Bounds);
        Assert.Equal(Small.WorkArea, plan.Find(StudioModule.Cartridges)!.Bounds);
        Assert.All([StudioModule.Rundown, StudioModule.CartWall, StudioModule.Cartridges],
            module => Assert.True(plan.Find(module)!.Fullscreen));
        Assert.False(plan.Find(StudioModule.Library)!.Fullscreen);
        Assert.True(layout.IsValid);
        Assert.Empty(plan.MissingMonitorIds);
    }

    [Fact]
    public void WithASingleScreenEveryModuleIsAWindowInCascadeAndNothingIsReportedMissing()
    {
        var plan = LayoutPlanner.Plan(StudioLayout.CreateDefault([Wide]), [Wide]);
        Assert.All(plan.Placements, p => Assert.True(p.Degraded && !p.Fullscreen));
        Assert.Empty(plan.MissingMonitorIds);
        Assert.Equal(plan.Placements.Count, plan.Placements.Select(p => p.Bounds).Distinct().Count());
        Assert.All(plan.Placements, p => Assert.True(Wide.WorkArea.IntersectionArea(p.Bounds) == (long)p.Bounds.Width * p.Bounds.Height));
    }

    [Fact]
    public void AMissingScreenSendsItsModulesToTheMainScreenWithoutTouchingTheSavedLayout()
    {
        var saved = StudioLayout.CreateDefault([Wide, Small]);
        var plan = LayoutPlanner.Plan(saved, [Wide]);

        var cartridges = plan.Find(StudioModule.Cartridges)!;
        Assert.True(cartridges.Degraded);
        Assert.False(cartridges.Fullscreen);
        Assert.Equal(["SMALL"], plan.MissingMonitorIds);
        Assert.False(plan.Find(StudioModule.CartWall)!.Degraded);
        Assert.Equal("SMALL", saved.Find(StudioModule.Cartridges)!.MonitorId);
    }

    [Fact]
    public void AChangeOfResolutionRescalesTheSameLayout()
    {
        var layout = StudioLayout.CreateDefault([Wide, Small]);
        var lowRes = new MonitorInfo("WIDE", new PixelRect(0, 0, 2560, 1080), new PixelRect(0, 0, 2560, 1040), true);

        var plan = LayoutPlanner.Plan(layout, [lowRes, Small]);

        Assert.Equal(new PixelRect(1280, 0, 1280, 1040), plan.Find(StudioModule.CartWall)!.Bounds);
        Assert.False(plan.Find(StudioModule.CartWall)!.Degraded);
    }

    [Fact]
    public void ScreensArePairedByIdEvenWhenTheirOrderChanges()
    {
        var layout = StudioLayout.CreateDefault([Wide, Small]);
        var moved = Small with { Bounds = new PixelRect(-1920, 0, 1920, 1080), WorkArea = new PixelRect(-1920, 0, 1920, 1080) };
        var plan = LayoutPlanner.Plan(layout, [moved, Wide]);
        Assert.Equal(moved.WorkArea, plan.Find(StudioModule.Cartridges)!.Bounds);
    }

    [Fact]
    public void CaptureKeepsTheScreenWithTheLargestOverlapAndFractionsSurviveRescaling()
    {
        var window = new PixelRect(1720, 0, 1720, 1400);
        var captured = LayoutPlanner.Capture(window, [Wide, Small]);
        Assert.Equal("WIDE", captured!.Value.MonitorId);
        Assert.Equal(new RelativeRect(0.5, 0, 0.5, 1), captured.Value.Area);
        Assert.Null(LayoutPlanner.Capture(new PixelRect(9000, 9000, 100, 100), [Wide, Small]));
    }

    [Fact]
    public void MergeDoesNotSaveAFallbackWindowOverTheRealScreen()
    {
        var layout = StudioLayout.CreateDefault([Wide, Small]);
        var open = new[]
        {
            (StudioModule.CartWall, new PixelRect(100, 100, 900, 700), false),
            (StudioModule.Cartridges, new PixelRect(200, 200, 900, 700), true)
        };

        var (merged, skipped) = LayoutPlanner.Merge(layout, open, [Wide]);

        Assert.Equal([StudioModule.Cartridges], skipped);
        Assert.Equal("SMALL", merged.Find(StudioModule.Cartridges)!.MonitorId);
        Assert.Equal("WIDE", merged.Find(StudioModule.CartWall)!.MonitorId);
        Assert.NotEqual(layout.Find(StudioModule.CartWall)!.Area, merged.Find(StudioModule.CartWall)!.Area);
    }

    [Fact]
    public void FullscreenToggleLeavesTheLibraryAsAWindow()
    {
        var layout = StudioLayout.CreateDefault([Wide, Small]).WithFullscreen(false);
        Assert.All(layout.Modules, m => Assert.False(m.Fullscreen));
        var back = layout.WithFullscreen(true);
        Assert.False(back.Find(StudioModule.Library)!.Fullscreen);
        Assert.True(back.Find(StudioModule.Rundown)!.Fullscreen);
    }
}

public sealed class LayoutPreferencesTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<(SettingRepository Settings, LayoutPreferences Preferences)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        return (settings, new LayoutPreferences(settings));
    }

    public void Dispose() => directory.Delete(true);

    [Fact]
    public async Task NothingSavedMeansNoLayoutAndNoError()
    {
        var (_, preferences) = await OpenAsync();
        Assert.True(await preferences.LoadAsync(default));
        Assert.Null(preferences.Saved);
    }

    [Fact]
    public async Task ASavedLayoutIsReadBackIdentically()
    {
        var (settings, preferences) = await OpenAsync();
        var layout = StudioLayout.CreateDefault([ScreenLayoutTests.Wide, ScreenLayoutTests.Small]);
        await preferences.SaveAsync(layout, default);

        var other = new LayoutPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(layout.Modules, other.Saved!.Modules);
    }

    [Theory]
    [InlineData("\"pas une disposition\"")]
    [InlineData("{}")]
    [InlineData("{\"Version\":2,\"Modules\":[]}")]
    [InlineData("{\"Version\":1,\"Modules\":[{\"Module\":\"Inconnu\",\"X\":0,\"Y\":0,\"Width\":1,\"Height\":1}]}")]
    [InlineData("{\"Version\":1,\"Modules\":[{\"Module\":\"CartWall\",\"X\":0.8,\"Y\":0,\"Width\":0.5,\"Height\":1}]}")]
    [InlineData("{\"Version\":1,\"Modules\":[{\"Module\":\"CartWall\",\"X\":0,\"Y\":0,\"Width\":1,\"Height\":1},{\"Module\":\"CartWall\",\"X\":0,\"Y\":0,\"Width\":1,\"Height\":1}]}")]
    public async Task AnUnreadableOrIncoherentLayoutIsRefusedAndLeavesNothingSaved(string json)
    {
        var (settings, preferences) = await OpenAsync();
        await settings.SetAsync(LayoutPreferences.Key, json, default);
        Assert.False(await preferences.LoadAsync(default));
        Assert.Null(preferences.Saved);
    }

    [Fact]
    public async Task AnInvalidLayoutCannotBeSaved()
    {
        var (_, preferences) = await OpenAsync();
        var bad = new StudioLayout([new ModuleLayout(StudioModule.CartWall, "X", new RelativeRect(0, 0, 2, 1), true, true)]);
        await Assert.ThrowsAsync<ArgumentException>(() => preferences.SaveAsync(bad, default));
    }

    [Fact]
    public async Task ModulesMissingFromTheSavedFileFallBackToTheDefaults()
    {
        var (_, preferences) = await OpenAsync();
        var defaults = StudioLayout.CreateDefault([ScreenLayoutTests.Wide, ScreenLayoutTests.Small]);
        await preferences.SaveAsync(new StudioLayout([defaults.Find(StudioModule.CartWall)!]), default);
        var complete = preferences.Saved!.WithDefaults(defaults);
        Assert.Equal(4, complete.Modules.Count);
        Assert.NotNull(complete.Find(StudioModule.Library));
    }
}

public sealed class TouchGestureTests
{
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(400);
    private static TimeSpan At(int ms) => TimeSpan.FromMilliseconds(ms);

    private static TouchGestureTracker Tracker() => new(Hold, 6);

    [Fact]
    public void ALightTapIsATap()
    {
        var tracker = Tracker();
        tracker.Down(new Point(10, 10), At(0));
        Assert.Equal(TouchGestureKind.Undecided, tracker.Move(new Point(12, 11), At(50)));
        Assert.True(tracker.Up());
    }

    [Fact]
    public void AQuickVerticalSlideScrollsAndNeverDrags()
    {
        var tracker = Tracker();
        tracker.Down(new Point(10, 10), At(0));
        Assert.Equal(TouchGestureKind.Pan, tracker.Move(new Point(11, 40), At(60)));
        Assert.Equal(TouchGestureKind.Pan, tracker.Move(new Point(60, 400), At(900))); // Même très tard : le choix est définitif.
        Assert.False(tracker.Up());
    }

    [Fact]
    public void APressHeldThenMovedStartsADrag()
    {
        var tracker = Tracker();
        tracker.Down(new Point(10, 10), At(0));
        Assert.Equal(TouchGestureKind.Undecided, tracker.Move(new Point(10, 12), At(300)));
        Assert.Equal(TouchGestureKind.Drag, tracker.Move(new Point(10, 60), At(450)));
    }

    [Fact]
    public void AMostlyHorizontalGestureDragsWithoutWaiting()
    {
        var tracker = Tracker();
        tracker.Down(new Point(10, 10), At(0));
        Assert.Equal(TouchGestureKind.Drag, tracker.Move(new Point(80, 18), At(40)));
    }

    [Fact]
    public void AHeldPressReleasedInPlaceIsStillATap()
    {
        var tracker = Tracker();
        tracker.Down(new Point(10, 10), At(0));
        Assert.Equal(TouchGestureKind.Undecided, tracker.Move(new Point(10, 10), At(800)));
        Assert.True(tracker.Up());
    }

    [Fact]
    public void ANewGestureStartsFresh()
    {
        var tracker = Tracker();
        tracker.Down(new Point(0, 0), At(0));
        tracker.Move(new Point(0, 50), At(10));
        tracker.Up();
        tracker.Down(new Point(0, 0), At(2000));
        Assert.Equal(TouchGestureKind.Undecided, tracker.Kind);
    }
}

/// <summary>Inventaire des cibles tactiles (PER-02) : aucun contrôle sur lequel on appuie ne descend sous 48 DIP.</summary>
public sealed class TouchTargetInventoryTests
{
    private static string AppDirectory([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AntennaLive.App"));

    private static readonly string[] Interactive = ["Button", "ToggleButton", "ComboBox", "TextBox", "CheckBox"];

    [Fact]
    public void NoInteractiveElementDeclaresAHeightBelowTheMinimum()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.GetFiles(AppDirectory(), "*.xaml"))
        {
            foreach (var element in System.Xml.Linq.XDocument.Load(file).Descendants()
                         .Where(e => Interactive.Contains(e.Name.LocalName)))
            {
                foreach (var name in new[] { "Height", "MinHeight" })
                {
                    if (double.TryParse(element.Attribute(name)?.Value, System.Globalization.CultureInfo.InvariantCulture, out double value)
                        && value < TouchTargets.Minimum)
                        offenders.Add($"{Path.GetFileName(file)} {element.Name.LocalName} {name}={value}");
                }
            }
        }
        Assert.Empty(offenders);
    }

    [Fact]
    public void ImplicitStylesGiveEveryInteractiveControlTheMinimumHeight()
    {
        var styles = new[] { "Buttons.xaml", "Controls.xaml" }
            .SelectMany(file => System.Xml.Linq.XDocument.Load(Path.Combine(AppDirectory(), file)).Descendants()).ToArray();
        foreach (var type in new[]
                 {
                     "Button", "ComboBox", "ComboBoxItem", "ListBoxItem", "TextBox", "PasswordBox", "DatePicker", "CheckBox",
                     "DataGridRow", "MenuItem"
                 })
        {
            var style = styles.First(e => e.Name.LocalName == "Style" && e.Attribute("TargetType")?.Value == type
                && e.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}Key") is null);
            Assert.Contains(style.Elements(), s => s.Attribute("Property")?.Value == "MinHeight"
                && s.Attribute("Value")!.Value.Contains("TouchTargets.Minimum"));
        }
    }

    [Fact]
    public void TheMinimumIsAtLeastFortyEightAndOnAirActionsAreLarger()
    {
        Assert.True(TouchTargets.Minimum >= 48);
        Assert.True(TouchTargets.OnAir > TouchTargets.Minimum);
        Assert.True(TouchTargets.Spacing >= 8);
    }
}
