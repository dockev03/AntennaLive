using System.Globalization;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Saisie de l'enchaînement calé (AUD-18) : pourcentages, virgule ou point décimal.</summary>
internal static class BeatMixEntry
{
    public static string Percent(double fraction) => (fraction * 100).ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Valeur entière affichée (fréquence de coupure, nombre de temps).</summary>
    public static string Number(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>
    /// Écart en % au dixième, retour en % par seconde au dixième, coupure des basses en Hz entiers, bascule en temps
    /// entiers ; nul si illisible ou hors plage.
    /// </summary>
    public static BeatMixSettings? Parse(bool enabled, string tolerance, string returnRate, bool bassSwap = true,
        string cutoff = "200", string swapBeats = "1")
    {
        if (!TryPercent(tolerance, out double gap) || !TryPercent(returnRate, out double rate) ||
            !TryNumber(cutoff, out double hertz) || !TryNumber(swapBeats, out double beats) || beats != Math.Floor(beats))
            return null;
        try
        {
            return new BeatMixSettings(enabled, gap, rate, bassSwap, Math.Round(hertz), (int)Math.Clamp(beats, -1, 99));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value);

    private static bool TryPercent(string text, out double fraction)
    {
        fraction = 0;
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double percent) ||
            !double.IsFinite(percent))
            return false;
        fraction = Math.Round(percent, 1) / 100;
        return true;
    }
}
