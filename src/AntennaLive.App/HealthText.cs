using System.Resources;

namespace AntennaLive.App;

public static class HealthText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.HealthText", typeof(HealthText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Intro => Resources.GetString(nameof(Intro))!;
    public static string Enabled => Resources.GetString(nameof(Enabled))!;
    public static string Address => Resources.GetString(nameof(Address))!;
    public static string Token => Resources.GetString(nameof(Token))!;
    public static string TokenHelp => Resources.GetString(nameof(TokenHelp))!;
    public static string NewToken => Resources.GetString(nameof(NewToken))!;
    public static string Light => Resources.GetString(nameof(Light))!;
    public static string Off => Resources.GetString(nameof(Off))!;
    public static string OffDetail => Resources.GetString(nameof(OffDetail))!;
    public static string Starting => Resources.GetString(nameof(Starting))!;
    public static string StartingDetail => Resources.GetString(nameof(StartingDetail))!;
    public static string On => Resources.GetString(nameof(On))!;
    public static string OnDetail => Resources.GetString(nameof(OnDetail))!;
    public static string PortBusy => Resources.GetString(nameof(PortBusy))!;
    public static string PortBusyDetail => Resources.GetString(nameof(PortBusyDetail))!;
    public static string Failed => Resources.GetString(nameof(Failed))!;
    public static string FailedDetail => Resources.GetString(nameof(FailedDetail))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string InvalidDetail => Resources.GetString(nameof(InvalidDetail))!;
}
