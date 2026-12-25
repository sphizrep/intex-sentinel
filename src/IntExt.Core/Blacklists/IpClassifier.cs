using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Distingue gli indirizzi pubblici da quelli locali o riservati.
/// Solo i pubblici vengono confrontati con le blacklist: FireHOL level1, per esempio, include anche
/// 10.0.0.0/8 e 192.168.0.0/16 (bogon), che altrimenti genererebbero falsi allarmi sulla rete di casa.
/// </summary>
public static class IpClassifier
{
    private static readonly (uint Start, uint End)[] NonPublicV4 =
    [
        Cidr4("0.0.0.0/8"), Cidr4("10.0.0.0/8"), Cidr4("100.64.0.0/10"), Cidr4("127.0.0.0/8"),
        Cidr4("169.254.0.0/16"), Cidr4("172.16.0.0/12"), Cidr4("192.0.0.0/24"), Cidr4("192.0.2.0/24"),
        Cidr4("192.168.0.0/16"), Cidr4("198.18.0.0/15"), Cidr4("198.51.100.0/24"), Cidr4("203.0.113.0/24"),
        Cidr4("224.0.0.0/4"), Cidr4("240.0.0.0/4"),
    ];

    /// <summary>Intervalli IPv4 e IPv6 mai pubblici: il blocco preventivo li toglie dalle regole del firewall.</summary>
    public static IReadOnlyList<IpRange> NonPublicRanges { get; } =
    [
        .. new[]
        {
            "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24",
            "192.0.2.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
            "::/127", "fc00::/7", "fe80::/10", "fec0::/10", "ff00::/8", "2001:db8::/32",
        }.Select(IpRange.Parse),
    ];

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var v = IpRangeSet.ToUInt32(address);
            foreach (var (start, end) in NonPublicV4)
                if (v >= start && v <= end) return false;
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IPv6Loopback.Equals(address) || IPAddress.IPv6Any.Equals(address)) return false;
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast) return false;
            var b = address.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false;                          // fc00::/7 unique local
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false; // 2001:db8::/32 documentazione
            return true;
        }

        return false;
    }

    private static (uint, uint) Cidr4(string cidr)
    {
        var r = IpRange.Parse(cidr);
        return (IpRangeSet.ToUInt32(r.First), IpRangeSet.ToUInt32(r.Last));
    }
}
