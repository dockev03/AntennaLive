using System.Resources;

namespace AntennaLive.App;

public static class SilenceText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.SilenceText", typeof(SilenceText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Label => Resources.GetString(nameof(Label))!;
    public static string Enable => Resources.GetString(nameof(Enable))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Threshold => Resources.GetString(nameof(Threshold))!;
    public static string Duration => Resources.GetString(nameof(Duration))!;
    public static string Pair => Resources.GetString(nameof(Pair))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string InvalidStored => Resources.GetString(nameof(InvalidStored))!;
    public static string Off => Resources.GetString(nameof(Off))!;
    public static string OffDetail => Resources.GetString(nameof(OffDetail))!;
    public static string Unavailable => Resources.GetString(nameof(Unavailable))!;
    public static string UnavailableDetail => Resources.GetString(nameof(UnavailableDetail))!;
    public static string Waiting => Resources.GetString(nameof(Waiting))!;
    public static string WaitingDetail => Resources.GetString(nameof(WaitingDetail))!;
    public static string Monitoring => Resources.GetString(nameof(Monitoring))!;
    public static string MonitoringDetail => Resources.GetString(nameof(MonitoringDetail))!;
    public static string Detected => Resources.GetString(nameof(Detected))!;
    public static string DetectedDetail => Resources.GetString(nameof(DetectedDetail))!;
}
