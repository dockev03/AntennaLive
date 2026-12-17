using System.Resources;

namespace AntennaLive.App;

public static class DeviceText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.DeviceText", typeof(DeviceText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Program => Resources.GetString(nameof(Program))!;
    public static string Headphones => Resources.GetString(nameof(Headphones))!;
    public static string Backup => Resources.GetString(nameof(Backup))!;
    public static string WindowsDefault => Resources.GetString(nameof(WindowsDefault))!;
    public static string None => Resources.GetString(nameof(None))!;
    public static string Absent => Resources.GetString(nameof(Absent))!;
    public static string Refresh => Resources.GetString(nameof(Refresh))!;
    public static string ListError => Resources.GetString(nameof(ListError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string Duplicate => Resources.GetString(nameof(Duplicate))!;
    public static string DuplicateDefault => Resources.GetString(nameof(DuplicateDefault))!;
    public static string BackupAlone => Resources.GetString(nameof(BackupAlone))!;
    public static string SharedAdapter => Resources.GetString(nameof(SharedAdapter))!;
    public static string ProgramMissing => Resources.GetString(nameof(ProgramMissing))!;
    public static string ProgramActive => Resources.GetString(nameof(ProgramActive))!;
    public static string HeadphonesMain => Resources.GetString(nameof(HeadphonesMain))!;
    public static string HeadphonesBackup => Resources.GetString(nameof(HeadphonesBackup))!;
    public static string HeadphonesMissing => Resources.GetString(nameof(HeadphonesMissing))!;
    public static string HeadphonesRefused => Resources.GetString(nameof(HeadphonesRefused))!;
    public static string PreviewMissing => Resources.GetString(nameof(PreviewMissing))!;
    public static string PreviewRefused => Resources.GetString(nameof(PreviewRefused))!;
}
