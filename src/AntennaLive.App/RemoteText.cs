using System.Resources;

namespace AntennaLive.App;

public static class RemoteText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.RemoteText", typeof(RemoteText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Intro => Resources.GetString(nameof(Intro))!;
    public static string Enabled => Resources.GetString(nameof(Enabled))!;
    public static string Port => Resources.GetString(nameof(Port))!;
    public static string PortInvalid => Resources.GetString(nameof(PortInvalid))!;
    public static string Address => Resources.GetString(nameof(Address))!;
    public static string Fingerprint => Resources.GetString(nameof(Fingerprint))!;
    public static string Firewall => Resources.GetString(nameof(Firewall))!;
    public static string FirewallReady => Resources.GetString(nameof(FirewallReady))!;
    public static string FirewallMissing => Resources.GetString(nameof(FirewallMissing))!;
    public static string FirewallAllow => Resources.GetString(nameof(FirewallAllow))!;
    public static string FirewallRefused => Resources.GetString(nameof(FirewallRefused))!;
    public static string Pair => Resources.GetString(nameof(Pair))!;
    public static string PairHelp => Resources.GetString(nameof(PairHelp))!;
    public static string DeviceName => Resources.GetString(nameof(DeviceName))!;
    public static string DefaultDevice => Resources.GetString(nameof(DefaultDevice))!;
    public static string Page => Resources.GetString(nameof(Page))!;
    public static string Permanent => Resources.GetString(nameof(Permanent))!;
    public static string PairIncomplete => Resources.GetString(nameof(PairIncomplete))!;
    public static string ShowCode => Resources.GetString(nameof(ShowCode))!;
    public static string CodeLeft => Resources.GetString(nameof(CodeLeft))!;
    public static string CodeUsed => Resources.GetString(nameof(CodeUsed))!;
    public static string CodeExpired => Resources.GetString(nameof(CodeExpired))!;
    public static string Devices => Resources.GetString(nameof(Devices))!;
    public static string NoDevice => Resources.GetString(nameof(NoDevice))!;
    public static string Device => Resources.GetString(nameof(Device))!;
    public static string Until => Resources.GetString(nameof(Until))!;
    public static string NoEnd => Resources.GetString(nameof(NoEnd))!;
    public static string Revoke => Resources.GetString(nameof(Revoke))!;
    public static string Error => Resources.GetString(nameof(Error))!;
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
