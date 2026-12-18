using System.Resources;

namespace AntennaLive.App;

public static class MaintenanceText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.MaintenanceText", typeof(MaintenanceText).Assembly);

    internal static string Get(string key) => Resources.GetString(key)!;

    public static string StartWithWindows => Get(nameof(StartWithWindows));
    public static string BackUp => Get(nameof(BackUp));
    public static string Restore => Get(nameof(Restore));
    public static string RestoreRolledBack => Get(nameof(RestoreRolledBack));
}
