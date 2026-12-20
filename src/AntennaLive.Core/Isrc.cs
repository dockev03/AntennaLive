namespace AntennaLive.Core;

/// <summary>Code ISRC (MED-22) : 12 caractères, pays (2 lettres), producteur (3), année (2 chiffres), numéro (5 chiffres).</summary>
public static class Isrc
{
    /// <summary>Forme canonique sans tirets, en majuscules, ou <c>null</c> si le texte n'est pas un ISRC.</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var compact = new string(text.Where(c => c is not ('-' or ' ')).ToArray()).ToUpperInvariant();
        if (compact.StartsWith("ISRC", StringComparison.Ordinal))
            compact = compact[4..].TrimStart(':');
        return IsValid(compact) ? compact : null;
    }

    public static bool IsValid(string compact) =>
        compact.Length == 12 &&
        compact[..2].All(c => c is >= 'A' and <= 'Z') &&
        compact[2..5].All(c => c is (>= 'A' and <= 'Z') or (>= '0' and <= '9')) &&
        compact[5..].All(c => c is >= '0' and <= '9');

    /// <summary>Forme lisible <c>CC-XXX-YY-NNNNN</c> d'un ISRC normalisé.</summary>
    public static string Format(string compact) =>
        $"{compact[..2]}-{compact[2..5]}-{compact[5..7]}-{compact[7..]}";
}
