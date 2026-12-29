using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

internal static class AppSources
{
    public static string Directory([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "AntennaLive.App"));
}

/// <summary>Thème haut contraste (PER-11) : mêmes clés que le thème sombre, contraste calculé, accent de la charte ignoré.</summary>
public sealed partial class HighContrastTests
{
    [GeneratedRegex("<SolidColorBrush x:Key=\"(\\w+)\" Color=\"(#[0-9A-Fa-f]{6})\"")]
    private static partial Regex BrushDefinition();

    private static Dictionary<string, string> Brushes(string file) => BrushDefinition()
        .Matches(File.ReadAllText(Path.Combine(AppSources.Directory(), file)))
        .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static double Luminance(string hex)
    {
        double Channel(int start)
        {
            double value = Convert.ToInt32(hex.Substring(start, 2), 16) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }

    internal static double Contrast(string first, string second)
    {
        double a = Luminance(first), b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    [Fact]
    public void HighContrastPaletteDefinesExactlyTheBrushesOfTheDarkTheme() =>
        Assert.Equal(Brushes("Theme.xaml").Keys.Order(), Brushes("Theme.HighContrast.xaml").Keys.Order());

    [Theory]
    [InlineData("TextBrush", "BackgroundBrush")]
    [InlineData("TextBrush", "BannerBrush")]
    [InlineData("TextBrush", "SurfaceBrush")]
    [InlineData("TextBrush", "SurfaceRaisedBrush")]
    [InlineData("MutedBrush", "BackgroundBrush")]
    [InlineData("MutedBrush", "SurfaceBrush")]
    [InlineData("DimBrush", "BackgroundBrush")]
    [InlineData("DimBrush", "SurfaceBrush")]
    [InlineData("OnStrongBrush", "ControlBrush")]
    [InlineData("OnStrongBrush", "SelectionBrush")]
    [InlineData("OnStrongBrush", "DangerBrush")]
    [InlineData("OnStrongBrush", "OnAirBrush")]
    [InlineData("OnStrongBrush", "PanicBrush")]
    [InlineData("OnAccentBrush", "AccentBrush")]
    [InlineData("WarningTextBrush", "WarningSurfaceBrush")]
    [InlineData("ErrorTextBrush", "ErrorSurfaceBrush")]
    [InlineData("TextBrush", "RowPlayedBrush")]
    [InlineData("TextBrush", "RowOnAirBrush")]
    [InlineData("TextBrush", "RowNextBrush")]
    [InlineData("TextBrush", "RowFixedBrush")]
    [InlineData("OkBrush", "BackgroundBrush")]
    [InlineData("WarningBrush", "BackgroundBrush")]
    [InlineData("OrangeBrush", "BackgroundBrush")]
    [InlineData("ErrorBrush", "BackgroundBrush")]
    [InlineData("ErrorBrush", "SurfaceBrush")]
    [InlineData("AlertRedBrush", "SurfaceBrush")]
    [InlineData("LineBrush", "BackgroundBrush")]
    public void EveryTextAndStatePairReachesSevenToOne(string foreground, string background)
    {
        var palette = Brushes("Theme.HighContrast.xaml");
        Assert.True(Contrast(palette[foreground], palette[background]) >= 7.0,
            $"{foreground} sur {background} : {Contrast(palette[foreground], palette[background]):0.0}:1");
    }

    [Fact]
    public void TheHighContrastPaletteIsLoadedFromItsOwnFileAndTheDarkOneFromTheDefaultTheme()
    {
        Assert.Equal("Theme.HighContrast.xaml", ThemeApplier.PaletteFile(AppTheme.HighContrast));
        Assert.Equal("Theme.Light.xaml", ThemeApplier.PaletteFile(AppTheme.Light));
        Assert.Null(ThemeApplier.PaletteFile(AppTheme.Dark));
    }

    [Fact]
    public void TheStationAccentNeverReplacesTheHighContrastAccent()
    {
        var resources = new ResourceDictionary();
        ThemeApplier.ApplyAccent(resources, new StationIdentity("Radio", null, "#123456"), AppTheme.HighContrast);
        Assert.False(resources.Contains("AccentBrush"));
    }

    [Fact]
    public async Task HighContrastIsSavedAndReadBack()
    {
        using var directory = new TempDatabase();
        var preferences = new AppearancePreferences(await directory.OpenAsync());
        await preferences.SaveAsync(new Appearance(AppTheme.HighContrast, 110), default);
        var other = new AppearancePreferences(directory.Settings!);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(new Appearance(AppTheme.HighContrast, 110), other.Current);
    }
}

internal sealed class TempDatabase : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    public SettingRepository? Settings { get; private set; }

    public async Task<SettingRepository> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        return Settings = new SettingRepository(database);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

/// <summary>Mode simplifié (PER-10) : réglage, repli des contrôles avancés, antenne jamais masquée.</summary>
[Collection("SimplifiedState")]
public sealed partial class SimplifiedModeTests
{
    private sealed class Probe : DependencyObject;

    [GeneratedRegex("<(?:Button|CheckBox|ListBoxItem|Expander|Border|StackPanel|WrapPanel|TextBlock)\\b[^>]*?local:SimplifiedView\\.IsAdvanced=\"True\"[^>]*>", RegexOptions.Singleline)]
    private static partial Regex AdvancedElement();

    [GeneratedRegex("x:Name=\"(\\w+)\"")]
    private static partial Regex ElementName();

    [GeneratedRegex("Click=\"(\\w+)\"")]
    private static partial Regex ClickHandler();

    private static string[] HiddenIdentifiers(string file) => [.. AdvancedElement()
        .Matches(File.ReadAllText(Path.Combine(AppSources.Directory(), file)))
        .Select(m => (ElementName().Match(m.Value) is { Success: true } named ? named : ClickHandler().Match(m.Value)).Groups[1].Value)
        .Order(StringComparer.Ordinal)];

    [Fact]
    public void TheControlsFoldedByTheSimplifiedModeAreExactlyTheDocumentedOnes()
    {
        Assert.Equal(
            ["AsRunButton", "AsRunWarning", "ImportOnAirDesk", "LinkRundownMedia", "ManualDeck",
             "RundownCutCandidate", "RundownExportPdf", "RundownFitTime", "RundownFixed", "RundownPrint", "RundownRehearsal", "RundownReplace", "RundownRequired", "RundownShowComments"],
            HiddenIdentifiers("MainWindow.xaml"));
        Assert.Equal(
            ["AccessItem", "AlertSettings", "LayoutEditorButton", "LinksItem", "MaintenanceItem", "RoutingItem", "SafetyItem", "ShortcutsButton",
             "SoundItem"],
            HiddenIdentifiers("SettingsWindow.xaml"));
        Assert.Equal(
            ["AzuraCastButton", "AzuraCastSendButton", "CategoryClick", "CheckFilesClick", "ClassifyButton", "DeleteClick", "DeleteFilterClick", "DetectBpmClick", "DuplicatesButton", "Edit", "EditMarkersClick", "EditRightsClick", "EditTagsClick",
             "EditValidityClick", "ExportCsvClick", "GroupVersionsClick", "ImportCsvClick", "ImportReportClick", "ListToLibraryClick", "ListToRundownClick", "LoudnessButton", "MarkFrenchClick", "MetadataClick", "NewChild", "ProcessingButton", "RelinkClick",
             "SaveFilterClick", "ToolsMenuButton", "TransferMenuButton", "UngroupVersionsClick", "UnmarkFrenchClick", "WatchFoldersButton"],
            HiddenIdentifiers("LibraryWindow.xaml"));
        Assert.Equal(["ExportPageClick", "ImportPageClick"], HiddenIdentifiers("CartWallWindow.xaml"));
        Assert.Equal(["SpeedPanel"], HiddenIdentifiers("DeckView.xaml"));
    }

    [Theory]
    [InlineData("MainWindow.xaml")]
    [InlineData("LibraryWindow.xaml")]
    [InlineData("CartWallWindow.xaml")]
    [InlineData("CartridgeWindow.xaml")]
    [InlineData("DeckView.xaml")]
    public void NothingThatRunsTheAirIsEverMarkedAdvanced(string file)
    {
        var antenna = new Regex("Play|Stop|Pause|Panic|Start|Load|Fade|Cart|Next|Preload|Open|Mic|Pfl|Connect|Quit|Session|Admin",
            RegexOptions.IgnoreCase);
        var path = Path.Combine(AppSources.Directory(), file);
        var hidden = File.Exists(path) ? HiddenIdentifiers(file) : [];
        Assert.DoesNotContain(hidden, name => antenna.IsMatch(name) && name is not "CategoryClick");
    }

    [Fact]
    public void AnAdvancedControlStaysFoldedInSimplifiedModeWhateverTheCodeWants()
    {
        var probe = new Probe();
        SimplifiedView.SetIsAdvanced(probe, true);
        var previous = SimplifiedView.Enabled;
        try
        {
            SimplifiedView.Enabled = true;
            Assert.Equal(Visibility.Collapsed, SimplifiedView.Resolve(true, probe));
            Assert.Equal(Visibility.Collapsed, SimplifiedView.Resolve(false, probe));
            SimplifiedView.Enabled = false;
            Assert.Equal(Visibility.Visible, SimplifiedView.Resolve(true, probe));
            Assert.Equal(Visibility.Collapsed, SimplifiedView.Resolve(false, probe));
        }
        finally
        {
            SimplifiedView.Enabled = previous;
        }
    }

    [Fact]
    public void AControlNotMarkedAdvancedFollowsTheCodeEvenInSimplifiedMode()
    {
        var previous = SimplifiedView.Enabled;
        try
        {
            SimplifiedView.Enabled = true;
            Assert.Equal(Visibility.Visible, SimplifiedView.Resolve(true, new Probe()));
        }
        finally
        {
            SimplifiedView.Enabled = previous;
        }
    }

    [Fact]
    public async Task SimplifiedModeIsOffByDefaultSavedAndReadBack()
    {
        using var database = new TempDatabase();
        var settings = await database.OpenAsync();
        var preferences = new SimplifiedPreferences(settings);
        Assert.True(await preferences.LoadAsync(default));
        Assert.False(preferences.Enabled);
        await preferences.SaveAsync(true, default);
        var other = new SimplifiedPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.True(other.Enabled);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("""{"Version":2,"Enabled":true}""")]
    [InlineData("""{"Version":1,"Enabled":"oui"}""")]
    public async Task UnreadableSimplifiedSettingFallsBackToTheFullMode(string json)
    {
        using var database = new TempDatabase();
        var settings = await database.OpenAsync();
        await settings.SetAsync(SimplifiedPreferences.Key, json, default);
        var preferences = new SimplifiedPreferences(settings);
        Assert.False(await preferences.LoadAsync(default));
        Assert.False(preferences.Enabled);
    }
}

/// <summary>Interface FR / EN (PER-09) : réglage, parité des clés et des paramètres entre les <c>.resx</c>.</summary>
[Collection("SimplifiedState")]
public sealed partial class LanguageTests
{
    [GeneratedRegex("<data name=\"(\\w+)\"[^>]*>\\s*<value>(.*?)</value>", RegexOptions.Singleline)]
    private static partial Regex Entry();

    [GeneratedRegex("\\{\\d+(?::[^}]*)?\\}")]
    private static partial Regex Placeholder();

    private static Dictionary<string, string> Read(string path) => Entry().Matches(File.ReadAllText(path))
        .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    public static TheoryData<string> Resources()
    {
        var data = new TheoryData<string>();
        foreach (var path in System.IO.Directory.GetFiles(AppSources.Directory(), "*.resx").Where(p => !p.EndsWith(".en.resx")).Order())
            data.Add(Path.GetFileName(path));
        return data;
    }

    [Theory]
    [MemberData(nameof(Resources))]
    public void EveryFrenchTextHasItsEnglishTranslationWithTheSamePlaceholders(string file)
    {
        var french = Read(Path.Combine(AppSources.Directory(), file));
        var english = Read(Path.Combine(AppSources.Directory(), file.Replace(".resx", ".en.resx")));
        Assert.Equal(french.Keys.Order(), english.Keys.Order());
        foreach (var (key, value) in french)
        {
            Assert.False(string.IsNullOrWhiteSpace(english[key]), $"{file} {key} : traduction vide");
            Assert.Equal(Placeholder().Matches(value).Select(m => m.Value).Order(),
                Placeholder().Matches(english[key]).Select(m => m.Value).Order());
        }
    }

    [Fact]
    public void ALanguageSelectsItsOwnTexts()
    {
        // Seule la culture du thread de test change : celle par défaut du processus est partagée avec les tests qui tournent en parallèle.
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = UiLanguages.Culture(UiLanguage.English);
            Assert.Equal("Simplified mode", AppearanceText.Simplified);
            CultureInfo.CurrentUICulture = UiLanguages.Culture(UiLanguage.French);
            Assert.Equal("Mode simplifié", AppearanceText.Simplified);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void EachLanguageMapsToItsInterfaceCulture()
    {
        Assert.Equal("fr", UiLanguages.Culture(UiLanguage.French).Name);
        Assert.Equal("en", UiLanguages.Culture(UiLanguage.English).Name);
        Assert.Equal(Enum.GetValues<UiLanguage>().Order(), UiLanguages.All.Order());
    }

    [Fact]
    public async Task FrenchIsTheDefaultAndTheChoiceIsSavedAndReadBack()
    {
        using var database = new TempDatabase();
        var settings = await database.OpenAsync();
        var preferences = new LanguagePreferences(settings);
        Assert.True(await preferences.LoadAsync(default));
        Assert.Equal(UiLanguage.French, preferences.Current);
        await preferences.SaveAsync(UiLanguage.English, default);
        var other = new LanguagePreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(UiLanguage.English, other.Current);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("""{"Version":1,"Language":"Klingon"}""")]
    [InlineData("""{"Version":3,"Language":"English"}""")]
    [InlineData("""{"Version":1,"Language":"7"}""")]
    public async Task UnreadableLanguageFallsBackToFrench(string json)
    {
        using var database = new TempDatabase();
        var settings = await database.OpenAsync();
        await settings.SetAsync(LanguagePreferences.Key, json, default);
        var preferences = new LanguagePreferences(settings);
        Assert.False(await preferences.LoadAsync(default));
        Assert.Equal(UiLanguage.French, preferences.Current);
    }
}
