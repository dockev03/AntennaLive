using System.Text.Json.Serialization;

namespace AntennaLive.App;

internal enum RundownAlertLevel { None, Orange, Red }

/// <summary>Seuils de fin de titre (ADR-17), partagés par le conducteur et le cartoucheur (ADR-21).</summary>
internal readonly record struct RundownAlertThresholds(int OrangeSeconds, int RedSeconds)
{
    [JsonIgnore]
    public bool IsValid => OrangeSeconds > RedSeconds && RedSeconds > 0;

    public RundownAlertLevel Level(TimeSpan remaining, bool playing) => !playing ? RundownAlertLevel.None :
        remaining <= TimeSpan.FromSeconds(RedSeconds) ? RundownAlertLevel.Red :
        remaining <= TimeSpan.FromSeconds(OrangeSeconds) ? RundownAlertLevel.Orange : RundownAlertLevel.None;
}
