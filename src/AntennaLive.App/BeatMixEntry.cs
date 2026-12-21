using System.Globalization;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Saisie de l'enchaînement calé (AUD-18) : pourcentages, virgule ou point décimal.</summary>
internal static class BeatMixEntry
{
    public static string Percent(double fraction) => (fraction * 100).ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>Écart en % au dixième, retour en % par seconde au dixième ; nul si illisible ou hors plage.</summary>
    public static BeatMixSettings? Parse(bool enabled, string tolerance, string returnRate)
    {
        if (!TryPercent(tolerance, out double gap) || !TryPercent(returnRate, out double rate))
            return null;
        try
        {
            return new BeatMixSettings(enabled, gap, rate);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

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
