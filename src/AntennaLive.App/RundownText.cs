using System.Resources;

namespace AntennaLive.App;

public static class RundownText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.RundownText", typeof(RundownText).Assembly);

    public static string BadgeStop => Resources.GetString(nameof(BadgeStop))!;
    public static string BadgeMicrophone => Resources.GetString(nameof(BadgeMicrophone))!;
    public static string BadgeNote => Resources.GetString(nameof(BadgeNote))!;
    public static string BadgeComment => Resources.GetString(nameof(BadgeComment))!;
    public static string BadgeMissing => Resources.GetString(nameof(BadgeMissing))!;
    public static string MissingNext => Resources.GetString(nameof(MissingNext))!;
    public static string AddStop => Resources.GetString(nameof(AddStop))!;
    public static string AddMicrophone => Resources.GetString(nameof(AddMicrophone))!;
    public static string AddNote => Resources.GetString(nameof(AddNote))!;
    public static string AddComment => Resources.GetString(nameof(AddComment))!;
    public static string Edit => Resources.GetString(nameof(Edit))!;
    public static string ShowComments => Resources.GetString(nameof(ShowComments))!;
    public static string Manage => Resources.GetString(nameof(Manage))!;
    public static string ItemStop => Resources.GetString(nameof(ItemStop))!;
    public static string ItemMicrophone => Resources.GetString(nameof(ItemMicrophone))!;
    public static string ItemNote => Resources.GetString(nameof(ItemNote))!;
    public static string ItemComment => Resources.GetString(nameof(ItemComment))!;
    public static string ItemText => Resources.GetString(nameof(ItemText))!;
    public static string ItemTextOptional => Resources.GetString(nameof(ItemTextOptional))!;
    public static string ItemDuration => Resources.GetString(nameof(ItemDuration))!;
    public static string ItemTextMissing => Resources.GetString(nameof(ItemTextMissing))!;
    public static string ItemDurationInvalid => Resources.GetString(nameof(ItemDurationInvalid))!;
    public static string Default => Resources.GetString(nameof(Default))!;
    public static string Copy => Resources.GetString(nameof(Copy))!;
    public static string NameAndDate => Resources.GetString(nameof(NameAndDate))!;
    public static string SaveFailed => Resources.GetString(nameof(SaveFailed))!;
    public static string LoadFailed => Resources.GetString(nameof(LoadFailed))!;
    public static string OpenFailed => Resources.GetString(nameof(OpenFailed))!;
    public static string ConfirmOpen => Resources.GetString(nameof(ConfirmOpen))!;
    public static string ListTitle => Resources.GetString(nameof(ListTitle))!;
    public static string Name => Resources.GetString(nameof(Name))!;
    public static string Date => Resources.GetString(nameof(Date))!;
    public static string Items => Resources.GetString(nameof(Items))!;
    public static string New => Resources.GetString(nameof(New))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Duplicate => Resources.GetString(nameof(Duplicate))!;
    public static string Delete => Resources.GetString(nameof(Delete))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Current => Resources.GetString(nameof(Current))!;
    public static string NoDate => Resources.GetString(nameof(NoDate))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Created => Resources.GetString(nameof(Created))!;
    public static string Duplicated => Resources.GetString(nameof(Duplicated))!;
    public static string Deleted => Resources.GetString(nameof(Deleted))!;
    public static string NameInvalid => Resources.GetString(nameof(NameInvalid))!;
    public static string CurrentNotDeletable => Resources.GetString(nameof(CurrentNotDeletable))!;
    public static string ConfirmDelete => Resources.GetString(nameof(ConfirmDelete))!;
    public static string Failed => Resources.GetString(nameof(Failed))!;
    public static string Gone => Resources.GetString(nameof(Gone))!;
}
