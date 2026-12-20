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
    public static string EditorMenu => Resources.GetString(nameof(EditorMenu))!;
    public static string EditorTitle => Resources.GetString(nameof(EditorTitle))!;
    public static string EditorIntro => Resources.GetString(nameof(EditorIntro))!;
    public static string EditorSplit => Resources.GetString(nameof(EditorSplit))!;
    public static string EditorSplitValue => Resources.GetString(nameof(EditorSplitValue))!;
    public static string EditorApply => Resources.GetString(nameof(EditorApply))!;
    public static string EditorApplyRemember => Resources.GetString(nameof(EditorApplyRemember))!;
    public static string EditorClose => Resources.GetString(nameof(EditorClose))!;
    public static string EditorApplied => Resources.GetString(nameof(EditorApplied))!;
    public static string EditorNoScreen => Resources.GetString(nameof(EditorNoScreen))!;
    public static string ModuleRundown => Resources.GetString(nameof(ModuleRundown))!;
    public static string ModuleCartWall => Resources.GetString(nameof(ModuleCartWall))!;
    public static string ModuleCartridges => Resources.GetString(nameof(ModuleCartridges))!;
    public static string ModuleLibrary => Resources.GetString(nameof(ModuleLibrary))!;
    public static string MonitorFormat => Resources.GetString(nameof(MonitorFormat))!;
    public static string MonitorPrimary => Resources.GetString(nameof(MonitorPrimary))!;
    public static string OpenAtStartup => Resources.GetString(nameof(OpenAtStartup))!;
}
