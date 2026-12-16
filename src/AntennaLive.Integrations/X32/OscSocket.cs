using System.Net;
using System.Net.Sockets;

namespace AntennaLive.Integrations.X32;

/// <summary>Socket UDP IPv4 commun au client et au simulateur.</summary>
public static class OscSocket
{
    private const int UdpConnectionReset = unchecked((int)0x9800000C); // SIO_UDP_CONNRESET

    public static Socket Open(IPEndPoint local)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            // Sans cela, Windows fait échouer la réception suivante dès qu'un destinataire est éteint.
            if (OperatingSystem.IsWindows())
                socket.IOControl(UdpConnectionReset, [0, 0, 0, 0], null);
            socket.Bind(local);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
