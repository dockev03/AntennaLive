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
    public static string EndAt => Resources.GetString(nameof(EndAt))!;
    public static string EndLeft => Resources.GetString(nameof(EndLeft))!;
    public static string EndPassed => Resources.GetString(nameof(EndPassed))!;
    public static string Fill => Resources.GetString(nameof(Fill))!;
    public static string Cut => Resources.GetString(nameof(Cut))!;
    public static string CutSuffices => Resources.GetString(nameof(CutSuffices))!;
    public static string SaveFailed => Resources.GetString(nameof(SaveFailed))!;
}
