using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Lan;

namespace IntExt.Windows.Lan;

/// <summary>
/// Tipo di collegamento del PC (cavo, Wi-Fi, rete mobile), VPN attiva, server DNS e server DHCP, letti dalle
/// impostazioni di rete di Windows. Da utente normale, nessun pacchetto in rete: la scheda "da cui si esce" si chiede
/// alla tabella di instradamento di Windows (GetBestInterface) con un indirizzo di documentazione (192.0.2.1, RFC 5737),
/// che non appartiene a nessuno e non viene contattato.
/// Il nome della rete Wi-Fi (SSID) e gli altri dettagli si leggono a parte (WifiReader, Net-Ops · Wi-Fi), col permesso Posizione.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class LinkReader
{
    private static readonly uint RouteProbe = BitConverter.ToUInt32([192, 0, 2, 1]); // in ordine di rete, come vuole IPAddr

    public static LinkSnapshot Read()
    {
        var nics = new List<(NetworkInterface Nic, IPInterfaceProperties Props, int Index, bool Vpn, bool Gateway)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            try
            {
                var props = nic.GetIPProperties();
                var index = props.GetIPv4Properties()?.Index ?? -1;
                var hasAddress = props.UnicastAddresses.Any(u => u.Address.AddressFamily == AddressFamily.InterNetwork ||
                                                                 u.Address is { AddressFamily: AddressFamily.InterNetworkV6, IsIPv6LinkLocal: false });
                if (!hasAddress) continue;
                var gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                nics.Add((nic, props, index, LinkClassifier.IsVpn(Facts(nic)), gateway));
            }
            catch (NetworkInformationException)
            {
            }
        }

        var best = GetBestInterface(RouteProbe, out var bestIndex) == 0 ? (int)bestIndex : -1;
        var vpn = nics.FirstOrDefault(n => n.Vpn && n.Index == best).Nic ?? nics.FirstOrDefault(n => n.Vpn).Nic;
        // La scheda fisica: quella da cui si esce, oppure (con una VPN davanti) la prima con un router.
        var physical = nics.FirstOrDefault(n => !n.Vpn && n.Index == best && n.Gateway);
        if (physical.Nic is null)
            physical = nics.Where(n => !n.Vpn && n.Gateway)
                .OrderBy(n => LinkClassifier.KindOf(Facts(n.Nic)) is LinkKind.Ethernet or LinkKind.WiFi or LinkKind.Mobile ? 0 : 1)
                .FirstOrDefault();
        if (physical.Nic is null)
            return LinkSnapshot.None with { Vpn = vpn?.Name };

        var nicP = physical.Nic;
        var ip = physical.Props;
        var dns = ip.DnsAddresses
            .Where(a => !(a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv6SiteLocal)) // fec0:0:0:ffff::1 = "nessun DNS IPv6"
            .Select(Plain).ToList();
        string? dhcp = null;
        try
        {
            if (ip.GetIPv4Properties()?.IsDhcpEnabled == true)
                dhcp = ip.DhcpServerAddresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException)
        {
        }
        long speed;
        try { speed = nicP.Speed; }
        catch (NetworkInformationException) { speed = 0; }
        return new LinkSnapshot(LinkClassifier.KindOf(Facts(nicP)), nicP.Name, nicP.Description, speed, vpn?.Name, dns, dhcp);
    }

    private static AdapterFacts Facts(NetworkInterface nic) => new(nic.Name, nic.Description, nic.NetworkInterfaceType);

    /// <summary>Indirizzo senza l'indice della scheda (fe80::1%12 → fe80::1), che cambia da solo e farebbe sembrare cambiato il DNS.</summary>
    private static string Plain(IPAddress a) => new IPAddress(a.GetAddressBytes()).ToString();

    [LibraryImport("iphlpapi.dll")]
    private static partial int GetBestInterface(uint destAddr, out uint bestIfIndex);
}
