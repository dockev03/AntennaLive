using System.Resources;

namespace AntennaLive.App;

public static class SettingsText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.SettingsText", typeof(SettingsText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string WindowTitle => Resources.GetString(nameof(WindowTitle))!;
    public static string Sound => Resources.GetString(nameof(Sound))!;
    public static string Routing => Resources.GetString(nameof(Routing))!;
    public static string Safety => Resources.GetString(nameof(Safety))!;
    public static string Links => Resources.GetString(nameof(Links))!;
    public static string Display => Resources.GetString(nameof(Display))!;
    public static string Access => Resources.GetString(nameof(Access))!;
    public static string Maintenance => Resources.GetString(nameof(Maintenance))!;
    public static string Supervision => Resources.GetString(nameof(Supervision))!;
    public static string Console => Resources.GetString(nameof(Console))!;
    public static string ManualDeck => Resources.GetString(nameof(ManualDeck))!;
    public static string TitleWarning => Resources.GetString(nameof(TitleWarning))!;
    public static string WarningHelp => Resources.GetString(nameof(WarningHelp))!;
}
