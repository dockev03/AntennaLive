using System.Resources;

namespace AntennaLive.App;

public static class AppearanceText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AppearanceText", typeof(AppearanceText).Assembly);

    public static string Menu => Resources.GetString(nameof(Menu))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Intro => Resources.GetString(nameof(Intro))!;
    public static string Theme => Resources.GetString(nameof(Theme))!;
    public static string Dark => Resources.GetString(nameof(Dark))!;
    public static string HighContrast => Resources.GetString(nameof(HighContrast))!;
    public static string HighContrastHelp => Resources.GetString(nameof(HighContrastHelp))!;
    public static string Language => Resources.GetString(nameof(Language))!;
    public static string French => Resources.GetString(nameof(French))!;
    public static string English => Resources.GetString(nameof(English))!;
    public static string Simplified => Resources.GetString(nameof(Simplified))!;
    public static string SimplifiedHelp => Resources.GetString(nameof(SimplifiedHelp))!;
    public static string Light => Resources.GetString(nameof(Light))!;
    public static string FontSize => Resources.GetString(nameof(FontSize))!;
    public static string Percent => Resources.GetString(nameof(Percent))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
}
