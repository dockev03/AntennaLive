using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AntennaLive.App;

internal enum WindowsPowerMode { Efficiency, Balanced, Performance }

internal sealed record WindowsAudioSnapshot(string? Scheme, WindowsPowerMode? AcMode, WindowsPowerMode? DcMode,
    bool? UsbAc, bool? UsbDc, ProcessPriorityClass? Priority);

internal static class WindowsAudioDiagnostics
{
    private static readonly Guid UsbSubgroup = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid UsbSuspend = new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
    private static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    internal static Task<WindowsAudioSnapshot> ReadAsync(CancellationToken token) => Task.Run(Read, token);

    private static WindowsAudioSnapshot Read()
    {
        Guid? scheme = ReadScheme();
        return new(scheme is { } id ? ReadName(id) : null, ReadMode(true), ReadMode(false),
            scheme is { } ac ? ReadUsb(ac, true) : null,
            scheme is { } dc ? ReadUsb(dc, false) : null, ReadPriority());
    }

    private static Guid? ReadScheme()
    {
        if (PowerGetActiveScheme(0, out nint pointer) != 0)
            return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    private static string ReadName(Guid scheme)
    {
        uint length = 0;
        uint result = PowerReadFriendlyName(0, in scheme, 0, 0, null, ref length);
        if (result is not (0 or 234) || length is 0 or > 4096)
            return scheme.ToString();

        var bytes = new byte[length];
        return PowerReadFriendlyName(0, in scheme, 0, 0, bytes, ref length) == 0
            ? Encoding.Unicode.GetString(bytes, 0, (int)length).TrimEnd('\0')
            : scheme.ToString();
    }

    private static WindowsPowerMode? ReadMode(bool ac)
    {
        try
        {
            uint result = ac ? PowerGetUserConfiguredACPowerMode(out Guid value)
                : PowerGetUserConfiguredDCPowerMode(out value);
            return DecodeMode(result, value);
        }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static WindowsPowerMode? DecodeMode(uint result, Guid value) => result != 0 ? null
        : value == Guid.Empty ? WindowsPowerMode.Balanced
        : value == Efficiency ? WindowsPowerMode.Efficiency
        : value == Performance ? WindowsPowerMode.Performance : null;

    private static bool? ReadUsb(Guid scheme, bool ac)
    {
        uint result = ac ? PowerReadACValueIndex(0, in scheme, in UsbSubgroup, in UsbSuspend, out uint value)
            : PowerReadDCValueIndex(0, in scheme, in UsbSubgroup, in UsbSuspend, out value);
        return DecodeUsb(result, value);
    }

    internal static bool? DecodeUsb(uint result, uint value) => result != 0 ? null
        : value switch { 0 => false, 1 => true, _ => null };

    private static ProcessPriorityClass? ReadPriority()
    {
        using var process = Process.GetCurrentProcess();
        try { return process.PriorityClass; }
        catch (Win32Exception) { return null; }
    }

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetActiveScheme(nint root, out nint scheme);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint LocalFree(nint memory);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadFriendlyName(nint root, in Guid scheme, nint subgroup, nint setting,
        [Out] byte[]? buffer, ref uint length);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerReadDCValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetUserConfiguredACPowerMode(out Guid mode);

    [DllImport("powrprof.dll", ExactSpelling = true)]
    private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid mode);
}
