using System.Windows;
using System.Windows.Media;

namespace AntennaLive.App;

/// <summary>
/// Applique la charte au thème unique (PER-03, PER-04). Seul l'accent est personnalisable : les couleurs d'état (voyants,
/// alertes, ON AIR) gardent leur sens quelle que soit la station. À appeler avant la création des fenêtres.
/// </summary>
public static class ThemeApplier
{
    /// <summary>Part de l'accent conservée pour sa version sombre (case cochée, progression de la ligne en cours).</summary>
    internal const double DimFactor = 0.6;

    public static void Apply(ResourceDictionary resources, StationIdentity station)
    {
        if (station.AccentHex is not { } hex)
            return;
        var accent = ParseHex(hex);
        resources["AccentBrush"] = Freeze(new SolidColorBrush(accent));
        resources["AccentDimBrush"] = Freeze(new SolidColorBrush(Color.FromRgb(Dim(accent.R), Dim(accent.G), Dim(accent.B))));
    }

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
