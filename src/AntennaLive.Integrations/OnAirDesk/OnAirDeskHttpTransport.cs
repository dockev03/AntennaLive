using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntennaLive.Integrations.OnAirDesk;

/// <summary>
/// Titre à l'antenne au format d'échange (schéma <c>NowPlaying</c> de docs/api/onair-desk.openapi.yaml). Durées en
/// millisecondes entières ; <c>elapsedMs</c> est obligatoire.
/// </summary>
internal sealed record WireNowPlaying(string Title, string Artist, long DurationMs, long ElapsedMs, long? IntroMs, long? OutroMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Paused);

/// <summary>Titre à venir (schéma <c>NextTrack</c>) : jamais de <c>elapsedMs</c>, OnAir-Desk refuse tout champ inconnu.</summary>
internal sealed record WireNext(string Title, string Artist, long DurationMs, long? IntroMs, long? OutroMs);

internal sealed record WireState(int Version, WireNowPlaying? NowPlaying, WireNext? Next,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Live);

internal sealed record WireHello(bool Ok, int Version);

internal static class OnAirDeskWire
{
    public const int Version = 2;

    /// <summary>Bornes du contrat : 500 caractères par texte, 24 h par durée.</summary>
    internal const int MaxText = 500;
    // Leave room in the 4 KiB envelope for all four texts, timestamps and property names.
    private const int MaxEscapedTextBytes = 940;
    internal const long MaxMillis = 24L * 60 * 60 * 1000;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static WireState Build(StudioState state, TimeProvider time, int version)
    {
        bool? live = version == 2 ? state.Live : null;
        // A cued title goes in next until it has actually started.
        if (state.Current is { Started: null } waiting)
            return new(version, null, Next(waiting), live);
        return new(version, state.Current is { } current ? NowPlaying(current, time, version) : null,
            state.Next is { } next ? Next(next) : null, live);
    }

    private static WireNowPlaying NowPlaying(StudioTrack track, TimeProvider time, int version)
    {
        long duration = Millis(track.Duration);
        var position = track.Playback?.PositionAt(time, time.GetTimestamp()) ?? time.GetUtcNow() - track.Started!.Value;
        long elapsed = Millis(position);
        if (version == 1)
            elapsed = Math.Min(elapsed, duration);
        bool? paused = version == 2 ? track.Playback?.Paused ?? false : null;
        return new(Text(track.Title), Text(track.Artist), duration, elapsed, Optional(track.Intro), Optional(track.Outro), paused);
    }

    private static WireNext Next(StudioTrack track) =>
        new(Text(track.Title), Text(track.Artist), Millis(track.Duration), Optional(track.Intro), Optional(track.Outro));

    private static string Text(string? text)
    {
        text = (text ?? "").Trim();
        int length = Math.Min(text.Length, MaxText);
        while (length > 0)
        {
            if (length < text.Length && char.IsHighSurrogate(text[length - 1]))
                length--;
            int encoded = JsonEncodedText.Encode(text.AsSpan(0, length), Json.Encoder).EncodedUtf8Bytes.Length;
            if (encoded <= MaxEscapedTextBytes)
                break;
            length = length * MaxEscapedTextBytes / encoded;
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
public sealed class OnAirDeskHttpTransport : IOnAirDeskTransport, IDisposable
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

    private readonly Lock gate = new();
    private Uri? clientEndpoint;
    private HttpClient? client;

    public async Task<bool> SendAsync(Uri endpoint, string token, StudioState state, CancellationToken cancellationToken)
    {
        var http = ClientFor(endpoint);
        int version = await ReadVersionAsync(http, endpoint, token, cancellationToken).ConfigureAwait(false);
        if (version == 0)
            return false;

        var body = OnAirDeskWire.Build(state, time, version);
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
