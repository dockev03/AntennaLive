using System.Resources;

namespace AntennaLive.App;

public static class DuplicatesText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.DuplicatesText", typeof(DuplicatesText).Assembly);

    public static string WindowTitle => Resources.GetString(nameof(WindowTitle))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string OpenTip => Resources.GetString(nameof(OpenTip))!;
    public static string Duplicates => Resources.GetString(nameof(Duplicates))!;
    public static string Versions => Resources.GetString(nameof(Versions))!;
    public static string Refresh => Resources.GetString(nameof(Refresh))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string DuplicatesHint => Resources.GetString(nameof(DuplicatesHint))!;
    public static string VersionsHint => Resources.GetString(nameof(VersionsHint))!;
    public static string NotDuplicate => Resources.GetString(nameof(NotDuplicate))!;
    public static string GroupAsVersions => Resources.GetString(nameof(GroupAsVersions))!;
    public static string Loading => Resources.GetString(nameof(Loading))!;
    public static string NothingFound => Resources.GetString(nameof(NothingFound))!;
    public static string Found => Resources.GetString(nameof(Found))!;
    public static string Error => Resources.GetString(nameof(Error))!;
    public static string ReasonMetadata => Resources.GetString(nameof(ReasonMetadata))!;
    public static string ReasonAudio => Resources.GetString(nameof(ReasonAudio))!;
    public static string ReasonBoth => Resources.GetString(nameof(ReasonBoth))!;
    public static string SuggestionHeader => Resources.GetString(nameof(SuggestionHeader))!;
    public static string MemberLine => Resources.GetString(nameof(MemberLine))!;
    public static string NoArtist => Resources.GetString(nameof(NoArtist))!;
    public static string NotDuplicateSaved => Resources.GetString(nameof(NotDuplicateSaved))!;
    public static string Grouped => Resources.GetString(nameof(Grouped))!;
    public static string GroupFailed => Resources.GetString(nameof(GroupFailed))!;
    public static string VersionsColumn => Resources.GetString(nameof(VersionsColumn))!;
    public static string OriginalVersion => Resources.GetString(nameof(OriginalVersion))!;
    public static string VersionDisplay => Resources.GetString(nameof(VersionDisplay))!;
    public static string GroupVersions => Resources.GetString(nameof(GroupVersions))!;
    public static string UngroupVersions => Resources.GetString(nameof(UngroupVersions))!;
    public static string SelectTwoTracks => Resources.GetString(nameof(SelectTwoTracks))!;
    public static string Ungrouped => Resources.GetString(nameof(Ungrouped))!;
    public static string OtherVersions => Resources.GetString(nameof(OtherVersions))!;
    public static string PossibleDuplicate => Resources.GetString(nameof(PossibleDuplicate))!;
}
