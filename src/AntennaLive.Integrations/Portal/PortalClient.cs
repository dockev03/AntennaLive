using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

/// <summary>Issue d'un appel au portail.</summary>
public enum PortalCall
{
    Ok,
    NotModified,
    /// <summary>Jeton inconnu ou révoqué : une nouvelle association est nécessaire.</summary>
    Unauthorized,
    PairingInvalid,
    TooManyAttempts,
    /// <summary>Réseau, certificat, délai, ou réponse inattendue : nouvel essai plus tard.</summary>
    Failed,
    /// <summary>Aucune réponse à un envoi : réseau, certificat ou délai.</summary>
    Unreachable,
    /// <summary>400 à un envoi : définitif.</summary>
    Invalid,
    /// <summary>409 : même événement déjà reçu avec un autre corps, définitif.</summary>
    Conflict,
    /// <summary>422 : l'heure du passage est trop loin dans le futur.</summary>
    ClockSkew,
    /// <summary>404 à un envoi : le portail ne connaît pas ou plus la ressource.</summary>
    NotFound
}

/// <summary>Passage réel (POR-05). Les heures sont à la milliseconde : un renvoi porte exactement le même corps.</summary>
public sealed record PortalPlay(Guid EventId, DateTimeOffset StartedAt, DateTimeOffset EndedAt, string? PlanItemId,
    string? MediaId, int? MediaPosition, string? Title, string? Artist, string? Isrc, string Source);

public sealed record PortalNowPlaying(string Title, string Artist, DateTimeOffset StartedAt);

/// <summary>État du studio (POR-06).</summary>
public sealed record PortalState(bool Live, bool MicOpen, long PlanRevision, int MissingMedia, int PendingPlays,
    PortalNowPlaying? NowPlaying, IReadOnlyList<Guid>? KeptItems = null);

/// <summary>Marqueur posé par l'animateur (POR-15). L'heure est à la milliseconde : un renvoi porte le même corps.</summary>
public sealed record PortalMarker(Guid EventId, DateTimeOffset At, string? Label);

public sealed record PortalPairing(string Token, string Name, string Kind)
{
    public const string AntennaLiveKind = "antenna_live";

    public override string ToString() => $"{Name} ({Kind})"; // Le jeton ne doit atteindre aucun journal.
}

public sealed record PortalHello(DateTimeOffset ServerTime, string StationName);

/// <param name="ClockOffset">Heure du serveur moins heure du PC, au milieu de l'aller-retour : négatif si le PC avance.</param>
public sealed record PortalHelloResult(PortalCall Status, PortalHello? Hello = null, TimeSpan ClockOffset = default);

public sealed record PortalPlanResult(PortalCall Status, byte[]? Body = null, string? ETag = null);

public sealed record PortalPairResult(PortalCall Status, PortalPairing? Pairing = null);

/// <summary>Période de l'archive de l'antenne (PIL-04 côté portail).</summary>
public sealed record PortalPeriod(DateTimeOffset Start, DateTimeOffset End);

/// <param name="Oldest">Nul avec <paramref name="Newest"/> quand l'archive est vide.</param>
/// <param name="Spans">Périodes lisibles d'un seul tenant dans la période demandée.</param>
/// <param name="Fallbacks">Périodes où le flux ne portait que le message de repli : son gardé, mais ce n'est pas l'antenne.</param>
public sealed record PortalArchive(DateTimeOffset? Oldest, DateTimeOffset? Newest, IReadOnlyList<PortalPeriod> Spans,
    IReadOnlyList<PortalPeriod> Fallbacks);

public sealed record PortalArchiveResult(PortalCall Status, PortalArchive? Archive = null);

/// <summary>Réponse de <c>GET /media/{id}</c>, à fermer après lecture.</summary>
public sealed class PortalDownload(HttpResponseMessage? response, Stream? content) : IDisposable
{
    public PortalCall Status { get; init; }
    /// <summary>Vrai pour un 206 : la suite du fichier partiel. Faux : le fichier entier.</summary>
    public bool Partial { get; init; }
    /// <summary>Extension déduite du <c>Content-Type</c> ; nulle pour un format inconnu.</summary>
    public string? Extension { get; init; }
    public Stream Content => content ?? Stream.Null;

