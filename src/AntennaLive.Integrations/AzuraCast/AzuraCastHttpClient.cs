using System.Net;
using System.Net.Http.Headers;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Client réel du Now Playing AzuraCast (AZC-02, AZC-06). Mêmes garde-fous que OnAir-Desk (ADR-27) : HTTPS validé par
/// Windows, adresses privées ou de bouclage, ni redirection ni proxy. Réponse plafonnée, clé dans <c>X-API-Key</c> seulement.
/// </summary>
public sealed class AzuraCastHttpClient : IAzuraCastClient, IDisposable
{
    internal const int MaxResponseBytes = 256 * 1024;
    internal const string ApiKeyHeader = "X-API-Key";

    private readonly Func<Uri, HttpClient> createClient;
    private readonly Lock gate = new();
    private Uri? clientEndpoint;
    private HttpClient? client;

    public AzuraCastHttpClient() : this(OnAirDeskNetwork.CreateClient)
    {
    }

    // Les tests injectent un client sans réseau.
    internal AzuraCastHttpClient(Func<Uri, HttpClient> createClient) => this.createClient = createClient;

    /// <summary>Identifiant court de station (lettres, chiffres, tiret bas, tiret) ou identifiant numérique.</summary>
    public static bool IsStation(string? station) =>
        station is { Length: > 0 and <= 100 } && station.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    internal static Uri NowPlayingUri(Uri endpoint, string station) =>
        new(endpoint, "/api/nowplaying/" + Uri.EscapeDataString(station));

    public async Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey,
        CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station))
            return new(AzuraCastFetchStatus.InvalidResponse);

        using var request = new HttpRequestMessage(HttpMethod.Get, NowPlayingUri(endpoint, station));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, apiKey);
        try
        {
            using var response = await ClientFor(endpoint)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    return new(AzuraCastFetchStatus.Unauthorized);
                case HttpStatusCode.NotFound:
                    return new(AzuraCastFetchStatus.NotFound);
                case >= HttpStatusCode.InternalServerError:
                    return new(AzuraCastFetchStatus.ServerError);
                case not HttpStatusCode.OK:
                    return new(AzuraCastFetchStatus.InvalidResponse);
            }

            var body = await ReadBoundedAsync(response.Content, cancellationToken).ConfigureAwait(false);
            return body is not null && AzuraCastNowPlayingParser.Parse(body) is { } nowPlaying
                ? AzuraCastFetch.Success(nowPlaying)
                : new(AzuraCastFetchStatus.InvalidResponse);
        }
        catch (HttpRequestException)
        {
            return new(AzuraCastFetchStatus.Unreachable);
        }
    }

    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaxResponseBytes)
            return null;
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxResponseBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private HttpClient ClientFor(Uri endpoint)
    {
        lock (gate)
        {
            if (client is null || clientEndpoint != endpoint)
            {
                client?.Dispose();
                client = createClient(endpoint);
                clientEndpoint = endpoint;
            }
            return client;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            client?.Dispose();
            client = null;
        }
    }
}
