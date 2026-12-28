using System.Resources;

namespace AntennaLive.App;

public static class AirReplayText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AirReplayText", typeof(AirReplayText).Assembly);

    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Span => Resources.GetString(nameof(Span))!;
    public static string SpanLabel => Resources.GetString(nameof(SpanLabel))!;
    public static string Earlier => Resources.GetString(nameof(Earlier))!;
    public static string Later => Resources.GetString(nameof(Later))!;
    public static string Refresh => Resources.GetString(nameof(Refresh))!;
    public static string SetStart => Resources.GetString(nameof(SetStart))!;
    public static string SetEnd => Resources.GetString(nameof(SetEnd))!;
    public static string Listen => Resources.GetString(nameof(Listen))!;
    public static string StopListening => Resources.GetString(nameof(StopListening))!;
    public static string Send => Resources.GetString(nameof(Send))!;
    public static string StartTag => Resources.GetString(nameof(StartTag))!;
    public static string EndTag => Resources.GetString(nameof(EndTag))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Header => Resources.GetString(nameof(Header))!;
    public static string Selection => Resources.GetString(nameof(Selection))!;
    public static string TooLong => Resources.GetString(nameof(TooLong))!;
    public static string Loading => Resources.GetString(nameof(Loading))!;
    public static string NoSound => Resources.GetString(nameof(NoSound))!;
    public static string ReadError => Resources.GetString(nameof(ReadError))!;
    public static string Category => Resources.GetString(nameof(Category))!;
    public static string FileName => Resources.GetString(nameof(FileName))!;
    public static string Saving => Resources.GetString(nameof(Saving))!;
    public static string Sent => Resources.GetString(nameof(Sent))!;
    public static string NoFreeCartridge => Resources.GetString(nameof(NoFreeCartridge))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string SourceLabel => Resources.GetString(nameof(SourceLabel))!;
    public static string SourceLocal => Resources.GetString(nameof(SourceLocal))!;
    public static string SourcePortal => Resources.GetString(nameof(SourcePortal))!;
    public static string GoToLabel => Resources.GetString(nameof(GoToLabel))!;
    public static string GoTo => Resources.GetString(nameof(GoTo))!;
    public static string GoToHint => Resources.GetString(nameof(GoToHint))!;
    public static string GoToInvalid => Resources.GetString(nameof(GoToInvalid))!;
    public static string ArchiveNote => Resources.GetString(nameof(ArchiveNote))!;
    public static string PortalNotPaired => Resources.GetString(nameof(PortalNotPaired))!;
    public static string PortalRevoked => Resources.GetString(nameof(PortalRevoked))!;
    public static string PortalOutdated => Resources.GetString(nameof(PortalOutdated))!;
    public static string PortalUnreachable => Resources.GetString(nameof(PortalUnreachable))!;
    public static string PortalError => Resources.GetString(nameof(PortalError))!;
}
