using System.Resources;

namespace AntennaLive.App;

public static class ShortcutText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.ShortcutText", typeof(ShortcutText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Intro => Resources.GetString(nameof(Intro))!;
    public static string Change => Resources.GetString(nameof(Change))!;
    public static string Clear => Resources.GetString(nameof(Clear))!;
    public static string Reset => Resources.GetString(nameof(Reset))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string None => Resources.GetString(nameof(None))!;
    public static string Waiting => Resources.GetString(nameof(Waiting))!;
    public static string Reserved => Resources.GetString(nameof(Reserved))!;
    public static string Conflict => Resources.GetString(nameof(Conflict))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string PanicHint => Resources.GetString(nameof(PanicHint))!;
    public static string ButtonHint => Resources.GetString(nameof(ButtonHint))!;
    public static string GroupRundown => Resources.GetString(nameof(GroupRundown))!;
    public static string GroupPanic => Resources.GetString(nameof(GroupPanic))!;
    public static string GroupCartWall => Resources.GetString(nameof(GroupCartWall))!;
    public static string GroupCartWallButtons => Resources.GetString(nameof(GroupCartWallButtons))!;
    public static string GroupCartridges => Resources.GetString(nameof(GroupCartridges))!;
    public static string GroupPortal => Resources.GetString(nameof(GroupPortal))!;
    public static string PortalMarker => Resources.GetString(nameof(PortalMarker))!;
    public static string RundownStart => Resources.GetString(nameof(RundownStart))!;
    public static string RundownStop => Resources.GetString(nameof(RundownStop))!;
    public static string Panic => Resources.GetString(nameof(Panic))!;
    public static string CartWallStopAll => Resources.GetString(nameof(CartWallStopAll))!;
    public static string CartWallLaneStop => Resources.GetString(nameof(CartWallLaneStop))!;
    public static string CartWallButton => Resources.GetString(nameof(CartWallButton))!;
    public static string CartridgePlay => Resources.GetString(nameof(CartridgePlay))!;
    public static string CartridgeEject => Resources.GetString(nameof(CartridgeEject))!;
}
