namespace AntennaLive.Core;

/// <summary>Gain réglable d'une case du cart wall (CW-11), en dB, appliqué à la lecture après la normalisation (MED-10).</summary>
public static class CartButtonGain
{
    public const double Min = -24;
    public const double Max = 6;
    public const double Default = 0;

    /// <summary>Valeurs proposées par le menu de la case.</summary>
    public static IReadOnlyList<double> Presets { get; } = [-12, -6, -3, 0, 3, 6];

    public static bool IsValid(double gainDb) => double.IsFinite(gainDb) && gainDb is >= Min and <= Max;

    /// <summary>Facteur linéaire appliqué aux échantillons par le décodeur ; 1 pour 0 dB.</summary>
    public static float Linear(double gainDb) => gainDb == 0 ? 1f : (float)Math.Pow(10, gainDb / 20);
}

/// <summary>Une couleur de la palette des cases : <see cref="Name"/> sert de clé de libellé, <see cref="Hex"/> est stockée.</summary>
public sealed record CartColor(string Name, string Hex);

/// <summary>Palette fixe des couleurs de case (CW-11). Sans couleur choisie, la case garde celle de la catégorie du titre.</summary>
public static class CartPalette
{
    public static IReadOnlyList<CartColor> All { get; } =
    [
        new("Red", "#E5484D"),
        new("Orange", "#F5A524"),
        new("Yellow", "#F2D14B"),
        new("Green", "#3DD68C"),
        new("Teal", "#2BC4C4"),
        new("Blue", "#4C9AFF"),
        new("Violet", "#A78BFA"),
        new("Pink", "#F472B6")
    ];

    /// <summary>Faux pour une valeur hors palette ; <c>null</c> (couleur de la catégorie) est toujours valide.</summary>
    public static bool IsValid(string? hex) => hex is null || Find(hex) is not null;

    /// <summary>Forme stockée (celle de la palette, en majuscules) ou <c>null</c> pour la couleur de la catégorie.</summary>
    public static string? Normalize(string? hex) => hex is null ? null
        : Find(hex)?.Hex ?? throw new ArgumentOutOfRangeException(nameof(hex), "Color outside the palette.");

    private static CartColor? Find(string hex) =>
        All.FirstOrDefault(color => string.Equals(color.Hex, hex, StringComparison.OrdinalIgnoreCase));
}
