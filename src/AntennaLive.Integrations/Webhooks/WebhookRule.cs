using System.Text.RegularExpressions;

namespace AntennaLive.Integrations.Webhooks;

public enum WebhookEvent { MicOn, MicOff, TrackStarted, LiveChanged }

public sealed record WebhookHeader(string Name, string Value);

public sealed record WebhookRule(Guid Id, string Name, bool Enabled, WebhookEvent Event, string Method, Uri Url,
    string Body, IReadOnlyList<WebhookHeader> Headers);

public sealed record WebhookPayload(WebhookEvent Event, DateTimeOffset Time, string Title = "", string Artist = "", bool? Live = null);

public sealed record WebhookResult(bool Delivered, int? Status, string? Error);

public static partial class WebhookRules
{
    public const int MaxRules = 20;
    public const int MaxHeaders = 10;
    public const int MaxBody = 4096;
    public const int MaxName = 80;
    public const int MaxHeaderValue = 2048;
    public static readonly IReadOnlyList<string> Methods = ["POST", "PUT", "GET"];

    private static readonly HashSet<string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "Upgrade", "TE", "Trailer", "Expect",
        "Proxy-Authorization", "Proxy-Connection", "Keep-Alive"
    };

    [GeneratedRegex("^[!#$%&'*+\\-.^_`|~0-9A-Za-z]{1,64}$")]
    private static partial Regex HeaderName();

    public static string Code(WebhookEvent webhookEvent) => webhookEvent switch
    {
        WebhookEvent.MicOn => "mic.on",
        WebhookEvent.MicOff => "mic.off",
        WebhookEvent.TrackStarted => "track.started",
        WebhookEvent.LiveChanged => "live.changed",
        _ => throw new ArgumentOutOfRangeException(nameof(webhookEvent))
    };

    public static bool IsValidHeader(WebhookHeader header) =>
        HeaderName().IsMatch(header.Name) && !Forbidden.Contains(header.Name) &&
        !header.Name.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) &&
        header.Value.Length is > 0 and <= MaxHeaderValue && !header.Value.Any(char.IsControl);

    public static bool IsValid(WebhookRule rule) =>
        rule.Id != Guid.Empty && !string.IsNullOrWhiteSpace(rule.Name) && rule.Name.Length <= MaxName &&
        Enum.IsDefined(rule.Event) && Methods.Contains(rule.Method) &&
        WebhookNetwork.IsTarget(rule.Url) && rule.Body.Length <= MaxBody &&
        rule.Headers.Count <= MaxHeaders && rule.Headers.All(IsValidHeader) &&
        rule.Headers.Select(h => h.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == rule.Headers.Count;

    public static bool IsValid(IReadOnlyList<WebhookRule> rules) =>
        rules.Count <= MaxRules && rules.All(IsValid) && rules.Select(r => r.Id).Distinct().Count() == rules.Count;
}
