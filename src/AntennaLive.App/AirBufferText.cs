using System.Resources;

namespace AntennaLive.App;

public static class AirBufferText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AirBufferText", typeof(AirBufferText).Assembly);

    public static string NoInput => Resources.GetString(nameof(NoInput))!;
    public static string MissingInput => Resources.GetString(nameof(MissingInput))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Input => Resources.GetString(nameof(Input))!;
    public static string Keep => Resources.GetString(nameof(Keep))!;
    public static string Duration => Resources.GetString(nameof(Duration))!;
    public static string Minutes => Resources.GetString(nameof(Minutes))!;
    public static string Hours => Resources.GetString(nameof(Hours))!;
    public static string Off => Resources.GetString(nameof(Off))!;
    public static string Starting => Resources.GetString(nameof(Starting))!;
    public static string Active => Resources.GetString(nameof(Active))!;
    public static string Reduced => Resources.GetString(nameof(Reduced))!;
    public static string InputLost => Resources.GetString(nameof(InputLost))!;
    public static string DiskError => Resources.GetString(nameof(DiskError))!;
    public static string Unreadable => Resources.GetString(nameof(Unreadable))!;
}
