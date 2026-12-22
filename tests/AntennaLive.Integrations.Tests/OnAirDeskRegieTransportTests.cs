using System.Net;
using System.Text;
using System.Text.Json;
using AntennaLive.Integrations.OnAirDesk;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class OnAirDeskRegieTransportTests
{
    private static readonly Uri Endpoint = new("https://192.168.1.12");

    private const string Message = """
        {"id":"5b0e6a1c","kind":"order","text":"Conclus","urgent":true,"byName":"Paul",
         "sentAt":"2026-12-22T08:00:00.000Z","remainingMs":240000,"seen":false}
        """;

    private static string Body(string message, int version = 1) =>
        $$$"""{"version":{{{version}}},"message":{{{message}}},"seenAllowed":true,"liners":[{"id":"station","text":"Radio Test"}]}""";

    [Fact]
    public async Task ReadsTheMessageAndTheLinersWithTheToken()
    {
        var handler = new Answer(HttpStatusCode.OK, Body(Message));
        using var transport = Create(handler);

        var regie = await transport.ReadRegieAsync(Endpoint, "jeton", default);

        Assert.Equal("https://192.168.1.12/api/connectors/antennalive/regie", handler.Uri);
        Assert.Equal("Bearer jeton", handler.Authorization);
        Assert.Equal("Conclus", regie!.Message!.Text);
        Assert.Equal(240_000, regie.Message.RemainingMs);
        Assert.True(regie.SeenAllowed);
        Assert.Equal("Radio Test", Assert.Single(regie.Liners).Text);
    }

    [Fact]
    public async Task OlderServerWithoutTheRouteIsReportedAsNull()
    {
        using var transport = Create(new Answer(HttpStatusCode.NotFound, """{"error":"not_found"}"""));

        Assert.Null(await transport.ReadRegieAsync(Endpoint, "jeton", default));
    }

    [Theory]
    [InlineData("\"order\"", "\"autre\"")]
    [InlineData("240000", "0")]
    [InlineData("\"Conclus\"", "\"\"")]
    [InlineData("\"seen\":false", "\"seen\":false,\"inconnu\":1")]
    public async Task RejectsAnAnswerOutsideTheContract(string value, string replacement)
    {
        using var transport = Create(new Answer(HttpStatusCode.OK, Body(Message.Replace(value, replacement, StringComparison.Ordinal))));

        await Assert.ThrowsAsync<JsonException>(() => transport.ReadRegieAsync(Endpoint, "jeton", default));
    }

    [Fact]
    public async Task RejectsAnUnknownVersion()
    {
        using var transport = Create(new Answer(HttpStatusCode.OK, Body("null", 2)));

        await Assert.ThrowsAsync<JsonException>(() => transport.ReadRegieAsync(Endpoint, "jeton", default));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, OnAirDeskSeenResult.Accepted)]
    [InlineData(HttpStatusCode.NotFound, OnAirDeskSeenResult.Gone)]
    [InlineData(HttpStatusCode.Forbidden, OnAirDeskSeenResult.Disabled)]
    [InlineData(HttpStatusCode.TooManyRequests, OnAirDeskSeenResult.Retry)]
    [InlineData(HttpStatusCode.InternalServerError, OnAirDeskSeenResult.Retry)]
    public async Task SendsTheAcknowledgementAndMapsTheAnswer(HttpStatusCode status, OnAirDeskSeenResult expected)
    {
        var handler = new Answer(status, "");
        using var transport = Create(handler);

        Assert.Equal(expected, await transport.MarkSeenAsync(Endpoint, "jeton", "5b0e6a1c", default));
        Assert.Equal("https://192.168.1.12/api/connectors/antennalive/regie/seen", handler.Uri);
        Assert.Equal("""{"id":"5b0e6a1c"}""", handler.Sent);
    }

    private static OnAirDeskHttpTransport Create(HttpMessageHandler handler) =>
        new(TimeProvider.System, _ => new HttpClient(handler, disposeHandler: false));

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Uri { get; private set; }
        public string? Authorization { get; private set; }
        public string? Sent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri!.AbsoluteUri;
            Authorization = request.Headers.Authorization!.ToString();
            if (request.Content is not null)
                Sent = await request.Content.ReadAsStringAsync(cancellationToken);
            return new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
