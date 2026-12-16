using System.Resources;

namespace AntennaLive.App;

public static class LibraryText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.LibraryText", typeof(LibraryText).Assembly);

    public static string Library => Resources.GetString(nameof(Library))!;
    public static string Files => Resources.GetString(nameof(Files))!;
    public static string Folders => Resources.GetString(nameof(Folders))!;
    public static string Filter => Resources.GetString(nameof(Filter))!;
    public static string Drop => Resources.GetString(nameof(Drop))!;
    public static string DropHint => Resources.GetString(nameof(DropHint))!;
    public static string Categories => Resources.GetString(nameof(Categories))!;
    public static string CategoryHint => Resources.GetString(nameof(CategoryHint))!;
    public static string Unclassified => Resources.GetString(nameof(Unclassified))!;
    public static string Add => Resources.GetString(nameof(Add))!;
    public static string AddChild => Resources.GetString(nameof(AddChild))!;
    public static string Edit => Resources.GetString(nameof(Edit))!;
    public static string Delete => Resources.GetString(nameof(Delete))!;
    public static string ConfirmDelete => Resources.GetString(nameof(ConfirmDelete))!;
    public static string HasChildren => Resources.GetString(nameof(HasChildren))!;
    public static string Assign => Resources.GetString(nameof(Assign))!;
    public static string SelectTracks => Resources.GetString(nameof(SelectTracks))!;
    public static string Assigned => Resources.GetString(nameof(Assigned))!;
    public static string Name => Resources.GetString(nameof(Name))!;
    public static string Color => Resources.GetString(nameof(Color))!;
    public static string Create => Resources.GetString(nameof(Create))!;
    public static string Child => Resources.GetString(nameof(Child))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string StopImport => Resources.GetString(nameof(StopImport))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Deleted => Resources.GetString(nameof(Deleted))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Artist => Resources.GetString(nameof(Artist))!;
    public static string Album => Resources.GetString(nameof(Album))!;
    public static string Year => Resources.GetString(nameof(Year))!;
    public static string Genre => Resources.GetString(nameof(Genre))!;
    public static string Duration => Resources.GetString(nameof(Duration))!;
    public static string Category => Resources.GetString(nameof(Category))!;
    public static string Path => Resources.GetString(nameof(Path))!;
    public static string Count => Resources.GetString(nameof(Count))!;
    public static string Importing => Resources.GetString(nameof(Importing))!;
    public static string Summary => Resources.GetString(nameof(Summary))!;
    public static string Cancelled => Resources.GetString(nameof(Cancelled))!;
    public static string Error => Resources.GetString(nameof(Error))!;
    public static string Hierarchy => Resources.GetString(nameof(Hierarchy))!;
    public static string ChildIndent => Resources.GetString(nameof(ChildIndent))!;
    public static string WindowTitle => Resources.GetString(nameof(WindowTitle))!;
    public static string Search => Resources.GetString(nameof(Search))!;
    public static string PreviewStart => Resources.GetString(nameof(PreviewStart))!;
    public static string PreviewEnd => Resources.GetString(nameof(PreviewEnd))!;
    public static string PreviewStop => Resources.GetString(nameof(PreviewStop))!;
    public static string PreviewUnavailable => Resources.GetString(nameof(PreviewUnavailable))!;
    public static string PreviewError => Resources.GetString(nameof(PreviewError))!;
    public static string DropToPreload => Resources.GetString(nameof(DropToPreload))!;
}
