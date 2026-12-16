using System.Resources;

namespace AntennaLive.App;

public static class X32Text
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.X32Text", typeof(X32Text).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string OpenSettings => Resources.GetString(nameof(OpenSettings))!;
    public static string Disabled => Resources.GetString(nameof(Disabled))!;
    public static string Searching => Resources.GetString(nameof(Searching))!;
    public static string Connected => Resources.GetString(nameof(Connected))!;
    public static string Offline => Resources.GetString(nameof(Offline))!;
    public static string ConnectedDetail => Resources.GetString(nameof(ConnectedDetail))!;
    public static string DisabledDetail => Resources.GetString(nameof(DisabledDetail))!;
    public static string ExpectedDetail => Resources.GetString(nameof(ExpectedDetail))!;
    public static string SearchDetail => Resources.GetString(nameof(SearchDetail))!;
    public static string Connection => Resources.GetString(nameof(Connection))!;
    public static string Enable => Resources.GetString(nameof(Enable))!;
    public static string Address => Resources.GetString(nameof(Address))!;
    public static string AddressHelp => Resources.GetString(nameof(AddressHelp))!;
    public static string InvalidAddress => Resources.GetString(nameof(InvalidAddress))!;
    public static string Channels => Resources.GetString(nameof(Channels))!;
    public static string ChannelsHelp => Resources.GetString(nameof(ChannelsHelp))!;
    public static string NoChannel => Resources.GetString(nameof(NoChannel))!;
    public static string Channel => Resources.GetString(nameof(Channel))!;
    public static string Threshold => Resources.GetString(nameof(Threshold))!;
    public static string InvalidThreshold => Resources.GetString(nameof(InvalidThreshold))!;
    public static string DuplicateChannel => Resources.GetString(nameof(DuplicateChannel))!;
    public static string InvalidSetting => Resources.GetString(nameof(InvalidSetting))!;
    public static string FaderStart => Resources.GetString(nameof(FaderStart))!;
    public static string FaderStartHelp => Resources.GetString(nameof(FaderStartHelp))!;
    public static string FaderRaised => Resources.GetString(nameof(FaderRaised))!;
    public static string FaderLow => Resources.GetString(nameof(FaderLow))!;
    public static string FaderUnknown => Resources.GetString(nameof(FaderUnknown))!;
    public static string FaderOffline => Resources.GetString(nameof(FaderOffline))!;
    public static string FaderStartOff => Resources.GetString(nameof(FaderStartOff))!;
    public static string FaderIgnored => Resources.GetString(nameof(FaderIgnored))!;
    public static string LinkWarning => Resources.GetString(nameof(LinkWarning))!;
    public static string Microphones => Resources.GetString(nameof(Microphones))!;
    public static string MicrophonesHelp => Resources.GetString(nameof(MicrophonesHelp))!;
    public static string MicrophoneConflict => Resources.GetString(nameof(MicrophoneConflict))!;
    public static string MicOpen => Resources.GetString(nameof(MicOpen))!;
    public static string MicClosed => Resources.GetString(nameof(MicClosed))!;
    public static string MicUnknown => Resources.GetString(nameof(MicUnknown))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
}
