using System.Resources;

namespace AntennaLive.Tools.AzuraCast;

internal static class SimulatorText
{
    private static readonly ResourceManager Resources =
        new("AntennaLive.Tools.AzuraCast.SimulatorText", typeof(SimulatorText).Assembly);

    public static string Listening => Resources.GetString(nameof(Listening))!;
    public static string Exposed => Resources.GetString(nameof(Exposed))!;
    public static string Usage => Resources.GetString(nameof(Usage))!;
    public static string StreamCut => Resources.GetString(nameof(StreamCut))!;
    public static string StreamState => Resources.GetString(nameof(StreamState))!;
    public static string StreamOn => Resources.GetString(nameof(StreamOn))!;
    public static string StreamOff => Resources.GetString(nameof(StreamOff))!;
    public static string StreamMissing => Resources.GetString(nameof(StreamMissing))!;
    public static string StreamListening => Resources.GetString(nameof(StreamListening))!;
    public static string CertificateError => Resources.GetString(nameof(CertificateError))!;
    public static string BindError => Resources.GetString(nameof(BindError))!;
    public static string KeyRequired => Resources.GetString(nameof(KeyRequired))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Outage => Resources.GetString(nameof(Outage))!;
    public static string Restored => Resources.GetString(nameof(Restored))!;
    public static string State => Resources.GetString(nameof(State))!;
    public static string Live => Resources.GetString(nameof(Live))!;
    public static string H24 => Resources.GetString(nameof(H24))!;
    public static string Slot => Resources.GetString(nameof(Slot))!;
    public static string NoSlot => Resources.GetString(nameof(NoSlot))!;
    public static string Metadata => Resources.GetString(nameof(Metadata))!;
    public static string NoMetadata => Resources.GetString(nameof(NoMetadata))!;
    public static string FullSchedule => Resources.GetString(nameof(FullSchedule))!;
    public static string NoHistory => Resources.GetString(nameof(NoHistory))!;
    public static string Media => Resources.GetString(nameof(Media))!;
    public static string IcecastPasswordRequired => Resources.GetString(nameof(IcecastPasswordRequired))!;
}
