using System.Resources;

namespace AntennaLive.X32Simulator;

internal static class SimulatorText
{
    private static readonly ResourceManager Resources =
        new("AntennaLive.X32Simulator.SimulatorText", typeof(SimulatorText).Assembly);

    public static string Listening => Resources.GetString(nameof(Listening))!;
    public static string Exposed => Resources.GetString(nameof(Exposed))!;
    public static string Usage => Resources.GetString(nameof(Usage))!;
    public static string BindError => Resources.GetString(nameof(BindError))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Outage => Resources.GetString(nameof(Outage))!;
    public static string Restored => Resources.GetString(nameof(Restored))!;
    public static string State => Resources.GetString(nameof(State))!;
    public static string Online => Resources.GetString(nameof(Online))!;
    public static string Offline => Resources.GetString(nameof(Offline))!;
    public static string Linked => Resources.GetString(nameof(Linked))!;
    public static string Unlinked => Resources.GetString(nameof(Unlinked))!;
    public static string Channel => Resources.GetString(nameof(Channel))!;
}
