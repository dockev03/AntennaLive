using System.Resources;

namespace AntennaLive.App;

public static class LayoutText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.LayoutText", typeof(LayoutText).Assembly);

    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string SavedPartial => Resources.GetString(nameof(SavedPartial))!;
    public static string ScreenMissing => Resources.GetString(nameof(ScreenMissing))!;
    public static string ScreenBack => Resources.GetString(nameof(ScreenBack))!;
    public static string Menu => Resources.GetString(nameof(Menu))!;
    public static string EnterFullscreen => Resources.GetString(nameof(EnterFullscreen))!;
    public static string ExitFullscreen => Resources.GetString(nameof(ExitFullscreen))!;
    public static string Replace => Resources.GetString(nameof(Replace))!;
    public static string Remember => Resources.GetString(nameof(Remember))!;
    public static string ShowSettings => Resources.GetString(nameof(ShowSettings))!;
    public static string HideSettings => Resources.GetString(nameof(HideSettings))!;
    public static string QuitApp => Resources.GetString(nameof(QuitApp))!;
    public static string ConfirmQuit => Resources.GetString(nameof(ConfirmQuit))!;
    public static string ConfirmQuitTitle => Resources.GetString(nameof(ConfirmQuitTitle))!;
}
