using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes de l'envoi vers AzuraCast (AZC-10).</summary>
public static class AzuraCastSendText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AzuraCastSendText", typeof(AzuraCastSendText).Assembly);
    public static string Open => Get(nameof(Open));
    public static string OpenTip => Get(nameof(OpenTip));
    public static string WindowTitle => Get(nameof(WindowTitle));
    public static string Intro => Get(nameof(Intro));
    public static string Send => Get(nameof(Send));
    public static string Close => Get(nameof(Close));
    public static string Title => Get(nameof(Title));
    public static string Artist => Get(nameof(Artist));
    public static string State => Get(nameof(State));
    public static string NothingSelected => Get(nameof(NothingSelected));
    public static string Waiting => Get(nameof(Waiting));
    public static string NotSent => Get(nameof(NotSent));
    public static string Sending => Get(nameof(Sending));
    public static string Sent => Get(nameof(Sent));
    public static string Linked => Get(nameof(Linked));
    public static string AlreadyThere => Get(nameof(AlreadyThere));
    public static string Conflict => Get(nameof(Conflict));
    public static string Missing => Get(nameof(Missing));
    public static string Unsupported => Get(nameof(Unsupported));
    public static string Rejected => Get(nameof(Rejected));
    public static string TagsFailed => Get(nameof(TagsFailed));
    public static string Unverified => Get(nameof(Unverified));
    public static string Failed => Get(nameof(Failed));
    public static string Summary => Get(nameof(Summary));
    public static string ServerError => Get(nameof(ServerError));
    public static string NoKey => Get(nameof(NoKey));
    internal static string Get(string name) => Resources.GetString(name)!;
}
