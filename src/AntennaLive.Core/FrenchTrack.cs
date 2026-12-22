namespace AntennaLive.Core;

/// <summary>Titre francophone (STA-02) : porte l'étiquette <see cref="Tag"/>.</summary>
public static class FrenchTrack
{
    public const string Tag = "FR";

    private static readonly char[] Separators = ['/', ';', ',', '\0'];

    /// <summary>
    /// Valeurs d'une trame ID3 <c>TLAN</c> : codes ISO 639 (<c>fre</c>, <c>fra</c>, <c>fr</c>) ou nom en toutes
    /// lettres. Une seule langue française parmi plusieurs suffit.
    /// </summary>
    public static bool IsFrenchLanguage(IEnumerable<string?>? values) =>
        values is not null && values
            .SelectMany(value => (value ?? "").Split(Separators, StringSplitOptions.TrimEntries))
            .Any(code => code.ToUpperInvariant() is "FRE" or "FRA" or "FR" or "FRENCH" or "FRANÇAIS" or "FRANCAIS");
}
