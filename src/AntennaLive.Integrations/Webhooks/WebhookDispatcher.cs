using System.Net.Http.Headers;
using System.Text;

namespace AntennaLive.Integrations.Webhooks;

/// <summary>
/// Envoi des webhooks (demande PO sur OAD-03). Jamais bloquant : <see cref="Dispatch"/> rend la main tout de suite, chaque
/// envoi a un délai court, au plus quatre partent en même temps (les suivants sont abandonnés et journalisés). Le journal
/// ne reçoit que le nom de la règle, l'événement et le code HTTP ou le type d'erreur : jamais l'adresse, les en-têtes
/// ni le corps.
/// </summary>
public sealed class WebhookDispatcher(Func<IReadOnlyList<WebhookRule>> rules, Action<string> log, TimeProvider time,
    HttpClient? client = null) : IDisposable
{
    private const int MaxConcurrent = 4;
    private readonly SemaphoreSlim gate = new(MaxConcurrent);
    private readonly HttpClient http = client ?? WebhookNetwork.CreateClient();
    private readonly bool ownsClient = client is null;

    public void Dispatch(WebhookPayload payload) => _ = DispatchAsync(payload, CancellationToken.None);

    internal Task DispatchAsync(WebhookPayload payload, CancellationToken token)
    {
        List<WebhookRule> matching;
        try
        {
            matching = [.. rules().Where(r => r.Enabled && r.Event == payload.Event)];
        }
        catch (Exception error)
        {
            log($"Webhooks : règles illisibles ({error.GetType().Name}).");
            return Task.CompletedTask;
        }
        return Task.WhenAll(matching.Select(rule => Task.Run(() => RunAsync(rule, payload, token), CancellationToken.None)));
    }

    private async Task RunAsync(WebhookRule rule, WebhookPayload payload, CancellationToken token)
    {
        if (!gate.Wait(0, CancellationToken.None))
        {
            log($"Webhook « {rule.Name} » ({WebhookRules.Code(payload.Event)}) abandonné : trop d'envois en cours.");
            return;
        }
        try
        {
            var result = await SendAsync(rule, payload, token).ConfigureAwait(false);
            log($"Webhook « {rule.Name} » ({WebhookRules.Code(payload.Event)}) : " +
                (result.Status is { } status ? $"HTTP {status}" : result.Error));
        }
        finally { gate.Release(); }
    }

    /// <summary>Envoi d'une règle ; aussi utilisé par le bouton Tester de l'écran de réglage. Ne lève pas d'exception.</summary>
    public async Task<WebhookResult> SendAsync(WebhookRule rule, WebhookPayload payload, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(WebhookNetwork.Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            using var request = BuildRequest(rule, payload);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);
            return new WebhookResult(response.IsSuccessStatusCode, (int)response.StatusCode, null);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return new WebhookResult(false, null, "délai dépassé");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error)
        {
            return new WebhookResult(false, null, error.GetType().Name);
        }
    }

    internal static HttpRequestMessage BuildRequest(WebhookRule rule, WebhookPayload payload)
    {
        var request = new HttpRequestMessage(new HttpMethod(rule.Method), rule.Url);
        string mediaType = rule.Headers.FirstOrDefault(h => h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            ?.Value ?? "application/json";
        if (rule.Method != "GET")
        {
            request.Content = new StringContent(WebhookTemplate.Render(rule.Body, payload), Encoding.UTF8);
            var type = MediaTypeHeaderValue.TryParse(mediaType, out var parsed) ? parsed : new MediaTypeHeaderValue("application/json");
            type.CharSet ??= "utf-8";
            request.Content.Headers.ContentType = type;
        }
        foreach (var header in rule.Headers.Where(h => !h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
            request.Headers.TryAddWithoutValidation(header.Name, header.Value);
        return request;
    }

    public void Dispose()
    {
        gate.Dispose();
        if (ownsClient)
            http.Dispose();
    }
}
