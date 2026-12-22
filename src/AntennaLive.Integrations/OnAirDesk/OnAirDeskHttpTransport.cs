using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using System.Net;

namespace AntennaLive.Integrations.OnAirDesk;

/// <summary>
/// Titre à l'antenne au format d'échange (schéma <c>NowPlaying</c> de docs/api/onair-desk.openapi.yaml). Durées en
/// millisecondes entières ; <c>elapsedMs</c> est obligatoire.
/// </summary>
internal sealed record WireNowPlaying(string Title, string Artist, long DurationMs, long ElapsedMs, long? IntroMs, long? OutroMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Paused,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WireRundownRef? RundownItem);

internal sealed record WireRundownRef(string RundownId, string ItemId);
internal sealed record WireError(string Error);

/// <summary>Titre à venir (schéma <c>NextTrack</c>) : jamais de <c>elapsedMs</c>, OnAir-Desk refuse tout champ inconnu.</summary>
internal sealed record WireNext(string Title, string Artist, long DurationMs, long? IntroMs, long? OutroMs);

internal sealed record WireState(int Version, WireNowPlaying? NowPlaying, WireNext? Next,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Live);

internal sealed record WireHello(bool Ok, int Version, int CatalogVersion = 1);

internal static class OnAirDeskWire
{
    public const int Version = 3;

    /// <summary>Bornes du contrat : 500 caractères par texte, 24 h par durée.</summary>
    internal const int MaxText = 500;
    // Leave room in the 4 KiB envelope for all four texts, timestamps and property names.
    private const int MaxEscapedTextBytes = 940;
    internal const long MaxMillis = 24L * 60 * 60 * 1000;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WireState Build(StudioState state, TimeProvider time, int version, string? endpoint = null)
    {
        bool? live = version >= 2 ? state.Live : null;
        // A cued title goes in next until it has actually started.
        if (state.Current is { Started: null } waiting)
            return new(version, null, Next(waiting, MaxEscapedTextBytes), live);
        var origin = state.Current?.OnAirDesk;
        WireRundownRef? line = version >= 3 && origin is not null && origin.Endpoint == endpoint
            ? new(origin.RundownId, origin.ItemId) : null;
        int textLimit = line is null ? MaxEscapedTextBytes :
            Math.Min(MaxEscapedTextBytes, (3750 - EncodedLength(line.RundownId) - EncodedLength(line.ItemId)) / 4);
        return new(version, state.Current is { } current ? NowPlaying(current, time, version, line, textLimit) : null,
            state.Next is { } next ? Next(next, textLimit) : null, live);
    }

    private static WireNowPlaying NowPlaying(StudioTrack track, TimeProvider time, int version, WireRundownRef? line, int textLimit)
    {
        long duration = Millis(track.Duration);
        var position = track.Playback?.PositionAt(time, time.GetTimestamp()) ?? time.GetUtcNow() - track.Started!.Value;
        long elapsed = Millis(position);
        if (version == 1)
            elapsed = Math.Min(elapsed, duration);
        bool? paused = version >= 2 ? track.Playback?.Paused ?? false : null;
        return new(Text(track.Title, textLimit), Text(track.Artist, textLimit), duration, elapsed,
            Optional(track.Intro), Optional(track.Outro), paused, line);
    }

    private static WireNext Next(StudioTrack track, int textLimit) =>
        new(Text(track.Title, textLimit), Text(track.Artist, textLimit), Millis(track.Duration), Optional(track.Intro), Optional(track.Outro));

    private static int EncodedLength(ReadOnlySpan<char> text) => JsonEncodedText.Encode(text, Json.Encoder).EncodedUtf8Bytes.Length;

    private static string Text(string? text, int limit)
    {
        text = (text ?? "").Trim();
        int length = Math.Min(text.Length, MaxText);
        while (length > 0)
        {
            if (length < text.Length && char.IsHighSurrogate(text[length - 1]))
                length--;
            int encoded = EncodedLength(text.AsSpan(0, length));
            if (encoded <= limit)
                break;
            length = length * limit / encoded;
        }
        return text[..length];
    }

    private static long? Optional(TimeSpan? time) => time is { } value ? Millis(value) : null;

    private static long Millis(TimeSpan time) => Math.Clamp((long)time.TotalMilliseconds, 0, MaxMillis);
}

