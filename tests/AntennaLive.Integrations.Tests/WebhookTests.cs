using System.Net;
using AntennaLive.Integrations.Webhooks;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class WebhookTests
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 17, 10, 30, 0, TimeSpan.FromHours(1));

    private static WebhookRule Rule(WebhookEvent webhookEvent = WebhookEvent.MicOn, string method = "POST",
        string url = "http://192.168.1.50:8080/hook?key=secret-in-url", string body = "", bool enabled = true,
        params WebhookHeader[] headers) =>
        new(Guid.NewGuid(), "Voyant porte", enabled, webhookEvent, method, new Uri(url), body, headers);

    [Theory]
    [InlineData("http://192.168.1.5/x", true)]
    [InlineData("https://hue.studio/api?token=1", true)]
    [InlineData("http://[fd00::7]/x", true)]
    [InlineData("http://127.0.0.1:9000", true)]
    [InlineData("http://8.8.8.8/x", false)]
    [InlineData("https://[2001:4860::7]/x", false)]
    [InlineData("ftp://192.168.1.5/x", false)]
    [InlineData("http://user:pass@192.168.1.5/x", false)]
    [InlineData("http://192.168.1.5/x#fragment", false)]
    public void TargetMustBeAnInternalHttpAddress(string address, bool expected) =>
        Assert.Equal(expected, WebhookNetwork.IsTarget(new Uri(address)));

    [Theory]
    [InlineData("X-Api-Key", "valeur", true)]
    [InlineData("Authorization", "Bearer abc", true)]
    [InlineData("Host", "evil", false)]
    [InlineData("content-length", "5", false)]
    [InlineData("Proxy-Authorization", "x", false)]
    [InlineData("Mauvais Nom", "x", false)]
    [InlineData("X-Test", "ligne1\r\nX-Injecte: oui", false)]
    [InlineData("X-Test", "", false)]
    public void HeadersAreValidated(string name, string value, bool expected) =>
        Assert.Equal(expected, WebhookRules.IsValidHeader(new WebhookHeader(name, value)));

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public void LiveTemplateCarriesTheOperatorState(bool live, string expected)
    {
        var payload = new WebhookPayload(WebhookEvent.LiveChanged, Moment, Live: live);
        Assert.Equal("live.changed:" + expected, WebhookTemplate.Render("{{event}}:{{live}}", payload));
    }

    [Fact]
    public void RuleIsRejectedWhenTargetIsPublicOrHeadersRepeat()
    {
        Assert.True(WebhookRules.IsValid(Rule()));
        Assert.False(WebhookRules.IsValid(Rule(url: "https://8.8.8.8/hook")));
        Assert.False(WebhookRules.IsValid(Rule(method: "DELETE")));
        Assert.False(WebhookRules.IsValid(Rule(headers: [new("X-A", "1"), new("x-a", "2")])));
    }

    [Fact]
    public void TemplateEscapesValuesForJsonAndReplacesInOnePass()
    {
        var payload = new WebhookPayload(WebhookEvent.TrackStarted, Moment, "Titre \"guillemets\" é", "{{title}}");

        string body = WebhookTemplate.Render("""{"e":"{{event}}","t":"{{title}}","a":"{{artist}}","h":"{{time}}","x":"{{inconnu}}"}""", payload);

        Assert.Equal("""{"e":"track.started","t":"Titre \"guillemets\" é","a":"{{title}}","h":"2026-12-17T09:30:00.000Z","x":"{{inconnu}}"}""", body);
        using var json = System.Text.Json.JsonDocument.Parse(body);
        Assert.Equal("{{title}}", json.RootElement.GetProperty("a").GetString());
    }

    [Fact]
    public async Task OnlyEnabledRulesOfTheEventAreSentWithMethodHeadersAndBody()
    {
        var handler = new Recorder();
        var logs = new List<string>();
        var rules = new[]
        {
            Rule(body: """{"e":"{{event}}"}""", headers: [new("X-Api-Key", "cle-secrete"), new("Content-Type", "application/vnd.test+json")]),
            Rule(WebhookEvent.MicOff),
            Rule(enabled: false),
            Rule(method: "GET")
        };
        using var dispatcher = Create(handler, logs, rules);

        await dispatcher.DispatchAsync(new WebhookPayload(WebhookEvent.MicOn, Moment), default);

        Assert.Equal(2, handler.Requests.Count);
        var post = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.Equal("""{"e":"mic.on"}""", post.Body);
        Assert.Equal("cle-secrete", post.ApiKey);
        Assert.Equal("application/vnd.test+json; charset=utf-8", post.ContentType);
        var get = handler.Requests.Single(r => r.Method == HttpMethod.Get);
        Assert.Equal("", get.Body);
    }

    [Fact]
    public async Task LogsNeverContainAddressHeadersOrBody()
    {
        var handler = new Recorder { Status = HttpStatusCode.InternalServerError };
        var logs = new List<string>();
        using var dispatcher = Create(handler, logs, [Rule(body: "corps-secret", headers: [new("X-Api-Key", "cle-secrete")])]);

        await dispatcher.DispatchAsync(new WebhookPayload(WebhookEvent.MicOn, Moment), default);

        string journal = string.Join('\n', logs);
        Assert.Contains("Voyant porte", journal);
        Assert.Contains("HTTP 500", journal);
        Assert.DoesNotContain("192.168.1.50", journal);
        Assert.DoesNotContain("secret-in-url", journal);
        Assert.DoesNotContain("cle-secrete", journal);
        Assert.DoesNotContain("corps-secret", journal);
    }

    [Fact]
    public async Task UnreachableTargetDoesNotThrowAndIsLoggedByErrorType()
    {
        var logs = new List<string>();
        using var dispatcher = Create(new Recorder { Fail = true }, logs, [Rule()]);

        await dispatcher.DispatchAsync(new WebhookPayload(WebhookEvent.MicOn, Moment), default);

        Assert.Contains("HttpRequestException", string.Join('\n', logs));
    }

    [Fact]
    public async Task SlowTargetIsCutAtTheTimeout()
    {
        var logs = new List<string>();
        using var dispatcher = new WebhookDispatcher(() => [Rule()], logs.Add, new ExpiredTimeout(),
            new HttpClient(new Recorder { Hang = true }));

        var result = await dispatcher.SendAsync(Rule(), new WebhookPayload(WebhookEvent.MicOn, Moment), default);

        Assert.False(result.Delivered);
        Assert.Equal("délai dépassé", result.Error);
    }

    [Fact]
    public async Task BrokenRuleSourceIsLoggedAndNeverThrows()
    {
        var logs = new List<string>();
        using var dispatcher = new WebhookDispatcher(() => throw new InvalidOperationException(), logs.Add, TimeProvider.System,
            new HttpClient(new Recorder()));

        await dispatcher.DispatchAsync(new WebhookPayload(WebhookEvent.MicOn, Moment), default);

        Assert.Contains("InvalidOperationException", Assert.Single(logs));
    }

    private static WebhookDispatcher Create(Recorder handler, List<string> logs, WebhookRule[] rules) =>
        new(() => rules, message => { lock (logs) logs.Add(message); }, TimeProvider.System, new HttpClient(handler));

    private sealed record Seen(HttpMethod Method, string Body, string? ApiKey, string? ContentType);

    private sealed class Recorder : HttpMessageHandler
    {
        private readonly List<Seen> requests = [];
        public IReadOnlyList<Seen> Requests { get { lock (requests) return [.. requests]; } }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        public bool Fail { get; init; }
        public bool Hang { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Hang)
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            if (Fail)
                throw new HttpRequestException("refusé");
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(token);
            string? key = request.Headers.TryGetValues("X-Api-Key", out var values) ? values.Single() : null;
            lock (requests)
                requests.Add(new Seen(request.Method, body, key, request.Content?.Headers.ContentType?.ToString()));
            return new HttpResponseMessage(Status);
        }
    }

    // Les minuteries expirent tout de suite : le délai de trois secondes est atteint sans attendre.
    private sealed class ExpiredTimeout : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, Timeout.InfiniteTimeSpan);
    }
}
