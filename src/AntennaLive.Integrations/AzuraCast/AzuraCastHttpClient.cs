using System.Net;
using System.Net.Http.Headers;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Client réel AzuraCast : Now Playing (AZC-02, AZC-06), grille (AZC-05) et titre du direct (AZC-04). Mêmes garde-fous
/// que OnAir-Desk (ADR-27) : HTTPS validé par Windows, adresses privées ou de bouclage, ni redirection ni proxy. Réponse
/// plafonnée, clé dans <c>X-API-Key</c> seulement, jamais dans l'adresse.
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

    // Assez d'entrées pour atteindre le prochain créneau de DJ derrière plusieurs playlists.
    internal static Uri ScheduleUri(Uri endpoint, string station) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/schedule?rows=" + ScheduleRows);

    internal static Uri MetadataUri(Uri endpoint, string station) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/nowplaying/update");

    internal const int ScheduleRows = 20;

    public async Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey,
        CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station))
            return new(AzuraCastFetchStatus.InvalidResponse);
        using var request = Request(HttpMethod.Get, NowPlayingUri(endpoint, station), apiKey);
        var (status, body) = await SendAsync(endpoint, request, cancellationToken).ConfigureAwait(false);
        if (status != AzuraCastFetchStatus.Ok)
            return new(status);
        return body is not null && AzuraCastNowPlayingParser.Parse(body) is { } nowPlaying
            ? AzuraCastFetch.Success(nowPlaying)
            : new(AzuraCastFetchStatus.InvalidResponse);
    }

    public async Task<AzuraCastSchedule> GetScheduleAsync(Uri endpoint, string station, string? apiKey,
        CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station))
            return new(AzuraCastFetchStatus.InvalidResponse);
        using var request = Request(HttpMethod.Get, ScheduleUri(endpoint, station), apiKey);
        var (status, body) = await SendAsync(endpoint, request, cancellationToken).ConfigureAwait(false);
        if (status != AzuraCastFetchStatus.Ok)
            return new(status);
        return body is not null && AzuraCastScheduleParser.Parse(body) is { } entries
            ? AzuraCastSchedule.Success(entries)
            : new(AzuraCastFetchStatus.InvalidResponse);
    }

    /// <summary>
    /// Champs <c>title</c> et <c>artist</c> en formulaire : AzuraCast les transmet à Liquidsoap (<c>custom_metadata</c>).
    /// ⚠️ Noms de champs et effet sur un DJ connecté non documentés par AzuraCast, à valider sur une vraie instance.
    /// </summary>
    public async Task<AzuraCastFetchStatus> UpdateMetadataAsync(Uri endpoint, string station, string apiKey,
        LiveMetadata metadata, CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station) || string.IsNullOrEmpty(apiKey) || metadata.IsEmpty)
            return AzuraCastFetchStatus.InvalidResponse;
        using var request = Request(HttpMethod.Post, MetadataUri(endpoint, station), apiKey);
        request.Content = new FormUrlEncodedContent([new("title", metadata.Title), new("artist", metadata.Artist)]);
        return (await SendAsync(endpoint, request, cancellationToken).ConfigureAwait(false)).Status;
    }

    private static HttpRequestMessage Request(HttpMethod method, Uri uri, string? apiKey)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(apiKey))
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, apiKey);
        return request;
    }

    private async Task<(AzuraCastFetchStatus Status, byte[]? Body)> SendAsync(Uri endpoint, HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await ClientFor(endpoint)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var status = StatusOf(response.StatusCode);
            if (status != AzuraCastFetchStatus.Ok)
                return (status, null);
            return (AzuraCastFetchStatus.Ok, await ReadBoundedAsync(response.Content, cancellationToken).ConfigureAwait(false));
        }
        catch (HttpRequestException)
        {
            return (AzuraCastFetchStatus.Unreachable, null);
        }
    }

    internal static AzuraCastFetchStatus StatusOf(HttpStatusCode code) => code switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AzuraCastFetchStatus.Unauthorized,
        HttpStatusCode.NotFound => AzuraCastFetchStatus.NotFound,
        >= HttpStatusCode.InternalServerError => AzuraCastFetchStatus.ServerError,
        HttpStatusCode.OK => AzuraCastFetchStatus.Ok,
        _ => AzuraCastFetchStatus.InvalidResponse
    };

    internal static async Task<byte[]?> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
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
