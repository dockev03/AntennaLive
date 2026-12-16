using System.Resources;

namespace AntennaLive.App;

public static class CartWallText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.CartWallText", typeof(CartWallText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string CartWall => Resources.GetString(nameof(CartWall))!;
    public static string PageLabel => Resources.GetString(nameof(PageLabel))!;
    public static string DefaultPageName => Resources.GetString(nameof(DefaultPageName))!;
    public static string Stop => Resources.GetString(nameof(Stop))!;
    public static string AssignMode => Resources.GetString(nameof(AssignMode))!;
    public static string AssignToWall => Resources.GetString(nameof(AssignToWall))!;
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
    public static string SelectCell => Resources.GetString(nameof(SelectCell))!;
    public static string Assigned => Resources.GetString(nameof(Assigned))!;
    public static string FileError => Resources.GetString(nameof(FileError))!;
    public static string Busy => Resources.GetString(nameof(Busy))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
}
