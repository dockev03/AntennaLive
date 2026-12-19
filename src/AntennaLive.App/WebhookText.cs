using System.Resources;

namespace AntennaLive.App;

public static class WebhookText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.WebhookText", typeof(WebhookText).Assembly);
    public static string Title => Get(nameof(Title));
    public static string Open => Get(nameof(Open));
    public static string Intro => Get(nameof(Intro));
    public static string Add => Get(nameof(Add));
    public static string Remove => Get(nameof(Remove));
    public static string NewRule => Get(nameof(NewRule));
    public static string Empty => Get(nameof(Empty));
    public static string Name => Get(nameof(Name));
    public static string Enabled => Get(nameof(Enabled));
    public static string Event => Get(nameof(Event));
    public static string EventMicOn => Get(nameof(EventMicOn));
    public static string EventMicOff => Get(nameof(EventMicOff));
    public static string EventLiveChanged => Get(nameof(EventLiveChanged));
    public static string EventTrackStarted => Get(nameof(EventTrackStarted));
    public static string Method => Get(nameof(Method));
    public static string Url => Get(nameof(Url));
    public static string Body => Get(nameof(Body));
    public static string BodyHelp => Get(nameof(BodyHelp));
    public static string Headers => Get(nameof(Headers));
    public static string HeaderName => Get(nameof(HeaderName));
    public static string HeaderValue => Get(nameof(HeaderValue));
    public static string HeaderValueSaved => Get(nameof(HeaderValueSaved));
    public static string AddHeader => Get(nameof(AddHeader));
    public static string RemoveHeader => Get(nameof(RemoveHeader));
    public static string SaveAndTest => Get(nameof(SaveAndTest));
    public static string InvalidInput => Get(nameof(InvalidInput));
    public static string LoadError => Get(nameof(LoadError));
    public static string TestOk => Get(nameof(TestOk));
    public static string TestFailed => Get(nameof(TestFailed));
    public static string SelectFirst => Get(nameof(SelectFirst));
    public static string SampleTitle => Get(nameof(SampleTitle));
    public static string SampleArtist => Get(nameof(SampleArtist));

    private static string Get(string name) => Resources.GetString(name)!;
}
