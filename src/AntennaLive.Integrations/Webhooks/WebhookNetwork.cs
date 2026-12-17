using System.Net;
using System.Net.Sockets;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Integrations.Webhooks;

/// <summary>
/// Garde réseau des webhooks : adresses du réseau interne seulement, y compris après résolution du nom, sans
/// redirection ni proxy. Une règle ne peut donc pas viser Internet depuis le poste d'antenne.
/// </summary>
public static class WebhookNetwork
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public static bool IsTarget(Uri? url) =>
        url is { IsAbsoluteUri: true, Scheme: "http" or "https", UserInfo.Length: 0, Fragment.Length: 0 } &&
        url.OriginalString.Length <= 2048 &&
        (IPAddress.TryParse(url.IdnHost, out var address)
            ? OnAirDeskNetwork.IsInternal(address)
            : url.HostNameType == UriHostNameType.Dns);

    public static HttpClient CreateClient() =>
        new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            MaxConnectionsPerServer = 4,
            ConnectCallback = ConnectAsync
        })
        { Timeout = Timeout };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var destination = context.DnsEndPoint;
        var addresses = IPAddress.TryParse(destination.Host.Trim('[', ']'), out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(destination.Host, token).ConfigureAwait(false);
        foreach (var address in addresses.Where(OnAirDeskNetwork.IsInternal))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, destination.Port), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException)
            {
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new HttpRequestException("No reachable internal webhook address.");
    }
}
