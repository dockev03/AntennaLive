using System.Resources;

namespace AntennaLive.App;

public static class DiagnosticsText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.DiagnosticsText", typeof(DiagnosticsText).Assembly);

    internal static string Get(string key) => Resources.GetString(key) ?? Unavailable;

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string OutputTitle => Resources.GetString(nameof(OutputTitle))!;
    public static string Source => Resources.GetString(nameof(Source))!;
    public static string Left => Resources.GetString(nameof(Left))!;
    public static string Right => Resources.GetString(nameof(Right))!;
    public static string Pair => Resources.GetString(nameof(Pair))!;
    public static string Confirm => Resources.GetString(nameof(Confirm))!;
    public static string Blocked => Resources.GetString(nameof(Blocked))!;
    public static string Sent => Resources.GetString(nameof(Sent))!;
    public static string Stopped => Resources.GetString(nameof(Stopped))!;
    public static string WindowsTitle => Resources.GetString(nameof(WindowsTitle))!;
    public static string Unavailable => Resources.GetString(nameof(Unavailable))!;
    public static string Loading => Resources.GetString(nameof(Loading))!;
    public static string Scheme => Resources.GetString(nameof(Scheme))!;
    public static string PowerAc => Resources.GetString(nameof(PowerAc))!;
    public static string PowerDc => Resources.GetString(nameof(PowerDc))!;
    public static string UsbAc => Resources.GetString(nameof(UsbAc))!;
    public static string UsbDc => Resources.GetString(nameof(UsbDc))!;
    public static string Priority => Resources.GetString(nameof(Priority))!;
    public static string Mmcss => Resources.GetString(nameof(Mmcss))!;
    public static string Enabled => Resources.GetString(nameof(Enabled))!;
    public static string Disabled => Resources.GetString(nameof(Disabled))!;
    public static string Export => Resources.GetString(nameof(Export))!;
    public static string ZipFilter => Resources.GetString(nameof(ZipFilter))!;
    public static string Exporting => Resources.GetString(nameof(Exporting))!;
    public static string Exported => Resources.GetString(nameof(Exported))!;
    public static string ExportError => Resources.GetString(nameof(ExportError))!;
}
