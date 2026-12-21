using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes du traitement par catégorie (AUD-14) et de l'atténuation par jingle (CW-13).</summary>
public static class ProcessingText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.ProcessingText", typeof(ProcessingText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Settings => Resources.GetString(nameof(Settings))!;
    public static string SettingsTip => Resources.GetString(nameof(SettingsTip))!;
    public static string Enabled => Resources.GetString(nameof(Enabled))!;
    public static string Profile => Resources.GetString(nameof(Profile))!;
    public static string HighPass => Resources.GetString(nameof(HighPass))!;
    public static string Presence => Resources.GetString(nameof(Presence))!;
    public static string PresenceFrequency => Resources.GetString(nameof(PresenceFrequency))!;
    public static string Threshold => Resources.GetString(nameof(Threshold))!;
    public static string Ratio => Resources.GetString(nameof(Ratio))!;
    public static string Attack => Resources.GetString(nameof(Attack))!;
    public static string Release => Resources.GetString(nameof(Release))!;
    public static string ResetProfile => Resources.GetString(nameof(ResetProfile))!;
    public static string Hint => Resources.GetString(nameof(Hint))!;
    public static string DuckTitle => Resources.GetString(nameof(DuckTitle))!;
    public static string DuckDepth => Resources.GetString(nameof(DuckDepth))!;
    public static string DuckHint => Resources.GetString(nameof(DuckHint))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string CategoryProfile => Resources.GetString(nameof(CategoryProfile))!;
    public static string CategoryProfileHelp => Resources.GetString(nameof(CategoryProfileHelp))!;
    public static string Inherit => Resources.GetString(nameof(Inherit))!;
    public static string ProfileNone => Resources.GetString(nameof(ProfileNone))!;
    public static string ProfileVoice => Resources.GetString(nameof(ProfileVoice))!;
    public static string ProfileMusic => Resources.GetString(nameof(ProfileMusic))!;
    public static string ProfileAdvert => Resources.GetString(nameof(ProfileAdvert))!;
}
