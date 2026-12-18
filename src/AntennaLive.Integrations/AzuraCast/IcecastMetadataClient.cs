using System.Net.Http.Headers;
using System.Text;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>
/// Titre du direct par l'interface d'administration d'Icecast 2.4 (AZC-04) :
/// <c>GET /admin/metadata?mount=…&amp;mode=updinfo&amp;song=…</c>, authentification HTTP Basic (compte admin ou compte du
/// point de montage). Mêmes garde-fous que les autres intégrations : HTTPS seulement (le mot de passe ne circule jamais en
/// clair), adresses privées ou de bouclage, ni redirection ni proxy. ⚠️ Avec AzuraCast, Liquidsoap pousse ses propres
/// métadonnées au point de montage : le titre peut être écrasé au changement suivant, et il n'entre pas dans le Now Playing
/// d'AzuraCast. Le paramètre <c>charset=UTF-8</c> vient du code d'Icecast (admin.c), pas de sa documentation.
/// </summary>
public sealed class IcecastMetadataClient : IIcecastMetadataClient, IDisposable
{
    private readonly Func<Uri, HttpClient> createClient;
    private readonly Lock gate = new();
    private Uri? clientEndpoint;
    private HttpClient? client;

    public IcecastMetadataClient() : this(OnAirDeskNetwork.CreateClient)
    {
    }

    internal IcecastMetadataClient(Func<Uri, HttpClient> createClient) => this.createClient = createClient;

    /// <summary>Point de montage : « / » suivi de lettres, chiffres, point, tiret, tiret bas ou « / », 100 caractères au plus.</summary>
    public static bool IsMount(string? mount) =>
        mount is { Length: > 1 and <= 100 } && mount[0] == '/' &&
        mount.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '/');

    /// <summary>Utilisateur HTTP Basic : sans deux-points, espace ni caractère de contrôle.</summary>
    public static bool IsUser(string? user) =>
        user is { Length: > 0 and <= 100 } && !user.Any(c => c == ':' || char.IsWhiteSpace(c) || char.IsControl(c));

    internal static Uri MetadataUri(Uri endpoint, string mount, LiveMetadata metadata) =>
        new(endpoint, "/admin/metadata?mount=" + Uri.EscapeDataString(mount) + "&mode=updinfo&song=" +
            Uri.EscapeDataString(metadata.Song) + "&charset=UTF-8");

    public async Task<AzuraCastFetchStatus> UpdateAsync(Uri endpoint, string mount, string user, string password,
        LiveMetadata metadata, CancellationToken cancellationToken)
    {
        if (!OnAirDeskNetwork.IsEndpoint(endpoint) || !IsMount(mount) || !IsUser(user) || string.IsNullOrEmpty(password) ||
            metadata.IsEmpty)
            return AzuraCastFetchStatus.InvalidResponse;

        using var request = new HttpRequestMessage(HttpMethod.Get, MetadataUri(endpoint, mount, metadata));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password)));
        try
        {
            using var response = await ClientFor(endpoint)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            return AzuraCastHttpClient.StatusOf(response.StatusCode);
        }
        catch (HttpRequestException)
        {
            return AzuraCastFetchStatus.Unreachable;
        }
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
