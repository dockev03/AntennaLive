using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace AntennaLive.App;

internal static class StudioStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AntennaLive";
    private static string SupervisorPath => Path.Combine(AppContext.BaseDirectory, "AntennaLive.Supervisor.exe");
    private static string Command => $"\"{SupervisorPath}\"";

    internal static void LaunchSupervisor()
    {
        using var process = Process.Start(new ProcessStartInfo(SupervisorPath))
            ?? throw new InvalidOperationException("Supervisor process missing.");
    }

    internal static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            if (!File.Exists(SupervisorPath))
                throw new FileNotFoundException();
            key.SetValue(ValueName, Command);
        }
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
