using System.Resources;

namespace AntennaLive.App;

public static class CartWallText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.CartWallText", typeof(CartWallText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string LaneOutput => Resources.GetString(nameof(LaneOutput))!;
    public static string LaneMix => Resources.GetString(nameof(LaneMix))!;
    public static string LaneAndGroupBadge => Resources.GetString(nameof(LaneAndGroupBadge))!;
    public static string LaneMenu => Resources.GetString(nameof(LaneMenu))!;
    public static string LaneItem => Resources.GetString(nameof(LaneItem))!;
    public static string GroupMenu => Resources.GetString(nameof(GroupMenu))!;
    public static string GroupNone => Resources.GetString(nameof(GroupNone))!;
    public static string GroupItem => Resources.GetString(nameof(GroupItem))!;
    public static string StopLane => Resources.GetString(nameof(StopLane))!;
    public static string CartWall => Resources.GetString(nameof(CartWall))!;
    public static string PageLabel => Resources.GetString(nameof(PageLabel))!;
    public static string DefaultPageName => Resources.GetString(nameof(DefaultPageName))!;
    public static string Stop => Resources.GetString(nameof(Stop))!;
    public static string Ready => Resources.GetString(nameof(Ready))!;
    public static string Playing => Resources.GetString(nameof(Playing))!;
    public static string EmptyHint => Resources.GetString(nameof(EmptyHint))!;
    public static string Offline => Resources.GetString(nameof(Offline))!;
    public static string PagesAndGrid => Resources.GetString(nameof(PagesAndGrid))!;
    public static string PageName => Resources.GetString(nameof(PageName))!;
    public static string AddPage => Resources.GetString(nameof(AddPage))!;
    public static string RenamePage => Resources.GetString(nameof(RenamePage))!;
    public static string DeletePage => Resources.GetString(nameof(DeletePage))!;
    public static string ConfirmDelete => Resources.GetString(nameof(ConfirmDelete))!;
    public static string Columns => Resources.GetString(nameof(Columns))!;
    public static string Rows => Resources.GetString(nameof(Rows))!;
    public static string ApplyGrid => Resources.GetString(nameof(ApplyGrid))!;
    public static string InvalidName => Resources.GetString(nameof(InvalidName))!;
    public static string InvalidGrid => Resources.GetString(nameof(InvalidGrid))!;
    public static string LastPage => Resources.GetString(nameof(LastPage))!;
    public static string Assigned => Resources.GetString(nameof(Assigned))!;
    public static string FileError => Resources.GetString(nameof(FileError))!;
    public static string Busy => Resources.GetString(nameof(Busy))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string Loop => Resources.GetString(nameof(Loop))!;
    public static string ModeMenu => Resources.GetString(nameof(ModeMenu))!;
    public static string ModeOneShot => Resources.GetString(nameof(ModeOneShot))!;
    public static string ModeLoop => Resources.GetString(nameof(ModeLoop))!;
    public static string ModeToggle => Resources.GetString(nameof(ModeToggle))!;
    public static string ModeRestart => Resources.GetString(nameof(ModeRestart))!;
    public static string ClearCell => Resources.GetString(nameof(ClearCell))!;
    public static string Cleared => Resources.GetString(nameof(Cleared))!;
    public static string CellPlaying => Resources.GetString(nameof(CellPlaying))!;
    public static string StopFade => Resources.GetString(nameof(StopFade))!;
    public static string ApplyStopFade => Resources.GetString(nameof(ApplyStopFade))!;
    public static string EditCells => Resources.GetString(nameof(EditCells))!;
    public static string EditCellsHint => Resources.GetString(nameof(EditCellsHint))!;
    public static string InvalidFade => Resources.GetString(nameof(InvalidFade))!;
    public static string ProfileLabel => Resources.GetString(nameof(ProfileLabel))!;
    public static string ProfileName => Resources.GetString(nameof(ProfileName))!;
    public static string AddProfile => Resources.GetString(nameof(AddProfile))!;
    public static string RenameProfile => Resources.GetString(nameof(RenameProfile))!;
    public static string DeleteProfile => Resources.GetString(nameof(DeleteProfile))!;
    public static string ConfirmDeleteProfile => Resources.GetString(nameof(ConfirmDeleteProfile))!;
    public static string InvalidProfileName => Resources.GetString(nameof(InvalidProfileName))!;
    public static string LastProfile => Resources.GetString(nameof(LastProfile))!;
    public static string LockPages => Resources.GetString(nameof(LockPages))!;
    public static string LockedOn => Resources.GetString(nameof(LockedOn))!;
    public static string Locked => Resources.GetString(nameof(Locked))!;
    public static string GainMenu => Resources.GetString(nameof(GainMenu))!;
    public static string GainItem => Resources.GetString(nameof(GainItem))!;
    public static string GainBadge => Resources.GetString(nameof(GainBadge))!;
    public static string ColorMenu => Resources.GetString(nameof(ColorMenu))!;
    public static string ColorCategory => Resources.GetString(nameof(ColorCategory))!;

    /// <summary>Libellé d'une couleur de la palette (<see cref="AntennaLive.Core.CartColor.Name"/>).</summary>
    public static string ColorName(string name) => Resources.GetString("Color" + name)!;
    public static string DuckMenu => Resources.GetString(nameof(DuckMenu))!;
    public static string DuckHelp => Resources.GetString(nameof(DuckHelp))!;
    public static string DuckBadge => Resources.GetString(nameof(DuckBadge))!;
}