/// <summary>
/// Transport réel vers OnAir-Desk (OAD-01 à OAD-03) : état complet en PUT, micro par POST /api/onair. Aucune
/// information du transport ne touche le moteur audio ; un échec renvoie false, le service réessaie.
/// </summary>
public sealed class OnAirDeskHttpTransport : IOnAirDeskTransport, IOnAirDeskRundownTransport, IOnAirDeskCatalogTransport,
    IOnAirDeskRegieTransport, IDisposable
{
    private readonly TimeProvider time;
    private readonly Func<Uri, HttpClient> createClient;

    public OnAirDeskHttpTransport(TimeProvider time) : this(time, OnAirDeskNetwork.CreateClient)
    {
    }

    // Les tests injectent un client sans réseau.
    internal OnAirDeskHttpTransport(TimeProvider time, Func<Uri, HttpClient> createClient)
    {
        this.time = time;
        this.createClient = createClient;
    }

    internal const string StatePath = "/api/connectors/antennalive/state";
    internal const string ProbePath = "/api/connectors/antennalive";
    internal const string OnAirPath = "/api/onair";
    internal const string RundownPath = ProbePath + "/rundown";
    internal const string PlayPath = ProbePath + "/plays/";
    internal const string CatalogPath = ProbePath + "/catalog";
    internal const string RegiePath = ProbePath + "/regie";
    internal const string SeenPath = RegiePath + "/seen";
    private const int MaxRegieBytes = 128 * 1024;

    private readonly Lock gate = new();
    private Uri? clientEndpoint;
    private HttpClient? client;

    public async Task<bool> SendAsync(Uri endpoint, string token, StudioState state, CancellationToken cancellationToken)
    {
        var http = ClientFor(endpoint);
        int version = await ReadVersionAsync(http, endpoint, token, cancellationToken).ConfigureAwait(false);
        if (version == 0)
            return false;

        var body = OnAirDeskWire.Build(state, time, version, endpoint.GetLeftPart(UriPartial.Authority));
        using (var put = Request(HttpMethod.Put, endpoint, StatePath, token, JsonContent.Create(body, options: OnAirDeskWire.Json)))
        using (var response = await http.SendAsync(put, cancellationToken).ConfigureAwait(false))
        {
            if (!response.IsSuccessStatusCode)
                return false;
        }

        // Micro inconnu : rien n'est envoyé, jamais « fermé » par défaut.
        if (state.MicrophoneOpen is not { } open)
            return true;
        using var post = Request(HttpMethod.Post, endpoint, OnAirPath, token,
            JsonContent.Create(new { state = open ? "on" : "off" }, options: OnAirDeskWire.Json));
        using var mic = await http.SendAsync(post, cancellationToken).ConfigureAwait(false);
        return mic.IsSuccessStatusCode;
    }

    public async Task<bool> ProbeAsync(Uri endpoint, string token, CancellationToken cancellationToken) =>
        await ReadVersionAsync(ClientFor(endpoint), endpoint, token, cancellationToken).ConfigureAwait(false) != 0;

    public async Task<OnAirDeskRundown?> ReadRundownAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        using var http = createClient(endpoint);
        using var request = Request(HttpMethod.Get, endpoint, RundownPath, token, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound &&
            await ErrorCodeAsync(response, cancellationToken).ConfigureAwait(false) == "rundown_not_found")
            return null;
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
        var rundown = await response.Content.ReadFromJsonAsync<OnAirDeskRundown>(OnAirDeskWire.Json, cancellationToken).ConfigureAwait(false);
        if (rundown is null || !ValidId(rundown.Id) || rundown.Name is null ||
            rundown.TargetEndAt is { Offset: var offset } && offset != TimeSpan.Zero || rundown.Items is null)
            throw new JsonException();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in rundown.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item is null || !ValidId(item.Id) || !ids.Add(item.Id) || item.Title is null ||
                item.Kind is not ("audio" or "stop" or "microphone" or "note" or "comment") ||
                item.DurationMs is < 0 or > OnAirDeskWire.MaxMillis)
                throw new JsonException();
        }
        return rundown;
    }

    public async Task<OnAirDeskPlayResult> SendPlayAsync(Uri endpoint, string token, OnAirDeskPlay play,
        CancellationToken cancellationToken)
    {
        using var http = createClient(endpoint);
        string startedAt = play.StartedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        using var request = Request(HttpMethod.Put, endpoint, PlayPath + play.EventId.ToString("D"), token,
            JsonContent.Create(new { play.RundownId, play.ItemId, startedAt }, options: OnAirDeskWire.Json));
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return response.StatusCode switch
        {
            HttpStatusCode.NoContent => OnAirDeskPlayResult.Accepted,
            HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => OnAirDeskPlayResult.Invalid,
            HttpStatusCode.Conflict => OnAirDeskPlayResult.Conflict,
            HttpStatusCode.NotFound when await ErrorCodeAsync(response, cancellationToken).ConfigureAwait(false) == "rundown_item_not_found"
                => OnAirDeskPlayResult.UnknownItem,
            _ => OnAirDeskPlayResult.Retry
        };
    }

    public async Task<HttpStatusCode> PublishCatalogAsync(Uri endpoint, string token, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        using var http = createClient(endpoint);
        using var content = new ReadOnlyMemoryContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = Request(HttpMethod.Put, endpoint, CatalogPath, token, content);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return response.StatusCode;
    }

    public async Task<(HttpStatusCode Status, int Version)> ReadCatalogVersionAsync(Uri endpoint, string token,
        CancellationToken cancellationToken)
    {
        using var http = createClient(endpoint);
        using var request = Request(HttpMethod.Get, endpoint, ProbePath, token, null);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            return (response.StatusCode, 0);
        var hello = await response.Content.ReadFromJsonAsync<WireHello>(OnAirDeskWire.Json, cancellationToken).ConfigureAwait(false);
        return hello is { Ok: true } ? (HttpStatusCode.OK, hello.CatalogVersion) : throw new JsonException();
    }

    public async Task<OnAirDeskRegie?> ReadRegieAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, endpoint, RegiePath, token, null);
        using var response = await ClientFor(endpoint)
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxRegieBytes, cancellationToken).ConfigureAwait(false);
        var regie = await response.Content.ReadFromJsonAsync<OnAirDeskRegie>(OnAirDeskWire.Json, cancellationToken).ConfigureAwait(false);
        if (regie is not { Version: 1, Liners.Count: <= 30 } ||
            regie.Liners.Any(liner => liner is null || !ValidId(liner.Id) || !ValidRegieText(liner.Text)) ||
            regie.Message is { } message && (!ValidId(message.Id) || !ValidRegieText(message.Text) ||
                message.Kind is not ("message" or "order" or "liner") || message.RemainingMs is < 1 or > OnAirDeskWire.MaxMillis ||
                message.ByName is { Length: > OnAirDeskWire.MaxText }))
            throw new JsonException();
        return regie;
    }

    public async Task<OnAirDeskSeenResult> MarkSeenAsync(Uri endpoint, string token, string messageId,
        CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, endpoint, SeenPath, token,
            JsonContent.Create(new { id = messageId }, options: OnAirDeskWire.Json));
        using var response = await ClientFor(endpoint)
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return response.StatusCode switch
        {
            _ when response.IsSuccessStatusCode => OnAirDeskSeenResult.Accepted,
            HttpStatusCode.NotFound or HttpStatusCode.BadRequest => OnAirDeskSeenResult.Gone,
            HttpStatusCode.Forbidden => OnAirDeskSeenResult.Disabled,
            _ => OnAirDeskSeenResult.Retry
        };
    }

    private static bool ValidRegieText(string? text) => text is { Length: > 0 and <= OnAirDeskWire.MaxText };

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 100 };

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(4096, cancellationToken).ConfigureAwait(false);
            return (await response.Content.ReadFromJsonAsync<WireError>(OnAirDeskWire.Json, cancellationToken).ConfigureAwait(false))?.Error;
        }
        catch (Exception error) when (error is JsonException or HttpRequestException)
        {
            return null;
        }
    }

    private static async Task<int> ReadVersionAsync(HttpClient http, Uri endpoint, string token, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, endpoint, ProbePath, token, null);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return 0;
        try
        {
            var hello = await response.Content.ReadFromJsonAsync<WireHello>(OnAirDeskWire.Json, cancellationToken).ConfigureAwait(false);
            return hello is { Ok: true, Version: >= 1 } ? Math.Min(hello.Version, OnAirDeskWire.Version) : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static HttpRequestMessage Request(HttpMethod method, Uri endpoint, string path, string token, HttpContent? content)
    {
        var request = new HttpRequestMessage(method, new Uri(endpoint, path)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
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
