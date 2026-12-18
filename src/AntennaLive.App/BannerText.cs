using System.Resources;

namespace AntennaLive.App;

public static class BannerText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.BannerText", typeof(BannerText).Assembly);

    public static string Mode => Resources.GetString(nameof(Mode))!;
    public static string Degraded => Resources.GetString(nameof(Degraded))!;
    public static string DegradedHelp => Resources.GetString(nameof(DegradedHelp))!;
    public static string AudioLabel => Resources.GetString(nameof(AudioLabel))!;
    public static string AudioXUsb => Resources.GetString(nameof(AudioXUsb))!;
    public static string AudioXUsbDetail => Resources.GetString(nameof(AudioXUsbDetail))!;
    public static string AudioMix => Resources.GetString(nameof(AudioMix))!;
    public static string AudioMixDetail => Resources.GetString(nameof(AudioMixDetail))!;
    public static string AudioStopped => Resources.GetString(nameof(AudioStopped))!;
    public static string AudioStoppedDetail => Resources.GetString(nameof(AudioStoppedDetail))!;
    public static string X32Label => Resources.GetString(nameof(X32Label))!;
    public static string X32Connected => Resources.GetString(nameof(X32Connected))!;
    public static string X32Searching => Resources.GetString(nameof(X32Searching))!;
    public static string X32Offline => Resources.GetString(nameof(X32Offline))!;
    public static string X32Disabled => Resources.GetString(nameof(X32Disabled))!;
    public static string AzuraCastLabel => Resources.GetString(nameof(AzuraCastLabel))!;
    public static string OnAirDeskLabel => Resources.GetString(nameof(OnAirDeskLabel))!;
    public static string Lights => Resources.GetString(nameof(Lights))!;
    public static string Tools => Resources.GetString(nameof(Tools))!;
    public static string ErrorMarker => Resources.GetString(nameof(ErrorMarker))!;
    public static string FixedHard => Resources.GetString(nameof(FixedHard))!;
    public static string FixedSoft => Resources.GetString(nameof(FixedSoft))!;
    public static string FixedLate => Resources.GetString(nameof(FixedLate))!;
    public static string FixedWaiting => Resources.GetString(nameof(FixedWaiting))!;
    public static string FixedOver => Resources.GetString(nameof(FixedOver))!;
    public static string FixedShort => Resources.GetString(nameof(FixedShort))!;
    public static string FixedOnTime => Resources.GetString(nameof(FixedOnTime))!;
    public static string FixedUnreadable => Resources.GetString(nameof(FixedUnreadable))!;
    public static string FixedCountdown => Resources.GetString(nameof(FixedCountdown))!;
    public static string RundownDrift => Resources.GetString(nameof(RundownDrift))!;
    public static string RundownDriftPending => Resources.GetString(nameof(RundownDriftPending))!;
    public static string RundownDriftAhead => Resources.GetString(nameof(RundownDriftAhead))!;
    public static string RundownDriftLate => Resources.GetString(nameof(RundownDriftLate))!;
}
