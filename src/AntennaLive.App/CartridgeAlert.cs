using System.Text.Json.Serialization;

namespace AntennaLive.App;

/// <summary>Réglage local des alertes de fin du cartoucheur (CAR-05) : seuils orange et rouge, clignotement du rouge.</summary>
internal readonly record struct CartridgeAlertSettings(int OrangeSeconds, int RedSeconds, bool Blink)
{
    public static CartridgeAlertSettings Default { get; } = new(10, 3, true);

    [JsonIgnore]
    public RundownAlertThresholds Thresholds => new(OrangeSeconds, RedSeconds);

    [JsonIgnore]
    public bool IsValid => Thresholds.IsValid;
}

internal static class CartridgeAlert
{
    /// <summary>
    /// Niveau d'alerte d'une cartouche : seulement en lecture, le rouge est prioritaire. Un fichier dont la durée ne dépasse pas
    /// le seuil orange n'alerte jamais : il serait orange dès son départ et l'alerte ne dirait rien.
    /// </summary>
    public static RundownAlertLevel Level(CartridgeState state, TimeSpan duration, RundownAlertThresholds thresholds) =>
        state.IsOnAir && duration > TimeSpan.FromSeconds(thresholds.OrangeSeconds)
            ? thresholds.Level(state.Remaining, true)
            : RundownAlertLevel.None;

    /// <summary>Restant en secondes entières arrondies au supérieur (« 0:12 »), pour le libellé « FIN DANS 0:12 ».</summary>
    public static string FormatWhole(TimeSpan remaining)
    {
        long seconds = (long)Math.Ceiling(Math.Max(0, remaining.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:D2}";
    }
}
