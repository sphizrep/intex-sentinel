using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Traffic;

public static class IpNormalize
{
    /// <summary>
    /// IPv4 mappato su IPv6 → IPv4; IPv6 con zona (fe80::1%12) → senza zona.
    /// Attenzione: leggere ScopeId di un indirizzo IPv4 lancia SocketException, quindi va controllata la famiglia.
    /// </summary>
    public static IPAddress Normalize(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetworkV6) return a;
        if (a.IsIPv4MappedToIPv6) return a.MapToIPv4();
        if (a.ScopeId != 0) return new IPAddress(a.GetAddressBytes());
        return a;
    }
}
