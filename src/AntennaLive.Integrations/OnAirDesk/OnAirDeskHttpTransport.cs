using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace AntennaLive.Integrations.OnAirDesk;

/// <summary>Titre au format d'échange v1 (voir docs/api/onair-desk.openapi.yaml). Durées en millisecondes entières.</summary>
internal sealed record WireTrack(string Title, string Artist, long DurationMs, long? ElapsedMs, long? IntroMs, long? OutroMs);

internal sealed record WireState(int Version, WireTrack? NowPlaying, WireTrack? Next);

internal static class OnAirDeskWire
{
    public const int Version = 1;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Convertit l'état du studio. Le temps écoulé est calculé à l'envoi : OnAir-Desk en déduit son propre heure de
    /// début, sans dépendre de l'horloge de ce poste, et un renvoi après coupure reste exact.
    /// </summary>
    public static WireState Build(StudioState state, DateTimeOffset now) =>
        new(Version, Map(state.Current, now, current: true), Map(state.Next, now, current: false));

    private static WireTrack? Map(StudioTrack? track, DateTimeOffset now, bool current)
    {
        if (track is null)
            return null;
        long? elapsed = current && track.Started is { } started
            ? Math.Clamp((long)(now - started).TotalMilliseconds, 0, (long)track.Duration.TotalMilliseconds)
            : null;
        return new WireTrack(track.Title, track.Artist ?? "", Millis(track.Duration), elapsed,
            track.Intro is { } intro ? Millis(intro) : null, track.Outro is { } outro ? Millis(outro) : null);
    }

    private static long Millis(TimeSpan time) => Math.Max(0, (long)time.TotalMilliseconds);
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
        var body = OnAirDeskWire.Build(state, time.GetUtcNow());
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

    public async Task<bool> ProbeAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get, endpoint, ProbePath, token, null);
        using var response = await ClientFor(endpoint).SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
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
