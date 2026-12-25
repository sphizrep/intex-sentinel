using System.Net;
using System.Net.NetworkInformation;

namespace IntExt.Service.Blacklists;

/// <summary>Router e server DNS impostati sulle schede di rete attive. Solo lettura dalle impostazioni di Windows.</summary>
internal static class NetworkServers
{
    public static IReadOnlyList<IPAddress> Read()
    {
        var found = new List<IPAddress>();
        NetworkInterface[] nics;
        try { nics = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return found; }
        foreach (var nic in nics)
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try
            {
                var props = nic.GetIPProperties();
                found.AddRange(props.DnsAddresses);
                found.AddRange(props.GatewayAddresses.Select(g => g.Address));
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
                // scheda appena tolta: le altre bastano
            }
        }
        return found;
    }
}
