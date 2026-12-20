using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes du limiteur de sortie (AUD-13) et de la latence (AUD-15).</summary>
public static class LimiterText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.LimiterText", typeof(LimiterText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Enable => Resources.GetString(nameof(Enable))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Ceiling => Resources.GetString(nameof(Ceiling))!;
    public static string Release => Resources.GetString(nameof(Release))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string InvalidStored => Resources.GetString(nameof(InvalidStored))!;
    public static string LatencyTitle => Resources.GetString(nameof(LatencyTitle))!;
    public static string LatencyOffline => Resources.GetString(nameof(LatencyOffline))!;
    public static string LatencyProgram => Resources.GetString(nameof(LatencyProgram))!;
    public static string LatencyHeadphones => Resources.GetString(nameof(LatencyHeadphones))!;
    public static string LatencyValue => Resources.GetString(nameof(LatencyValue))!;
    public static string LatencyUnknown => Resources.GetString(nameof(LatencyUnknown))!;
    public static string Badge => Resources.GetString(nameof(Badge))!;
    public static string BadgeHelp => Resources.GetString(nameof(BadgeHelp))!;
}
