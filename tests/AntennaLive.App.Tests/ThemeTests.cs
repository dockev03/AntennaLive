using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Charte de la station (PER-03) : fichier absent, partiel ou invalide, l'antenne démarre toujours.</summary>
public sealed class StationCharterTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();

    public void Dispose() => folder.Delete(true);

    private Task<CharterLoad> LoadAsync() => StationCharter.LoadAsync(folder.FullName, "Defaut", CancellationToken.None);

    private void Write(string json) => File.WriteAllText(Path.Combine(folder.FullName, StationCharter.FileName), json);

    [Fact]
    public async Task MissingFileGivesTheDefaultIdentity()
    {
        var load = await LoadAsync();
        Assert.Equal(StationIdentity.Default("Defaut"), load.Identity);
        Assert.Empty(load.Ignored);
    }

    [Fact]
    public async Task ReadsNameLogoAndAccent()
    {
        File.WriteAllBytes(Path.Combine(folder.FullName, "logo.png"), [1, 2, 3]);
        Write("""{ "name": "  Radio Test ", "logo": "logo.png", "accent": "#ff8800" }""");
        var load = await LoadAsync();
        Assert.Equal("Radio Test", load.Identity.Name);
        Assert.Equal(Path.Combine(folder.FullName, "logo.png"), load.Identity.LogoPath);
        Assert.Equal("#FF8800", load.Identity.AccentHex);
        Assert.Empty(load.Ignored);
    }

    [Fact]
    public async Task MalformedJsonFallsBackAndIsReported()
    {
        Write("{ pas du json");
        var load = await LoadAsync();
        Assert.Equal(StationIdentity.Default("Defaut"), load.Identity);
        Assert.Equal([StationCharter.FileName], load.Ignored);
    }

    [Theory]
    [InlineData("#101010")] // Trop sombre sur un fond sombre : illisible.
    [InlineData("ff8800")]
    [InlineData("#ff88")]
    [InlineData("red")]
    public async Task UnusableAccentIsIgnoredButTheNameIsKept(string accent)
    {
        Write($$"""{ "name": "Radio Test", "accent": "{{accent}}" }""");
        var load = await LoadAsync();
        Assert.Equal("Radio Test", load.Identity.Name);
        Assert.Null(load.Identity.AccentHex);
        Assert.Equal(["Accent"], load.Ignored);
    }

    [Fact]
    public async Task NameOutOfBoundsFallsBackToTheDefault()
    {
        Write($$"""{ "name": "{{new string('x', StationCharter.MaxNameLength + 1)}}" }""");
        var load = await LoadAsync();
        Assert.Equal("Defaut", load.Identity.Name);
        Assert.Equal(["Name"], load.Ignored);
    }

    [Theory]
    [InlineData("..\\\\secret.png")]
    [InlineData("sub\\\\logo.png")]
    [InlineData("C:\\\\Windows\\\\logo.png")]
    [InlineData("logo.jpg")]
    [InlineData("absent.png")]
    [InlineData("")]
    public async Task LogoMustBeAPngInTheDataFolder(string logo)
    {
        File.WriteAllBytes(Path.Combine(folder.FullName, "logo.jpg"), [1]);
        Write($$"""{ "logo": "{{logo}}" }""");
        var load = await LoadAsync();
        Assert.Null(load.Identity.LogoPath);
        Assert.Equal(["Logo"], load.Ignored);
    }

    [Fact]
    public async Task EmptyOrOversizedLogoIsIgnored()
    {
        File.WriteAllBytes(Path.Combine(folder.FullName, "empty.png"), []);
        File.WriteAllBytes(Path.Combine(folder.FullName, "big.png"), new byte[StationCharter.MaxLogoBytes + 1]);
        foreach (var name in new[] { "empty.png", "big.png" })
        {
            Write($$"""{ "logo": "{{name}}" }""");
            Assert.Equal(["Logo"], (await LoadAsync()).Ignored);
        }
    }
}

