using System.Net;
using System.Net.Sockets;

namespace AntennaLive.Integrations.OnAirDesk;

public static class OnAirDeskNetwork
{
    public static bool IsEndpoint(Uri? endpoint) =>
        endpoint is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 }
        && (IPAddress.TryParse(endpoint.IdnHost, out var address)
            ? IsInternal(address)
            : endpoint.HostNameType == UriHostNameType.Dns);

    internal static bool IsInternal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && bytes[1] == 168
            : address.IsIPv6UniqueLocal;
    }

    // The future wire adapter supplies the verified API paths and authentication header.
    public static HttpClient CreateClient(Uri endpoint)
    {
        if (!IsEndpoint(endpoint))
            throw new ArgumentException("Expected an internal HTTPS endpoint.", nameof(endpoint));

        var sockets = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            ConnectCallback = (context, token) => ConnectAsync(endpoint, context.DnsEndPoint, token)
        };
        return new HttpClient(new DestinationGuard(endpoint, sockets)) { BaseAddress = endpoint };
    }

    private sealed class DestinationGuard(Uri endpoint, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("OnAir-Desk requests must be asynchronous.");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri is not { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 } destination ||
                !string.Equals(destination.IdnHost, endpoint.IdnHost, StringComparison.OrdinalIgnoreCase) ||
                destination.Port != endpoint.Port || request.Headers.Host is not null)
                throw new HttpRequestException("Unexpected OnAir-Desk request destination.");

            // HTTP/3 does not use the socket callback.
            if (request.Version >= HttpVersion.Version30)
                request.Version = HttpVersion.Version20;
            request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
            return base.SendAsync(request, cancellationToken);
        }
    }

    private static async ValueTask<Stream> ConnectAsync(Uri endpoint, DnsEndPoint destination, CancellationToken token)
    {
        if (!string.Equals(destination.Host.Trim('[', ']'), endpoint.IdnHost.Trim('[', ']'), StringComparison.OrdinalIgnoreCase) ||
            destination.Port != endpoint.Port)
            throw new HttpRequestException("Unexpected OnAir-Desk destination.");

        var addresses = IPAddress.TryParse(destination.Host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(destination.Host, token).ConfigureAwait(false);
        foreach (var address in addresses.Where(IsInternal))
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

        throw new HttpRequestException("No reachable internal OnAir-Desk address.");
    }
}
