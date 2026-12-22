using System.Resources;

namespace AntennaLive.App;

public static class RegieText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.RegieText", typeof(RegieText).Assembly);

    public static string Chrono => Resources.GetString(nameof(Chrono))!;
    public static string Timer => Resources.GetString(nameof(Timer))!;
    public static string Start => Resources.GetString(nameof(Start))!;
    public static string Pause => Resources.GetString(nameof(Pause))!;
    public static string Reset => Resources.GetString(nameof(Reset))!;
    public static string Stopwatch => Resources.GetString(nameof(Stopwatch))!;
    public static string TimerMinutes => Resources.GetString(nameof(TimerMinutes))!;
    public static string CustomMinutes => Resources.GetString(nameof(CustomMinutes))!;
    public static string SetTimer => Resources.GetString(nameof(SetTimer))!;
    public static string TimerInvalid => Resources.GetString(nameof(TimerInvalid))!;
    public static string TimerOver => Resources.GetString(nameof(TimerOver))!;
    public static string ShowNotes => Resources.GetString(nameof(ShowNotes))!;
    public static string ShowNotesHint => Resources.GetString(nameof(ShowNotesHint))!;
    public static string TitleNote => Resources.GetString(nameof(TitleNote))!;
    public static string NoTitle => Resources.GetString(nameof(NoTitle))!;
    public static string TitleNoteHint => Resources.GetString(nameof(TitleNoteHint))!;
    public static string SequenceHeading => Resources.GetString(nameof(SequenceHeading))!;
    public static string SequenceLeft => Resources.GetString(nameof(SequenceLeft))!;
    public static string SequenceRunning => Resources.GetString(nameof(SequenceRunning))!;
    public static string EndHeading => Resources.GetString(nameof(EndHeading))!;
    public static string Incident => Resources.GetString(nameof(Incident))!;
    public static string IncidentTitle => Resources.GetString(nameof(IncidentTitle))!;
    public static string IncidentSave => Resources.GetString(nameof(IncidentSave))!;
    public static string IncidentCancel => Resources.GetString(nameof(IncidentCancel))!;
    public static string IncidentEmpty => Resources.GetString(nameof(IncidentEmpty))!;
    public static string IncidentSaveFailed => Resources.GetString(nameof(IncidentSaveFailed))!;
    public static string IncidentReadFailed => Resources.GetString(nameof(IncidentReadFailed))!;
    public static string IncidentRehearsal => Resources.GetString(nameof(IncidentRehearsal))!;
    public static string Seen => Resources.GetString(nameof(Seen))!;
    public static string SeenDone => Resources.GetString(nameof(SeenDone))!;
    public static string SeenSending => Resources.GetString(nameof(SeenSending))!;
    public static string Urgent => Resources.GetString(nameof(Urgent))!;
    public static string KindMessage => Resources.GetString(nameof(KindMessage))!;
    public static string KindOrder => Resources.GetString(nameof(KindOrder))!;
    public static string KindLiner => Resources.GetString(nameof(KindLiner))!;
    public static string Liners => Resources.GetString(nameof(Liners))!;
    public static string LinersTitle => Resources.GetString(nameof(LinersTitle))!;
    public static string LinersClose => Resources.GetString(nameof(LinersClose))!;
    public static string RegieOffline => Resources.GetString(nameof(RegieOffline))!;
    public static string RegieUnsupported => Resources.GetString(nameof(RegieUnsupported))!;
    public static string EndAt => Resources.GetString(nameof(EndAt))!;
    public static string EndLeft => Resources.GetString(nameof(EndLeft))!;
    public static string EndPassed => Resources.GetString(nameof(EndPassed))!;
    public static string Fill => Resources.GetString(nameof(Fill))!;
    public static string Cut => Resources.GetString(nameof(Cut))!;
    public static string CutSuffices => Resources.GetString(nameof(CutSuffices))!;
    public static string SaveFailed => Resources.GetString(nameof(SaveFailed))!;
}
