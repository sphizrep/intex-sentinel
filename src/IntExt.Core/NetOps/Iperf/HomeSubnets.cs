using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>
/// Le reti a cui questo PC è collegato adesso. «Ricevi test» accetta solo chi sta in una di queste: un indirizzo privato
/// qualunque (10.x, 192.168.x…) può appartenere anche a una rete altrui raggiunta attraverso il router o una VPN.
/// </summary>
public static class HomeSubnets
{
    private sealed record Snapshot(long At, IReadOnlyList<(IPAddress Address, int Prefix)> Networks);

    private static volatile Snapshot? _cache; // letta da più thread: si sostituisce sempre intera

    /// <summary>True se l'indirizzo è di questo PC o di un dispositivo della stessa rete.</summary>
    public static bool Contains(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        // Le reti si rileggono ogni pochi secondi: il Wi-Fi può cambiare mentre «Ricevi test» è acceso.
        if (_cache is not { } cache || Environment.TickCount64 - cache.At > 5000) _cache = cache = new Snapshot(Environment.TickCount64, Read());
        return Contains(address, cache.Networks);
    }

    public static bool Contains(IPAddress address, IEnumerable<(IPAddress Address, int Prefix)> networks)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        // Prefisso 0: una scheda mal configurata non deve far passare tutti.
        return networks.Any(n => n.Prefix > 0 && n.Address.AddressFamily == address.AddressFamily && Same(address, n.Address, n.Prefix));
    }

    private static bool Same(IPAddress a, IPAddress b, int prefix)
    {
        var x = a.GetAddressBytes();
        var y = b.GetAddressBytes();
        for (var i = 0; i < x.Length && prefix > 0; i++, prefix -= 8)
        {
            var mask = prefix >= 8 ? 0xFF : 0xFF << (8 - prefix) & 0xFF;
            if ((x[i] & mask) != (y[i] & mask)) return false;
        }
        return true;
    }

    private static List<(IPAddress, int)> Read()
    {
        var list = new List<(IPAddress, int)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork) list.Add((u.Address, u.PrefixLength));
            }
        }
        catch (NetworkInformationException) { }
        return list;
    }
}