/// <summary>Application de la charte au thème unique (PER-04) : seul l'accent change.</summary>
public sealed class ThemeApplierTests
{
    [Fact]
    public void AccentReplacesTheBrushesAndDarkensTheDimOne()
    {
        var resources = new ResourceDictionary();
        ThemeApplier.Apply(resources, new StationIdentity("Radio", null, "#FF8800"));
        Assert.Equal(Color.FromRgb(0xFF, 0x88, 0x00), ((SolidColorBrush)resources["AccentBrush"]).Color);
        Assert.Equal(Color.FromRgb(153, 82, 0), ((SolidColorBrush)resources["AccentDimBrush"]).Color);
        Assert.True(((Freezable)resources["AccentBrush"]).IsFrozen);
    }

    [Fact]
    public void NoAccentLeavesTheThemeUntouched()
    {
        var resources = new ResourceDictionary();
        ThemeApplier.Apply(resources, StationIdentity.Default("Radio"));
        Assert.Empty(resources.Keys.Cast<object>());
    }

    [Fact]
    public void CategoryColorFallsBackWhenInvalid()
    {
        var fallback = Brushes.Transparent;
        Assert.Same(fallback, ThemeApplier.FromHex(null, fallback));
        Assert.Same(fallback, ThemeApplier.FromHex("rouge", fallback));
        Assert.Same(fallback, ThemeApplier.FromHex("#12345", fallback));
        Assert.Equal(Color.FromRgb(1, 2, 3), ((SolidColorBrush)ThemeApplier.FromHex("#010203", fallback)).Color);
    }
}

/// <summary>Bandeau commun : mode, voyants d'état et identité. Une intégration absente ou en panne ne se voit qu'ici.</summary>
public sealed class StudioBannerLightsTests
{
    private static StudioBannerModel Create(X32StatusViewModel? x32 = null, StationIdentity? station = null)
    {
        var time = new ManualTime();
        return new StudioBannerModel(new StudioClock(time), null, new PanicService(null!, null, () => TimeSpan.Zero, time),
            new PanicHold(time), station, x32);
    }

    [Fact]
    public void LightsAreListedInTheOrderOfTheBanner()
    {
        Assert.Equal(["audio", "x32", "azuracast", "onairdesk"], Create().Lights.Select(light => light.Id));
    }

    [Fact]
    public void AudioFollowsTheOutputMode()
    {
        var banner = Create();
        Assert.Equal((LightState.Off, false), (banner.Audio.State, banner.IsDegraded));

        banner.SetAudio(OutputMode.XUsb);
        Assert.Equal((LightState.Ok, false), (banner.Audio.State, banner.IsDegraded));
        Assert.Equal($"{BannerText.AudioLabel} {BannerText.AudioXUsb}", banner.Audio.Text);

        banner.SetAudio(OutputMode.Wasapi);
        Assert.Equal((LightState.Warning, true), (banner.Audio.State, banner.IsDegraded));

        banner.SetAudio(OutputMode.Offline);
        Assert.Equal((LightState.Off, false), (banner.Audio.State, banner.IsDegraded));
    }

    [Fact]
    public void NotYetBuiltIntegrationsAreOffAndSayWhy()
    {
        var banner = Create();
        foreach (var light in new[] { banner.AzuraCast, banner.OnAirDesk })
        {
            Assert.Equal(LightState.Off, light.State);
            Assert.Equal(BannerText.NotConfigured, light.StateText);
            Assert.NotEmpty(light.Detail);
        }
    }

    [Fact]
    public async Task X32LightFollowsTheConsoleFromAnyThread()
    {
        var console = new FakeX32Console();
        var banner = Create(new X32StatusViewModel(console));
        Assert.Equal((LightState.Off, BannerText.X32Disabled), (banner.X32.State, banner.X32.StateText));

        await Task.Run(() => console.Set(new X32ConsoleState(X32Status.Searching)));
        Assert.Equal(LightState.Warning, banner.X32.State);
        await Task.Run(() => console.Set(new X32ConsoleState(X32Status.Offline)));
        Assert.Equal((LightState.Error, BannerText.X32Offline), (banner.X32.State, banner.X32.StateText));
        await Task.Run(() => console.Connect());
        Assert.Equal((LightState.Ok, BannerText.X32Connected), (banner.X32.State, banner.X32.StateText));
    }

