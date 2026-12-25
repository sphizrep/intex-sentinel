using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Connections;

/// <summary>Che cosa è l'indirizzo remoto di una connessione (prima in OrbitLayout, col globo ritirato nella 0.23.0).</summary>
public static class RemoteAddresses
{
    /// <summary>Vero se la riga ha una destinazione vera (non le porte solo in ascolto: *, 0.0.0.0, ::).</summary>
    public static bool HasDestination(string address) =>
        IPAddress.TryParse(address, out var ip) && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any);

    /// <summary>Vero per gli indirizzi della rete di casa o del PC stesso (privati, link-local, loopback).</summary>
    public static bool IsLocal(string address)
    {
        if (!IPAddress.TryParse(address, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
        var b = ip.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }
}