    public void Dispose()
    {
        content?.Dispose();
        response?.Dispose();
    }
}

/// <summary>Adresse du portail : HTTPS public ou privé, certificat validé normalement, sans option pour l'ignorer.</summary>
public static class PortalAddress
{
    public static Uri? Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!text.EndsWith('/'))
            text += "/";
        return Uri.TryCreate(text, UriKind.Absolute, out var address) && IsValid(address) ? address : null;
    }

    public static bool IsValid(Uri address) =>
        address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.Host.Length > 0 &&
        address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0 &&
        address.AbsolutePath.EndsWith('/');
}

/// <summary>
/// Client du contrat studio-v1 d'AzuraPortail. Connecteur distinct de celui d'OnAir-Desk, réservé au réseau interne.
/// Les redirections sont refusées pour que le jeton ne parte jamais ailleurs.
/// </summary>
public sealed class PortalClient : IDisposable
{
    private const string Prefix = "api/studio/v1/";
    private const int MaxJsonBytes = 8 * 1024 * 1024;
    /// <summary>Bien au-delà d'une heure de MP3 à 320 kbit/s.</summary>
    private const long MaxArchiveBytes = 256 * 1024 * 1024;
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient http;
    private readonly TimeProvider time;

    public PortalClient() : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }, TimeProvider.System)
    { }

    public PortalClient(HttpMessageHandler handler, TimeProvider time)
    {
        this.time = time;
        http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public async Task<PortalPairResult> PairAsync(Uri address, string code, string version, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, Prefix + "pair"))
        {
            Content = new StringContent(JsonSerializer.Serialize(new { code, version }), Encoding.UTF8, "application/json")
        };
        var (status, body, _) = await JsonAsync(request, token).ConfigureAwait(false);
        if (body is null)
            return new(status);
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            return root.GetProperty("token").GetString() is { Length: > 0 } secret && secret.All(c => c is > ' ' and < '\x7f')
                ? new(PortalCall.Ok, new(secret, root.GetProperty("name").GetString() ?? "",
                    root.GetProperty("kind").GetString() ?? ""))
                : new(PortalCall.Failed);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new(PortalCall.Failed);
        }
    }

    public async Task<PortalHelloResult> HelloAsync(Uri address, string secret, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address, "hello", secret);
        var sent = time.GetUtcNow();
        long started = time.GetTimestamp();
        var (status, body, _) = await JsonAsync(request, token).ConfigureAwait(false);
        var middle = sent + time.GetElapsedTime(started) / 2;
        if (body is null)
            return new(status);
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var server = root.GetProperty("serverTime").GetDateTimeOffset();
            return new(PortalCall.Ok, new(server, root.GetProperty("stationName").GetString() ?? ""), server - middle);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(PortalCall.Failed);
        }
    }

    public async Task<PortalPlanResult> PlanAsync(Uri address, string secret, string? etag, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address, "plan", secret);
        if (etag is not null)
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var (status, body, tag) = await JsonAsync(request, token).ConfigureAwait(false);
        return new(status, body, tag);
    }

    /// <summary>Changements de dernière minute, avec <c>ETag</c> (POR-13).</summary>
    public async Task<PortalPlanResult> InboxAsync(Uri address, string secret, string? etag, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address, "inbox", secret);
        if (etag is not null)
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var (status, body, tag) = await JsonAsync(request, token).ConfigureAwait(false);
        return new(status, body, tag);
    }

    public async Task<PortalCall> MarkSeenAsync(Uri address, string secret, Guid message, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Post, address, $"inbox/{message:D}/seen", secret);
        return await SendAsync(request, token).ConfigureAwait(false);
    }

    public Task<PortalCall> SendMarkerAsync(Uri address, string secret, PortalMarker marker, CancellationToken token) =>
        PutAsync(address, $"events/{marker.EventId:D}", secret,
            new { type = "marker", at = Utc(marker.At), label = marker.Label }, token);

    /// <summary>Conducteurs d'un jour, avec <c>ETag</c> (POR-10).</summary>
    public async Task<PortalPlanResult> RundownsAsync(Uri address, string secret, DateOnly date, string? etag,
        CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address,
            "rundowns/" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), secret);
        if (etag is not null)
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var (status, body, tag) = await JsonAsync(request, token).ConfigureAwait(false);
        return new(status, body, tag);
    }

    public Task<PortalCall> SendPlayAsync(Uri address, string secret, PortalPlay play, CancellationToken token) =>
        PutAsync(address, $"plays/{play.EventId:D}", secret, new
        {
            startedAt = Utc(play.StartedAt),
            endedAt = Utc(play.EndedAt),
            planItemId = play.PlanItemId,
            mediaId = play.MediaId,
            mediaPosition = play.MediaPosition,
            title = play.Title,
            artist = play.Artist,
            isrc = play.Isrc,
            source = play.Source
        }, token);

    public Task<PortalCall> SendStateAsync(Uri address, string secret, PortalState state, CancellationToken token) =>
        PutAsync(address, "state", secret, new
        {
            live = state.Live,
            micOpen = state.MicOpen,
            planRevision = state.PlanRevision,
            missingMedia = state.MissingMedia,
            pendingPlays = state.PendingPlays,
            keptItems = state.KeptItems ?? [],
            nowPlaying = state.NowPlaying is { } playing
                ? new { title = playing.Title, artist = playing.Artist, startedAt = Utc(playing.StartedAt) } : null
        }, token);

    private static string Utc(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private async Task<PortalCall> PutAsync(Uri address, string path, string secret, object body, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Put, address, path, secret);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return await SendAsync(request, token).ConfigureAwait(false);
    }

    private async Task<PortalCall> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token)
                .ConfigureAwait(false);
            return response.StatusCode switch
            {
                HttpStatusCode.NoContent or HttpStatusCode.OK => PortalCall.Ok,
                HttpStatusCode.BadRequest => PortalCall.Invalid,
                HttpStatusCode.Unauthorized => PortalCall.Unauthorized,
                HttpStatusCode.NotFound => PortalCall.NotFound,
                HttpStatusCode.Conflict => PortalCall.Conflict,
                HttpStatusCode.UnprocessableEntity => PortalCall.ClockSkew,
                HttpStatusCode.TooManyRequests => PortalCall.TooManyAttempts,
                _ => PortalCall.Failed
            };
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            return PortalCall.Unreachable;
        }
    }

    public async Task<PortalDownload> MediaAsync(Uri address, string secret, Guid id, long offset, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address, $"media/{id:D}", secret);
        if (offset > 0)
            request.Headers.Range = new RangeHeaderValue(offset, null);
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        HttpResponseMessage? response = null;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token).ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
            {
                var status = response.StatusCode == HttpStatusCode.Unauthorized ? PortalCall.Unauthorized : PortalCall.Failed;
                // 416 : le fichier partiel ne correspond plus à rien, il sera repris de zéro.
                bool restart = response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable;
                response.Dispose();
                return new(null, null) { Status = status, Partial = restart };
            }
            var content = await response.Content.ReadAsStreamAsync(attempt.Token).ConfigureAwait(false);
            bool partial = response.StatusCode == HttpStatusCode.PartialContent;
            if (partial && response.Content.Headers.ContentRange?.From != offset)
            {
                content.Dispose();
                response.Dispose();
                return new(null, null) { Status = PortalCall.Failed, Partial = true };
            }
            return new(response, content)
            {
                Status = PortalCall.Ok,
                Partial = partial,
                Extension = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() switch
                {
                    "audio/mpeg" => ".mp3",
                    "audio/wav" or "audio/x-wav" => ".wav",
                    "audio/flac" or "audio/x-flac" => ".flac",
                    "audio/aac" => ".aac",
                    "audio/ogg" => ".ogg",
                    _ => null
                }
            };
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            response?.Dispose();
            return new(null, null) { Status = PortalCall.Failed };
        }
    }

    /// <summary>Son de l'antenne tel que le portail l'a archivé, une heure au plus ; sans bornes, l'étendue seule (ANI-14).</summary>
    public async Task<PortalArchiveResult> ArchiveAsync(Uri address, string secret, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address,
            from is { } first && to is { } last ? $"archive?from={Utc(first)}&to={Utc(last)}" : "archive", secret);
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return new(Refusal(response.StatusCode));
            await response.Content.LoadIntoBufferAsync(MaxJsonBytes, attempt.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(attempt.Token).ConfigureAwait(false));
            var root = document.RootElement;
            return new(PortalCall.Ok, new(Instant(root, "oldest"), Instant(root, "newest"),
                [.. root.GetProperty("spans").EnumerateArray()
                    .Select(span => new PortalPeriod(span.GetProperty("start").GetDateTimeOffset(),
                        span.GetProperty("end").GetDateTimeOffset()))],
                [.. root.GetProperty("gaps").EnumerateArray()
                    .Where(gap => gap.GetProperty("cause").GetString() == "fallback")
                    .Select(gap => new PortalPeriod(gap.GetProperty("start").GetDateTimeOffset(),
                        Instant(gap, "end") ?? to ?? DateTimeOffset.MaxValue))]));
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return new(PortalCall.Failed);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            return new(PortalCall.Unreachable);
        }
    }

    /// <summary>
    /// Écrit le MP3 entre deux instants dans <paramref name="path"/>. Le délai court entre deux blocs reçus, pas sur le
    /// tout : une heure d'antenne pèse des dizaines de Mo. <see cref="PortalCall.NotFound"/> : route absente ;
    /// <see cref="PortalCall.Conflict"/> : la période n'est plus lisible (purge).
    /// </summary>
    public async Task<PortalCall> ArchiveAudioAsync(Uri address, string secret, DateTimeOffset from, DateTimeOffset to,
        string path, CancellationToken token)
    {
        using var request = Authorized(HttpMethod.Get, address, $"archive/audio?from={Utc(from)}&to={Utc(to)}", secret);
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
                return Refusal(response.StatusCode);
            using var content = await response.Content.ReadAsStreamAsync(attempt.Token).ConfigureAwait(false);
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var block = new byte[81920];
            int read;
            while ((read = await content.ReadAsync(block, attempt.Token).ConfigureAwait(false)) > 0)
            {
                if (file.Length + read > MaxArchiveBytes)
                    return PortalCall.Failed;
                await file.WriteAsync(block.AsMemory(0, read), attempt.Token).ConfigureAwait(false);
                timeout.CancelAfter(Timeout);
            }
            // Coupé sans erreur avant la fin annoncée : ne pas faire passer un début pour le tout.
            return response.Content.Headers.ContentLength is { } length && length != file.Length
                ? PortalCall.Unreachable : PortalCall.Ok;
        }
        catch (Exception error) when (error is HttpRequestException or HttpIOException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            return PortalCall.Unreachable;
        }
    }

    private static PortalCall Refusal(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => PortalCall.Unauthorized,
        HttpStatusCode.NotFound => PortalCall.NotFound,
        HttpStatusCode.Conflict => PortalCall.Conflict,
        _ => PortalCall.Failed
    };

    private static DateTimeOffset? Instant(JsonElement element, string name) =>
        element.GetProperty(name) is { ValueKind: not JsonValueKind.Null } value ? value.GetDateTimeOffset() : null;

    public void Dispose() => http.Dispose();

    private static HttpRequestMessage Authorized(HttpMethod method, Uri address, string path, string secret)
    {
        var request = new HttpRequestMessage(method, new Uri(address, Prefix + path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        return request;
    }

    /// <summary>Corps d'une réponse 200, ou seulement le statut.</summary>
    private async Task<(PortalCall Status, byte[]? Body, string? ETag)> JsonAsync(HttpRequestMessage request,
        CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attempt.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified)
                return (PortalCall.NotModified, null, null);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (PortalCall.Unauthorized, null, null);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return (PortalCall.TooManyAttempts, null, null);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
                return (PortalCall.Failed, null, null);

            await response.Content.LoadIntoBufferAsync(MaxJsonBytes, attempt.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsByteArrayAsync(attempt.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
                return (PortalCall.Ok, body, response.Headers.ETag?.ToString());
            return (Encoding.UTF8.GetString(body).Contains("\"pairing_invalid\"", StringComparison.Ordinal)
                ? PortalCall.PairingInvalid : PortalCall.Failed, null, null);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            return (PortalCall.Failed, null, null);
        }
    }
}
