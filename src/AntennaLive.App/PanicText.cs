using System.Resources;

namespace AntennaLive.App;

public static class PanicText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.PanicText", typeof(PanicText).Assembly);

    public static string Button => Resources.GetString(nameof(Button))!;
    public static string ButtonHelp => Resources.GetString(nameof(ButtonHelp))!;
    public static string StopBackup => Resources.GetString(nameof(StopBackup))!;
    public static string BackupPlaying => Resources.GetString(nameof(BackupPlaying))!;
    public static string NoBackup => Resources.GetString(nameof(NoBackup))!;
    public static string BackupFailed => Resources.GetString(nameof(BackupFailed))!;
    public static string Clock => Resources.GetString(nameof(Clock))!;
}