    [Fact]
    public void LightsNotifyTheirTextWhenTheStateChanges()
    {
        var light = new StatusLight("test", "TEST");
        var changed = new List<string?>();
        light.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        light.Set(LightState.Ok, "OK", "detail");
        Assert.Contains(nameof(StatusLight.Text), changed);
        Assert.Equal("TEST OK", light.Text);
    }

    [Fact]
    public void ModeIsShownInCapitals()
    {
        var banner = Create();
        banner.SetRundownMode("Assisté");
        Assert.Equal(string.Format(BannerText.Mode, "ASSISTÉ"), banner.RundownModeText);
    }

    [Fact]
    public void StationDefaultsToAnEmptyIdentityWhenNoneIsGiven()
    {
        Assert.Equal(StationIdentity.Default(""), Create().Station);
        var given = new StationIdentity("Radio", null, "#FFFFFF");
        Assert.Same(given, Create(station: given).Station);
    }
}

/// <summary>Thème unique (PER-04) : plus aucune couleur en dur dans les fenêtres migrées, et toute clé utilisée existe.</summary>
public sealed partial class ThemeGuardTests
{
    /// <summary>Fenêtres pas encore migrées. 07d les migre : cette liste ne doit que raccourcir.</summary>
    private static readonly string[] PendingMigration =
    [
        "CartWallWindow.xaml", "CartridgeWindow.xaml", "CartridgePickerDialog.xaml", "CategoryDialog.xaml",
        "LibraryWindow.xaml", "MarkersDialog.xaml", "X32Window.xaml"
    ];

    private static string AppDirectory([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AntennaLive.App"));

    [GeneratedRegex("#[0-9A-Fa-f]{6,8}\\b")]
    private static partial Regex HexColor();

    [GeneratedRegex(@"\{(?:Static|Dynamic)Resource (\w+)\}")]
    private static partial Regex ResourceUse();

    private static IEnumerable<string> XamlFiles() => Directory.GetFiles(AppDirectory(), "*.xaml");

    [Fact]
    public void MigratedWindowsDeclareNoColorOutsideTheTheme()
    {
        var offenders = XamlFiles()
            .Where(file => Path.GetFileName(file) != "Theme.xaml" && !PendingMigration.Contains(Path.GetFileName(file)))
            .Where(file => HexColor().IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);
        Assert.Empty(offenders);
    }

    [Fact]
    public void ThePendingListHasNoStaleEntry()
    {
        foreach (var name in PendingMigration)
            Assert.True(HexColor().IsMatch(File.ReadAllText(Path.Combine(AppDirectory(), name))),
                $"{name} n'a plus de couleur en dur : le retirer de la liste.");
    }

    [Fact]
    public void EveryThemeKeyUsedByAWindowIsDefined()
    {
        var theme = File.ReadAllText(Path.Combine(AppDirectory(), "Theme.xaml"));
        var defined = Regex.Matches(theme, "x:Key=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        var missing = new List<string>();
        foreach (var file in XamlFiles())
        {
            foreach (Match use in ResourceUse().Matches(File.ReadAllText(file)))
            {
                string key = use.Groups[1].Value;
                bool themed = key.EndsWith("Brush", StringComparison.Ordinal) || key.StartsWith("FontSize", StringComparison.Ordinal)
                    || key == "DigitsFont";
                if (themed && !defined.Contains(key))
                    missing.Add($"{Path.GetFileName(file)} {key}");
            }
        }
        Assert.Empty(missing);
    }

    [Fact]
    public void TheThemeDefinesEachKeyOnce()
    {
        var theme = File.ReadAllText(Path.Combine(AppDirectory(), "Theme.xaml"));
        var keys = Regex.Matches(theme, "x:Key=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
    }
}
