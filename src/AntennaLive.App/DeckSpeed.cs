using System.Globalization;

namespace AntennaLive.App;

/// <summary>Varispeed (AUD-16) : passage entre la vitesse du lecteur et le curseur en pour cent.</summary>
internal static class DeckSpeed
{
    public static double Percent(double speed) => Math.Round((speed - 1) * 100, 1);

    public static double Speed(double percent) => 1 + Math.Round(percent, 1) / 100;

    /// <summary>« +2,4 % », « -8,0 % », « 0,0 % » selon la langue de l'interface.</summary>
    public static string Format(double speed) =>
        string.Format(SpeedText.Value, Percent(speed).ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture));
}
