using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes de la normalisation (MED-10), des cues proposés et de la boucle d'intro (MED-09).</summary>
public static class LoudnessText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.LoudnessText", typeof(LoudnessText).Assembly);

    public static string IntroLoop => Resources.GetString(nameof(IntroLoop))!;
    public static string IntroLoopTip => Resources.GetString(nameof(IntroLoopTip))!;
    public static string IntroLoopMic => Resources.GetString(nameof(IntroLoopMic))!;
    public static string MarkersIntroLoop => Resources.GetString(nameof(MarkersIntroLoop))!;
    public static string MarkersIntroLoopNeedsIntro => Resources.GetString(nameof(MarkersIntroLoopNeedsIntro))!;
    public static string MarkersAnalysis => Resources.GetString(nameof(MarkersAnalysis))!;
    public static string NotMeasured => Resources.GetString(nameof(NotMeasured))!;
    public static string NoCue => Resources.GetString(nameof(NoCue))!;
    public static string LufsValue => Resources.GetString(nameof(LufsValue))!;
    public static string Settings => Resources.GetString(nameof(Settings))!;
    public static string SettingsTip => Resources.GetString(nameof(SettingsTip))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Enabled => Resources.GetString(nameof(Enabled))!;
    public static string Target => Resources.GetString(nameof(Target))!;
    public static string MaxBoost => Resources.GetString(nameof(MaxBoost))!;
    public static string Silence => Resources.GetString(nameof(Silence))!;
    public static string Hint => Resources.GetString(nameof(Hint))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
}
