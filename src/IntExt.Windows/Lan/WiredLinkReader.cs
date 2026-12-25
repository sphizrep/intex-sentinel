using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using IntExt.Core.Lan;

namespace IntExt.Windows.Lan;

/// <summary>
/// Dettagli di una scheda di rete per nome (Rete di casa › Collegamento, cavo Ethernet): velocità, indirizzi, router, DNS,
/// DHCP, MTU e contatori di errori e scarti, letti dalle impostazioni e dalle statistiche di Windows (IP Helper). Da utente
/// normale, nessun pacchetto in rete.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WiredLinkReader
{
    /// <summary>La scheda col nome dato (<see cref="LinkSnapshot.Adapter"/>); null se non c'è o non è accesa.</summary>
    public static WiredLink? Read(string adapterName)
    {
        var nic = NetworkInterface.GetAllNetworkInterfaces()
            .FirstOrDefault(n => string.Equals(n.Name, adapterName, StringComparison.OrdinalIgnoreCase) && n.OperationalStatus == OperationalStatus.Up);
        if (nic is null) return null;
        try
        {
            var ip = nic.GetIPProperties();
            var v4 = ip.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(u => $"{u.Address}/{u.PrefixLength}").ToList();
            var v6 = ip.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal)
                .Select(u => $"{Plain(u.Address)}/{u.PrefixLength}").ToList();
            var gateways = ip.GatewayAddresses.Select(g => g.Address)
                .Where(a => !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any))
                .Select(Plain).Distinct().ToList();
            var dns = ip.DnsAddresses.Where(a => !(a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv6SiteLocal)).Select(Plain).ToList();
            bool dhcp = false;
            string? dhcpServer = null;
            int? mtu = null;
            try
            {
                var p4 = ip.GetIPv4Properties();
                dhcp = p4?.IsDhcpEnabled == true;
                mtu = p4?.Mtu;
                if (dhcp) dhcpServer = ip.DhcpServerAddresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
            }
            catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
            {
            }
            long speed;
            try { speed = nic.Speed; }
            catch (NetworkInformationException) { speed = 0; }
            var mac = nic.GetPhysicalAddress().GetAddressBytes();
            return new WiredLink(nic.Name, nic.Description, mac.Length == 6 ? string.Join(":", mac.Select(b => b.ToString("X2"))) : null,
                speed, mtu, v4, v6, gateways, dns, dhcp, dhcpServer, Counters(nic));
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    private static LinkCounters Counters(NetworkInterface nic)
    {
        try
        {
            var s = nic.GetIPStatistics();
            static long Safe(Func<long> f)
            {
                try { return f(); }
                catch (PlatformNotSupportedException) { return 0; }
            }
            return new LinkCounters(Safe(() => s.BytesReceived), Safe(() => s.BytesSent),
                Safe(() => s.UnicastPacketsReceived + s.NonUnicastPacketsReceived), Safe(() => s.UnicastPacketsSent + s.NonUnicastPacketsSent),
                Safe(() => s.IncomingPacketsWithErrors), Safe(() => s.OutgoingPacketsWithErrors),
                Safe(() => s.IncomingPacketsDiscarded), Safe(() => s.OutgoingPacketsDiscarded));
        }
        catch (NetworkInformationException)
        {
            return LinkCounters.Zero;
        }
    }

    /// <summary>Indirizzo senza l'indice della scheda (fe80::1%12 → fe80::1).</summary>
    private static string Plain(IPAddress a) => new IPAddress(a.GetAddressBytes()).ToString();
}
