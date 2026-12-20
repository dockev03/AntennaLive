using System.Globalization;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Saisie du limiteur (AUD-13) et texte de la latence (AUD-15), dans la langue de l'interface.</summary>
internal static class LimiterEntry
{
    public static string Format(double ceilingDb) => ceilingDb.ToString("0.#", CultureInfo.CurrentCulture);

    /// <summary>
    /// Virgule ou point décimal, comme la normalisation (MED-10). Plafond arrondi au dixième de dB ; nul si une valeur est
    /// illisible ou hors plage.
    /// </summary>
    public static LimiterSettings? Parse(bool enabled, string ceiling, string release) =>
        double.TryParse(ceiling.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double db) &&
        int.TryParse(release.Trim(), NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture,
            out int ms) &&
        new LimiterSettings(enabled, Math.Round(db, 1), ms) is { IsValid: true } parsed ? parsed : null;

    public static string Describe(OutputLatency latency) => latency.Total is { } total
        ? string.Format(CultureInfo.CurrentCulture, LimiterText.LatencyValue,
            total.TotalMilliseconds, latency.Device!.Value.TotalMilliseconds, latency.Limiter.TotalMilliseconds)
        : string.Format(CultureInfo.CurrentCulture, LimiterText.LatencyUnknown, latency.Limiter.TotalMilliseconds);
}
