using System.Windows;
using System.Windows.Media;

namespace AntennaLive.App;

/// <summary>
/// Applique la charte, le thème et la taille de police au thème unique (PER-03, PER-04). Seul l'accent est personnalisable : les couleurs d'état (voyants,
/// alertes, ON AIR) gardent leur sens quelle que soit la station. À appeler avant la création des fenêtres.
/// </summary>
public static class ThemeApplier
{
    /// <summary>Part de l'accent conservée pour sa version sombre (case cochée, progression de la ligne en cours).</summary>
    internal const double DimFactor = 0.6;

    /// <summary>Luminance relative maximale de l'accent sur le thème clair : au-delà, il se confond avec le fond.</summary>
    internal const double MaximumLightAccentLuminance = 0.6;

    /// <summary>Tailles de police du thème, mises à l'échelle par le réglage d'apparence (<c>FontSize*</c> de Theme.xaml).</summary>
    internal static readonly IReadOnlyList<string> FontSizeKeys =
    [
        "FontSizeSmall", "FontSizeBody", "FontSizeRow", "FontSizeSection", "FontSizeDigits", "FontSizeTitle",
        "FontSizeOnAir", "FontSizeIntro", "FontSizeClock", "FontSizeRemaining"
    ];

    public static void Apply(ResourceDictionary resources, StationIdentity station, Appearance? appearance = null)
    {
        appearance ??= Appearance.Default;
        if (PaletteFile(appearance.Theme) is { } file)
            ApplyPalette(resources, LoadPalette(file));
        ApplyAccent(resources, station, appearance.Theme);
        ApplyFontScale(resources, appearance.FontScale);
    }

    /// <summary>Remplace les pinceaux du thème par ceux de la palette (mêmes clés que Theme.xaml).</summary>
    internal static void ApplyPalette(ResourceDictionary resources, ResourceDictionary palette)
    {
        foreach (var key in palette.Keys.Cast<object>().ToArray())
        {
            if (palette[key] is SolidColorBrush brush)
                resources[key] = Freeze(new SolidColorBrush(brush.Color));
        }
    }

    /// <summary>Fichier de palette du thème ; nul pour le thème sombre, qui est celui de Theme.xaml.</summary>
    internal static string? PaletteFile(AppTheme theme) => theme switch
    {
        AppTheme.Light => "Theme.Light.xaml",
        AppTheme.HighContrast => "Theme.HighContrast.xaml",
        _ => null
    };

    private static ResourceDictionary LoadPalette(string file) => new() { Source = new Uri(file, UriKind.Relative) };

    internal static void ApplyAccent(ResourceDictionary resources, StationIdentity station, AppTheme theme)
    {
        // Haut contraste : l'accent jaune du thème garantit le contraste, la charte n'y change rien (PER-11).
        if (theme == AppTheme.HighContrast || station.AccentHex is not { } hex)
            return;
        if (theme == AppTheme.Light && StationCharter.Luminance(hex) > MaximumLightAccentLuminance)
            return;
        var accent = ParseHex(hex);
        resources["AccentBrush"] = Freeze(new SolidColorBrush(accent));
        resources["AccentDimBrush"] = Freeze(new SolidColorBrush(Color.FromRgb(Dim(accent.R), Dim(accent.G), Dim(accent.B))));
    }

    /// <summary>Multiplie chaque taille de police du thème, arrondie au demi-point. 100 % : rien ne change.</summary>
    private static void ApplyFontScale(ResourceDictionary resources, double scale)
    {
        if (Math.Abs(scale - 1) < 1e-9)
            return;
        foreach (var key in FontSizeKeys)
        {
            if (resources[key] is double size)
                resources[key] = ScaleFont(size, scale);
        }
    }

    internal static double ScaleFont(double size, double scale) => Math.Round(size * scale * 2, MidpointRounding.AwayFromZero) / 2;

    /// <summary>Pinceau d'une couleur <c>#RRGGBB</c> (catégories de la médiathèque) ; à défaut, l'accent du thème.</summary>
    public static Brush FromHex(string? hex, Brush fallback) =>
        hex is { Length: 7 } && hex[0] == '#' && uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier,
            null, out _)
            ? Freeze(new SolidColorBrush(ParseHex(hex)))
            : fallback;

    /// <summary>Accent courant du thème (charte comprise) ; transparent si l'application n'a pas de thème chargé (tests).</summary>
    public static Brush Accent() => Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.Transparent;

    private static byte Dim(byte channel) => (byte)Math.Round(channel * DimFactor);

    private static Color ParseHex(string hex) => Color.FromRgb(
        Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
