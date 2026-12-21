using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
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

    // Pages de la médiathèque : assez grandes pour peu de requêtes, assez petites pour rester sous le plafond de réponse.
    internal const int MediaPageSize = 500;
    internal const int MaxMediaResponseBytes = 8 * 1024 * 1024;

    internal static Uri MediaUri(Uri endpoint, string station, int page) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/files?per_page=" + MediaPageSize + "&page=" + page);

    internal static Uri PlayUri(Uri endpoint, string station, long remoteId) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/file/" + remoteId + "/play");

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

    public async Task<AzuraCastMediaPage> GetMediaPageAsync(Uri endpoint, string station, string? apiKey, int page,
        CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station) || page is < 1 or > AzuraCastMediaParser.MaxPages)
            return new(AzuraCastFetchStatus.InvalidResponse);
        using var request = Request(HttpMethod.Get, MediaUri(endpoint, station, page), apiKey);
        var (status, body) = await SendAsync(endpoint, request, cancellationToken, MaxMediaResponseBytes).ConfigureAwait(false);
        if (status != AzuraCastFetchStatus.Ok)
            return new(status);
        return body is not null && AzuraCastMediaParser.Parse(body) is { } parsed
            ? parsed
            : new(AzuraCastFetchStatus.InvalidResponse);
    }

    /// <summary>
    /// Copie le fichier par morceaux : jamais entier en mémoire. Plafond dépassé (annoncé ou constaté) : réponse invalide, la
    /// copie partielle reste à jeter par l'appelant.
    /// </summary>
    public async Task<AzuraCastFetchStatus> DownloadMediaAsync(Uri endpoint, string station, string? apiKey, long remoteId,
        Stream destination, long maxBytes, CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station) || remoteId <= 0)
            return AzuraCastFetchStatus.InvalidResponse;
        using var request = Request(HttpMethod.Get, PlayUri(endpoint, station, remoteId), apiKey);
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));
        try
        {
            using var response = await ClientFor(endpoint)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var status = StatusOf(response.StatusCode);
            if (status != AzuraCastFetchStatus.Ok)
                return status;
            if (response.Content.Headers.ContentLength > maxBytes)
                return AzuraCastFetchStatus.InvalidResponse;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var chunk = new byte[64 * 1024];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes)
                    return AzuraCastFetchStatus.InvalidResponse;
                await destination.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
            return total > 0 ? AzuraCastFetchStatus.Ok : AzuraCastFetchStatus.InvalidResponse;
        }
        catch (HttpRequestException)
        {
            return AzuraCastFetchStatus.Unreachable;
        }
    }

    internal static Uri UploadUri(Uri endpoint, string station) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/files/upload");

    internal static Uri FileUri(Uri endpoint, string station, long remoteId) =>
        new(endpoint, "/api/station/" + Uri.EscapeDataString(station) + "/file/" + remoteId);

    /// <summary>
    /// Formulaire multipart au protocole Flow.js (<c>FlowUploadAction</c> et <c>Service/Flow</c> d'AzuraCast, branche main,
    /// relevés le 2026-12-21). Un fichier refusé répond 200 avec <c>success</c> à faux ; 204 = morceaux manquants.
    /// </summary>
    public async Task<AzuraCastUploadStatus> UploadChunkAsync(Uri endpoint, string station, string apiKey,
        AzuraCastUploadChunk chunk, CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station) || string.IsNullOrEmpty(apiKey) ||
            chunk.Number < 1 || chunk.Number > chunk.Total || chunk.Data.IsEmpty)
            return AzuraCastUploadStatus.InvalidResponse;
        using var request = Request(HttpMethod.Post, UploadUri(endpoint, station), apiKey);
        var form = new MultipartFormDataContent();
        request.Content = form;
        Field(form, "currentDirectory", chunk.Directory);
        Field(form, "flowChunkNumber", chunk.Number);
        Field(form, "flowTotalChunks", chunk.Total);
        Field(form, "flowChunkSize", chunk.ChunkSize);
        Field(form, "flowCurrentChunkSize", chunk.Data.Length);
        Field(form, "flowTotalSize", chunk.TotalSize);
        Field(form, "flowIdentifier", chunk.Identifier);
        Field(form, "flowFilename", chunk.FileName);
        Field(form, "flowRelativePath", chunk.FileName);
        var data = new ReadOnlyMemoryContent(chunk.Data);
        data.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(data, "file", chunk.FileName);

        var (status, body) = await SendAsync(endpoint, request, cancellationToken).ConfigureAwait(false);
        if (status != AzuraCastFetchStatus.Ok)
            return UploadStatusOf(status);
        return body is not null && IsRefusal(body) ? AzuraCastUploadStatus.Rejected : AzuraCastUploadStatus.Ok;
    }

    public async Task<AzuraCastFetchStatus> UpdateMediaTagsAsync(Uri endpoint, string station, string apiKey, long remoteId,
        AzuraCastTags tags, CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsStation(station) || string.IsNullOrEmpty(apiKey) || remoteId <= 0)
            return AzuraCastFetchStatus.InvalidResponse;
        using var request = Request(HttpMethod.Put, FileUri(endpoint, station, remoteId), apiKey);
        var fields = new Dictionary<string, string> { ["title"] = tags.Title };
        if (tags.Artist is { Length: > 0 } artist)
            fields["artist"] = artist;
        if (tags.Album is { Length: > 0 } album)
            fields["album"] = album;
        if (tags.Genre is { Length: > 0 } genre)
            fields["genre"] = genre;
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(fields));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return (await SendAsync(endpoint, request, cancellationToken).ConfigureAwait(false)).Status;
    }

    private static void Field(MultipartFormDataContent form, string name, object value) =>
        form.Add(new StringContent(Convert.ToString(value, CultureInfo.InvariantCulture)!), name);

    private static AzuraCastUploadStatus UploadStatusOf(AzuraCastFetchStatus status) => status switch
    {
        AzuraCastFetchStatus.Unauthorized => AzuraCastUploadStatus.Unauthorized,
        AzuraCastFetchStatus.NotFound => AzuraCastUploadStatus.NotFound,
        AzuraCastFetchStatus.ServerError => AzuraCastUploadStatus.ServerError,
        AzuraCastFetchStatus.Unreachable => AzuraCastUploadStatus.Unreachable,
        _ => AzuraCastUploadStatus.InvalidResponse
    };

    // Un morceau intermédiaire répond sans corps : seul un « success » explicitement faux est un refus.
    private static bool IsRefusal(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.False;
        }
        catch (JsonException)
        {
            return false;
        }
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
        CancellationToken cancellationToken, int maxBytes = MaxResponseBytes)
    {
        try
        {
            using var response = await ClientFor(endpoint)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var status = StatusOf(response.StatusCode);
            if (status != AzuraCastFetchStatus.Ok)
                return (status, null);
            return (AzuraCastFetchStatus.Ok, await ReadBoundedAsync(response.Content, cancellationToken, maxBytes).ConfigureAwait(false));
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

    internal static async Task<byte[]?> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken,
        int maxBytes = MaxResponseBytes)
    {
        if (content.Headers.ContentLength > maxBytes)
            return null;
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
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
