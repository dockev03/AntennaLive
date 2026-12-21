using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AntennaLive.Remote;

public static class RemoteNetwork
{
    /// <summary>Adresse d'un réseau local : tout le reste est refusé, même si le pare-feu le laisse passer (INS-05).</summary>
    public static bool IsLocal(IPAddress? address)
    {
        if (address is null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && bytes[1] == 168 ||
            bytes[0] == 169 && bytes[1] == 254;
    }

    /// <summary>Adresses IPv4 locales à saisir sur la tablette, celles des cartes qui ont une passerelle d'abord.</summary>
    public static IReadOnlyList<IPAddress> LocalAddresses()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .OrderByDescending(p => p.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a) && a.GetAddressBytes()[0] != 169)
                .Distinct()];
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }
}
