using AntennaLive.Library;
using System.Resources;

namespace AntennaLive.App;

public static class LibraryText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.LibraryText", typeof(LibraryText).Assembly);

    public static string Metadata => Resources.GetString(nameof(Metadata))!;
    public static string TrackNumber => Resources.GetString(nameof(TrackNumber))!;
    public static string TrackCount => Resources.GetString(nameof(TrackCount))!;
    public static string DiscNumber => Resources.GetString(nameof(DiscNumber))!;
    public static string DiscCount => Resources.GetString(nameof(DiscCount))!;
    public static string AlbumArtist => Resources.GetString(nameof(AlbumArtist))!;
    public static string Composer => Resources.GetString(nameof(Composer))!;
    public static string Bpm => Resources.GetString(nameof(Bpm))!;
    public static string Rights => Resources.GetString(nameof(Rights))!;
    public static string RightsHint => Resources.GetString(nameof(RightsHint))!;
    public static string Isrc => Resources.GetString(nameof(Isrc))!;
    public static string IsrcHint => Resources.GetString(nameof(IsrcHint))!;
    public static string Label => Resources.GetString(nameof(Label))!;
    public static string IsrcInvalid => Resources.GetString(nameof(IsrcInvalid))!;
    public static string BpmManual => Resources.GetString(nameof(BpmManual))!;
    public static string BpmHint => Resources.GetString(nameof(BpmHint))!;
    public static string BpmInvalid => Resources.GetString(nameof(BpmInvalid))!;
    public static string DetectBpm => Resources.GetString(nameof(DetectBpm))!;
    public static string DetectingBpm => Resources.GetString(nameof(DetectingBpm))!;
    public static string BpmDetected => Resources.GetString(nameof(BpmDetected))!;
    public static string BpmFromTag => Resources.GetString(nameof(BpmFromTag))!;
    public static string BpmFromDetection => Resources.GetString(nameof(BpmFromDetection))!;
    public static string BpmFromManual => Resources.GetString(nameof(BpmFromManual))!;
    public static string Cover => Resources.GetString(nameof(Cover))!;
    public static string BpmCorner => Resources.GetString(nameof(BpmCorner))!;
    public static string Comment => Resources.GetString(nameof(Comment))!;
    public static string Library => Resources.GetString(nameof(Library))!;
    public static string Files => Resources.GetString(nameof(Files))!;
    public static string Folders => Resources.GetString(nameof(Folders))!;
    public static string Filter => Resources.GetString(nameof(Filter))!;
    public static string WatchFolders => Resources.GetString(nameof(WatchFolders))!;
    public static string WatchCategory => Resources.GetString(nameof(WatchCategory))!;
    public static string WatchRemove => Resources.GetString(nameof(WatchRemove))!;
    public static string WatchScanning => Resources.GetString(nameof(WatchScanning))!;
    public static string WatchActive => Resources.GetString(nameof(WatchActive))!;
    public static string WatchUnavailable => Resources.GetString(nameof(WatchUnavailable))!;
    public static string WatchFailed => Resources.GetString(nameof(WatchFailed))!;
    public static string Validity => Resources.GetString(nameof(Validity))!;
    public static string EditValidity => Resources.GetString(nameof(EditValidity))!;
    public static string ValidityFrom => Resources.GetString(nameof(ValidityFrom))!;
    public static string ValidityTo => Resources.GetString(nameof(ValidityTo))!;
    public static string ValidityHint => Resources.GetString(nameof(ValidityHint))!;
    public static string ValidityError => Resources.GetString(nameof(ValidityError))!;
    public static string OutsideValidity => Resources.GetString(nameof(OutsideValidity))!;
    public static string DropFileError => Resources.GetString(nameof(DropFileError))!;
    public static string DropSummary => Resources.GetString(nameof(DropSummary))!;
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
    public static string Tags => Resources.GetString(nameof(Tags))!;
    public static string EditTags => Resources.GetString(nameof(EditTags))!;
    public static string EditNote => Resources.GetString(nameof(EditNote))!;
    public static string NoteHint => Resources.GetString(nameof(NoteHint))!;
    public static string NoteSaved => Resources.GetString(nameof(NoteSaved))!;
    public static string TagsHint => Resources.GetString(nameof(TagsHint))!;
    public static string AllTags => Resources.GetString(nameof(AllTags))!;
    public static string AllDecades => Resources.GetString(nameof(AllDecades))!;
    public static string Decade => Resources.GetString(nameof(Decade))!;
    public static string DecadeFormat => Resources.GetString(nameof(DecadeFormat))!;
    public static string MediaUnavailable => Resources.GetString(nameof(MediaUnavailable))!;
    public static string Search => Resources.GetString(nameof(Search))!;
    public static string PreviewStart => Resources.GetString(nameof(PreviewStart))!;
    public static string CueIn => Resources.GetString(nameof(CueIn))!;
    public static string IntroEnd => Resources.GetString(nameof(IntroEnd))!;
    public static string Segue => Resources.GetString(nameof(Segue))!;
    public static string OutroStart => Resources.GetString(nameof(OutroStart))!;
    public static string FadeOut => Resources.GetString(nameof(FadeOut))!;
    public static string CueOut => Resources.GetString(nameof(CueOut))!;
    public static string PreviewIntro => Resources.GetString(nameof(PreviewIntro))!;
    public static string EditMarkers => Resources.GetString(nameof(EditMarkers))!;
    public static string MarkerFormat => Resources.GetString(nameof(MarkerFormat))!;
    public static string MarkerInvalidTime => Resources.GetString(nameof(MarkerInvalidTime))!;
    public static string MarkerInvalidRange => Resources.GetString(nameof(MarkerInvalidRange))!;
    public static string SelectOneTrack => Resources.GetString(nameof(SelectOneTrack))!;
    public static string MarkersChanged => Resources.GetString(nameof(MarkersChanged))!;
    public static string PreviewEnd => Resources.GetString(nameof(PreviewEnd))!;
    public static string PreviewStop => Resources.GetString(nameof(PreviewStop))!;
    public static string PreviewUnavailable => Resources.GetString(nameof(PreviewUnavailable))!;
    public static string PreviewError => Resources.GetString(nameof(PreviewError))!;
    public static string DropToPreload => Resources.GetString(nameof(DropToPreload))!;
    public static string TagCueIn => Resources.GetString(nameof(TagCueIn))!;
    public static string TagIntroEnd => Resources.GetString(nameof(TagIntroEnd))!;
    public static string TagSegue => Resources.GetString(nameof(TagSegue))!;
    public static string TagOutroStart => Resources.GetString(nameof(TagOutroStart))!;
    public static string TagFadeOut => Resources.GetString(nameof(TagFadeOut))!;
    public static string TagCueOut => Resources.GetString(nameof(TagCueOut))!;
    public static string TagAuto => Resources.GetString(nameof(TagAuto))!;
    public static string WaveformLoading => Resources.GetString(nameof(WaveformLoading))!;
    public static string WaveformError => Resources.GetString(nameof(WaveformError))!;
    public static string WaveformNone => Resources.GetString(nameof(WaveformNone))!;
    public static string EditorHint => Resources.GetString(nameof(EditorHint))!;
    public static string PlayFromCursor => Resources.GetString(nameof(PlayFromCursor))!;
    public static string StopPreview => Resources.GetString(nameof(StopPreview))!;
    public static string PlaceHere => Resources.GetString(nameof(PlaceHere))!;
    public static string PlaceHereTip => Resources.GetString(nameof(PlaceHereTip))!;
    public static string ZoomIn => Resources.GetString(nameof(ZoomIn))!;
    public static string ZoomOut => Resources.GetString(nameof(ZoomOut))!;
    public static string ZoomFit => Resources.GetString(nameof(ZoomFit))!;
    public static string LogScale => Resources.GetString(nameof(LogScale))!;
    public static string LogScaleTip => Resources.GetString(nameof(LogScaleTip))!;
    public static string AdoptAuto => Resources.GetString(nameof(AdoptAuto))!;
    public static string AdoptAutoTip => Resources.GetString(nameof(AdoptAutoTip))!;
    public static string CursorAt => Resources.GetString(nameof(CursorAt))!;
    public static string NoPosition => Resources.GetString(nameof(NoPosition))!;
    public static string NoPlacePosition => Resources.GetString(nameof(NoPlacePosition))!;
    public static string MarkersOutOfOrder => Resources.GetString(nameof(MarkersOutOfOrder))!;
    public static string FileMissing => Resources.GetString(nameof(FileMissing))!;
    public static string FileInaccessible => Resources.GetString(nameof(FileInaccessible))!;
    public static string FileStatus => Resources.GetString(nameof(FileStatus))!;
    public static string MissingOnly => Resources.GetString(nameof(MissingOnly))!;
    public static string CheckFiles => Resources.GetString(nameof(CheckFiles))!;
    public static string CheckingFiles => Resources.GetString(nameof(CheckingFiles))!;
    public static string FilesChecked => Resources.GetString(nameof(FilesChecked))!;
    public static string Relink => Resources.GetString(nameof(Relink))!;
    public static string CheckingReplacement => Resources.GetString(nameof(CheckingReplacement))!;
    public static string RelinkSaved => Resources.GetString(nameof(RelinkSaved))!;
    public static string RelinkPathInUse => Resources.GetString(nameof(RelinkPathInUse))!;
    public static string RelinkMarkersOutsideFile => Resources.GetString(nameof(RelinkMarkersOutsideFile))!;
    public static string RelinkChanged => Resources.GetString(nameof(RelinkChanged))!;
    public static string ImportReport => Resources.GetString(nameof(ImportReport))!;
    public static string NoImportReport => Resources.GetString(nameof(NoImportReport))!;
    public static string Finding => Resources.GetString(nameof(Finding))!;
    public static string Severity => Resources.GetString(nameof(Severity))!;
    public static string Rejected => Resources.GetString(nameof(Rejected))!;
    public static string Warning => Resources.GetString(nameof(Warning))!;
    public static string WarningCount => Resources.GetString(nameof(WarningCount))!;
    public static string FileUnreadable => Resources.GetString(nameof(FileUnreadable))!;
    public static string FileTruncated => Resources.GetString(nameof(FileTruncated))!;
    public static string PlaybackUnsupported => Resources.GetString(nameof(PlaybackUnsupported))!;
    public static string LowSampleRate => Resources.GetString(nameof(LowSampleRate))!;
    public static string LowBitrate => Resources.GetString(nameof(LowBitrate))!;

    internal static string FormatImport(ImportResult report)
    {
        var summary = string.Format(Summary, report.Saved, report.Skipped, report.Failed);
        int warnings = report.Issues.Count(issue => issue.IsWarning);
        if (warnings > 0)
            summary += "     " + string.Format(WarningCount, warnings);
        return report.IsCancelled ? Cancelled + " " + summary : summary;
    }

    internal static string ImportReason(ImportFinding finding) => finding switch
    {
        ImportFinding.Missing => FileMissing,
        ImportFinding.Inaccessible => FileInaccessible,
        ImportFinding.Truncated => FileTruncated,
        ImportFinding.UnsupportedPlayback => PlaybackUnsupported,
        ImportFinding.LowSampleRate => LowSampleRate,
        ImportFinding.LowBitrate => LowBitrate,
        _ => FileUnreadable
    };
}
