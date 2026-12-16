using System.Runtime.InteropServices;

namespace AntennaLive.App;

/// <summary>Écrans et placement de fenêtres par l'API Windows (P/Invoke écrit à la main, aucun paquet). Hors thread audio.</summary>
internal sealed class Win32MonitorProvider : IMonitorProvider
{
    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var found = new List<MonitorInfo>();
        bool Visit(IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data)
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (GetMonitorInfo(monitor, ref info))
                found.Add(new MonitorInfo(StableId(info.Device), ToPixels(info.Monitor), ToPixels(info.Work),
                    (info.Flags & MonitorInfoPrimary) != 0));
            return true;
        }
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Visit, IntPtr.Zero);
        return found;
    }

    /// <summary>Chemin d'interface du moniteur (stable au rebranchement) ; à défaut, le nom d'écran Windows.</summary>
    private static string StableId(string device)
    {
        var display = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        return EnumDisplayDevices(device, 0, ref display, EddGetDeviceInterfaceName) && display.Id.Length > 0
            ? display.Id : device;
    }

    private static PixelRect ToPixels(Rect rect) => new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

    internal static PixelRect? GetWindowBounds(IntPtr window) =>
        GetWindowRect(window, out var rect) ? ToPixels(rect) : null;

    /// <summary>
    /// Pose la fenêtre en pixels physiques. Deux appels : le premier la déplace sur l'écran cible (Windows peut alors
    /// changer le DPI et proposer une autre taille), le second impose la taille voulue.
    /// </summary>
    internal static void Place(IntPtr window, PixelRect bounds)
    {
        const uint flags = SwpNoZOrder | SwpNoActivate;
        SetWindowPos(window, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
        SetWindowPos(window, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
    }

    private const uint MonitorInfoPrimary = 1;
    private const uint EddGetDeviceInterfaceName = 1;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice display, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
