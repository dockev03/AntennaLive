using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using AntennaLive.Remote;

namespace AntennaLive.App;

/// <summary>Traduit les états du studio en composants de santé (INS-14, ADR-83).</summary>
internal static class HealthProbe
{
    public static HealthState Read(OutputMode mode, bool fallback, X32Status x32, AzuraCastStatus azuraCast) =>
        new(Audio(mode, fallback), X32(x32), AzuraCast(azuraCast));

    private static HealthComponent Audio(OutputMode mode, bool fallback) => mode switch
    {
        OutputMode.XUsb => new(HealthStatus.Ok, "xusb"),
        OutputMode.Mix when fallback => new(HealthStatus.Degraded, "fallback"),
        OutputMode.Mix => new(HealthStatus.Ok, "mix"),
        _ => new(HealthStatus.Down, "offline")
    };

    private static HealthComponent X32(X32Status status) => status switch
    {
        X32Status.Disabled => new(HealthStatus.Disabled, "disabled"),
        X32Status.Connected => new(HealthStatus.Ok, "connected"),
        X32Status.Searching => new(HealthStatus.Down, "searching"),
        _ => new(HealthStatus.Down, "offline")
    };

    private static HealthComponent AzuraCast(AzuraCastStatus status) => status switch
    {
        AzuraCastStatus.Disabled => new(HealthStatus.Disabled, "disabled"),
        AzuraCastStatus.Online => new(HealthStatus.Ok, "online"),
        AzuraCastStatus.NotConfigured => new(HealthStatus.Down, "notConfigured"),
        AzuraCastStatus.InvalidSettings => new(HealthStatus.Down, "invalidSettings"),
        AzuraCastStatus.Connecting => new(HealthStatus.Down, "connecting"),
        AzuraCastStatus.Degraded => new(HealthStatus.Down, "degraded"),
        AzuraCastStatus.Unauthorized => new(HealthStatus.Down, "unauthorized"),
        _ => new(HealthStatus.Down, "stationNotFound")
    };
}
