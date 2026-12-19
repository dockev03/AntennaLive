using System.Resources;

namespace AntennaLive.App;

public static class H24ReturnText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.H24ReturnText", typeof(H24ReturnText).Assembly);

    public static string Footer => Resources.GetString(nameof(Footer))!;
    public static string Pfl => Resources.GetString(nameof(Pfl))!;
    public static string PflHelp => Resources.GetString(nameof(PflHelp))!;
    public static string PflUnavailable => Resources.GetString(nameof(PflUnavailable))!;
    public static string Off => Resources.GetString(nameof(Off))!;
    public static string Connecting => Resources.GetString(nameof(Connecting))!;
    public static string Receiving => Resources.GetString(nameof(Receiving))!;
    public static string Lost => Resources.GetString(nameof(Lost))!;
    public static string Failed => Resources.GetString(nameof(Failed))!;
    public static string AlertLost => Resources.GetString(nameof(AlertLost))!;
    public static string AlertFailed => Resources.GetString(nameof(AlertFailed))!;
    public static string FaderRaised => Resources.GetString(nameof(FaderRaised))!;
    public static string FaderLow => Resources.GetString(nameof(FaderLow))!;
    public static string FaderUnknown => Resources.GetString(nameof(FaderUnknown))!;
    public static string NoChannel => Resources.GetString(nameof(NoChannel))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Stream => Resources.GetString(nameof(Stream))!;
    public static string Channel => Resources.GetString(nameof(Channel))!;
    public static string Pair => Resources.GetString(nameof(Pair))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Save => Resources.GetString(nameof(Save))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string PlayerChannel => Resources.GetString(nameof(PlayerChannel))!;
    public static string MicrophoneChannel => Resources.GetString(nameof(MicrophoneChannel))!;
    public static string PlayerPair => Resources.GetString(nameof(PlayerPair))!;
    public static string PairItem => Resources.GetString(nameof(PairItem))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
}
