using System.Resources;

namespace AntennaLive.App;

public static class AzuraCastText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AzuraCastText", typeof(AzuraCastText).Assembly);
    public static string Intro => Get(nameof(Intro));
    public static string Address => Get(nameof(Address));
    public static string Station => Get(nameof(Station));
    public static string Key => Get(nameof(Key));
    public static string KeySaved => Get(nameof(KeySaved));
    public static string PollSeconds => Get(nameof(PollSeconds));
    public static string DegradedFailures => Get(nameof(DegradedFailures));
    public static string DegradedSeconds => Get(nameof(DegradedSeconds));
    public static string LiveAlertSeconds => Get(nameof(LiveAlertSeconds));
    public static string Bounds => Get(nameof(Bounds));
    public static string Footer => Get(nameof(Footer));
    public static string Current => Get(nameof(Current));
    public static string Next => Get(nameof(Next));
    public static string Song => Get(nameof(Song));
    public static string Unknown => Get(nameof(Unknown));
    public static string Listeners => Get(nameof(Listeners));
    public static string ListenersUnknown => Get(nameof(ListenersUnknown));
    public static string Stale => Get(nameof(Stale));
    public static string OnlineH24 => Get(nameof(OnlineH24));
    public static string OnlineLive => Get(nameof(OnlineLive));
    public static string OnlineDetail => Get(nameof(OnlineDetail));
    public static string ConnectingDetail => Get(nameof(ConnectingDetail));
    public static string Degraded => Get(nameof(Degraded));
    public static string DegradedDetail => Get(nameof(DegradedDetail));
    public static string Unauthorized => Get(nameof(Unauthorized));
    public static string UnauthorizedDetail => Get(nameof(UnauthorizedDetail));
    public static string StationNotFound => Get(nameof(StationNotFound));
    public static string StationNotFoundDetail => Get(nameof(StationNotFoundDetail));
    public static string NotConfigured => Get(nameof(NotConfigured));
    public static string NotConfiguredDetail => Get(nameof(NotConfiguredDetail));
    public static string AirTake => Get(nameof(AirTake));
    public static string AirRelease => Get(nameof(AirRelease));
    public static string AirHelp => Get(nameof(AirHelp));
    public static string ConfirmRelease => Get(nameof(ConfirmRelease));
    public static string ConfirmReleaseTitle => Get(nameof(ConfirmReleaseTitle));
    public static string ResumeAt => Get(nameof(ResumeAt));
    public static string ResumeUnknown => Get(nameof(ResumeUnknown));
    public static string ResumeStaleHelp => Get(nameof(ResumeStaleHelp));
    public static string MetadataTitle => Get(nameof(MetadataTitle));
    public static string MetadataNone => Get(nameof(MetadataNone));
    public static string MetadataAzuraCast => Get(nameof(MetadataAzuraCast));
    public static string MetadataIcecast => Get(nameof(MetadataIcecast));
    public static string MetadataHelp => Get(nameof(MetadataHelp));
    public static string IcecastAddress => Get(nameof(IcecastAddress));
    public static string IcecastMount => Get(nameof(IcecastMount));
    public static string IcecastUser => Get(nameof(IcecastUser));
    public static string IcecastPassword => Get(nameof(IcecastPassword));
    public static string IcecastPasswordSaved => Get(nameof(IcecastPasswordSaved));
    public static string MetadataFailed => Get(nameof(MetadataFailed));
    public static string MetadataRefused => Get(nameof(MetadataRefused));
    public static string MetadataNotConfigured => Get(nameof(MetadataNotConfigured));
    public static string LiveWaiting => Get(nameof(LiveWaiting));
    public static string LiveReceived => Get(nameof(LiveReceived));
    public static string LiveMissing => Get(nameof(LiveMissing));
    public static string LiveUnverified => Get(nameof(LiveUnverified));

    private static string Get(string name) => Resources.GetString(name)!;
}
