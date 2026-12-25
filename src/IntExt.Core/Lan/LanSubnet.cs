using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Lan;

/// <summary>
/// Gli indirizzi della rete di casa da controllare: solo IPv4 privati, al massimo 1.024 (una rete /22).
/// Su reti più grandi si controlla la /24 che contiene l'indirizzo del PC.
/// </summary>
public static class LanSubnet
{
    public const int SmallestPrefix = 22;

    /// <summary>
    /// Indirizzi da controllare nella rete di <paramref name="local"/> con la maschera <paramref name="prefixLength"/>,
    /// esclusi indirizzo di rete, broadcast e il PC stesso. Vuoto se la rete non è privata (nessuna scansione fuori casa).
    /// </summary>
    public static IReadOnlyList<IPAddress> Hosts(IPAddress local, int prefixLength)
    {
        if (local.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(local)) return [];
        if (prefixLength is < 1 or > 30) return [];
        var prefix = Effective(prefixLength);
        var self = ToUInt(local);
        var mask = uint.MaxValue << (32 - prefix);
        var network = self & mask;
        var broadcast = network | ~mask;
        var list = new List<IPAddress>((int)(broadcast - network));
        for (var a = network + 1; a < broadcast; a++)
            if (a != self) list.Add(FromUInt(a));
        return list;
    }

    /// <summary>"192.168.1.0/24": la rete come la vede l'utente.</summary>
    public static string Describe(IPAddress local, int prefixLength)
    {
        var prefix = Effective(prefixLength);
        var mask = uint.MaxValue << (32 - prefix);
        return $"{FromUInt(ToUInt(local) & mask)}/{prefix}";
    }

    /// <summary>True se <paramref name="address"/> sta nella stessa rete (stessa regola di <see cref="Hosts"/>).</summary>
    public static bool Contains(IPAddress local, int prefixLength, IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || local.AddressFamily != AddressFamily.InterNetwork) return false;
        var mask = uint.MaxValue << (32 - Effective(prefixLength));
        return (ToUInt(local) & mask) == (ToUInt(address) & mask);
    }

    /// <summary>Reti più grandi di una /22 si riducono alla /24 del PC.</summary>
    private static int Effective(int prefixLength) => prefixLength < SmallestPrefix ? 24 : Math.Min(prefixLength, 32);

    /// <summary>10/8, 172.16/12, 192.168/16 e 169.254/16 (rete senza router): le reti domestiche.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private static uint ToUInt(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static IPAddress FromUInt(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
}
