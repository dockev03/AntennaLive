using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes du mode répétition (CON-26).</summary>
public static class RehearsalText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.RehearsalText", typeof(RehearsalText).Assembly);

    public static string Start => Resources.GetString(nameof(Start))!;
    public static string End => Resources.GetString(nameof(End))!;
    public static string Banner => Resources.GetString(nameof(Banner))!;
    public static string StartTitle => Resources.GetString(nameof(StartTitle))!;
    public static string StartIntro => Resources.GetString(nameof(StartIntro))!;
    public static string StartTime => Resources.GetString(nameof(StartTime))!;
    public static string StartTimeHelp => Resources.GetString(nameof(StartTimeHelp))!;
    public static string TimeInvalid => Resources.GetString(nameof(TimeInvalid))!;
    public static string Begin => Resources.GetString(nameof(Begin))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string RefusedNoRundown => Resources.GetString(nameof(RefusedNoRundown))!;
    public static string RefusedOnAir => Resources.GetString(nameof(RefusedOnAir))!;
    public static string RefusedPlaying => Resources.GetString(nameof(RefusedPlaying))!;
    public static string RefusedPanic => Resources.GetString(nameof(RefusedPanic))!;
    public static string RefusedBusy => Resources.GetString(nameof(RefusedBusy))!;
    public static string RefusedFlush => Resources.GetString(nameof(RefusedFlush))!;
    public static string AirRefused => Resources.GetString(nameof(AirRefused))!;
    public static string OpenRefused => Resources.GetString(nameof(OpenRefused))!;
    public static string EndStuck => Resources.GetString(nameof(EndStuck))!;
    public static string RestoreFailed => Resources.GetString(nameof(RestoreFailed))!;
    public static string ReportTitle => Resources.GetString(nameof(ReportTitle))!;
    public static string ReportHeader => Resources.GetString(nameof(ReportHeader))!;
    public static string ReportNone => Resources.GetString(nameof(ReportNone))!;
    public static string ReportStarted => Resources.GetString(nameof(ReportStarted))!;
    public static string ReportSkipped => Resources.GetString(nameof(ReportSkipped))!;
    public static string ReportNotReached => Resources.GetString(nameof(ReportNotReached))!;
    public static string ReportDrift => Resources.GetString(nameof(ReportDrift))!;
    public static string ReportFixed => Resources.GetString(nameof(ReportFixed))!;
    public static string ReportOnTime => Resources.GetString(nameof(ReportOnTime))!;
    public static string ReportLate => Resources.GetString(nameof(ReportLate))!;
    public static string ReportAhead => Resources.GetString(nameof(ReportAhead))!;
    public static string ReportCopy => Resources.GetString(nameof(ReportCopy))!;
    public static string ReportClose => Resources.GetString(nameof(ReportClose))!;
}
