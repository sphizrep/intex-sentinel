namespace IntExt.Core.NetOps;

/// <summary>Quante porte provare nell'analisi di un dispositivo di casa.</summary>
public enum PortScanDepth
{
    /// <summary>Circa 100 porte dei servizi più comuni in casa (pochi secondi).</summary>
    Quick,
    /// <summary>Le porte 1-1024 più i servizi comuni sopra la 1024 (circa 1.100; qualche decina di secondi).</summary>
    Full,
}

/// <summary>Una porta TCP con il servizio che di solito la usa e una nota per chi non è del mestiere.</summary>
public sealed record PortInfo(int Port, string Service, string? Note = null);

/// <summary>
/// Elenco delle porte TCP per l'analisi su richiesta dei dispositivi di casa. Scritto a mano (nessun elenco esterno):
/// servizi tipici di router, NAS, stampanti, telecamere, TV, console e PC.
/// </summary>
public static class PortCatalog
{
    private static readonly PortInfo[] Known =
    [
        new(20, L.T("port-catalog.ftp-data")), new(21, "FTP", L.T("port-catalog.unencrypted-file-transfer")), new(22, "SSH", L.T("port-catalog.command-line-remote-access")),
        new(23, "Telnet", L.T("port-catalog.unencrypted-remote-access-best-turned-off")), new(25, L.T("port-catalog.smtp-mail")), new(37, "Time"),
        new(53, "DNS", L.T("port-catalog.resolves-names-router")), new(67, "DHCP"), new(69, "TFTP"), new(80, "HTTP", L.T("port-catalog.devices-web-page")),
        new(81, L.T("port-catalog.http-alternate"), L.T("port-catalog.often-ip-cameras")), new(82, L.T("port-catalog.http-alternate")), new(88, "Kerberos"),
        new(110, L.T("port-catalog.pop3-mail")), new(111, "RPC (portmapper)"), new(119, "NNTP"), new(123, "NTP"), new(135, L.T("port-catalog.windows-rpc")),
        new(137, L.T("port-catalog.netbios-names")), new(139, L.T("port-catalog.netbios-sharing")), new(143, L.T("port-catalog.imap-mail")), new(161, "SNMP"),
        new(179, "BGP"), new(389, "LDAP"), new(427, "SLP"), new(443, "HTTPS", L.T("port-catalog.devices-encrypted-web-page")),
        new(445, "SMB", L.T("port-catalog.windows-or-nas-shared-folders")), new(465, L.T("port-catalog.smtp-encrypted")), new(497, "Retrospect (backup)"),
        new(515, L.T("port-catalog.lpd-printing")), new(548, "AFP", L.T("port-catalog.apple-file-sharing")), new(554, "RTSP", L.T("port-catalog.camera-video-stream")),
        new(587, L.T("port-catalog.smtp-sending-mail")), new(593, L.T("port-catalog.rpc-over-http")), new(631, "IPP", L.T("port-catalog.network-printing")), new(636, L.T("port-catalog.ldap-encrypted")),
        new(873, "rsync"), new(902, "VMware"), new(990, L.T("port-catalog.ftp-encrypted")), new(993, L.T("port-catalog.imap-encrypted")), new(995, L.T("port-catalog.pop3-encrypted")),
        new(1080, L.T("port-catalog.socks-proxy")), new(1194, "OpenVPN"), new(1400, "Sonos"), new(1433, "SQL Server"), new(1521, "Oracle DB"),
        new(1701, "L2TP"), new(1723, L.T("port-catalog.pptp-outdated-vpn")), new(1883, "MQTT", L.T("port-catalog.home-automation")), new(1900, "UPnP"),
        new(2000, "Cisco SCCP"), new(2049, "NFS", L.T("port-catalog.linux-nas-shared-folders")), new(2082, "cPanel"), new(2375, L.T("port-catalog.docker-unencrypted"), L.T("port-catalog.best-closed")),
        new(2376, "Docker"), new(3000, L.T("port-catalog.development-web-service")), new(3128, "Proxy"), new(3260, "iSCSI", L.T("port-catalog.network-disks-nas")),
        new(3306, "MySQL/MariaDB"), new(3389, L.T("port-catalog.remote-desktop"), L.T("port-catalog.remote-access-to-windows")), new(3478, "STUN"),
        new(3689, "iTunes/DAAP"), new(4070, "Spotify Connect"), new(4443, L.T("port-catalog.https-alternate")), new(4567, "Modem/TR-064"),
        new(5000, "Synology DSM / UPnP", L.T("port-catalog.nas-management-page")), new(5001, L.T("port-catalog.synology-dsm-encrypted")),
        new(5060, L.T("port-catalog.sip-voip-phone")), new(5061, L.T("port-catalog.sip-encrypted")), new(5222, "XMPP"), new(5353, "mDNS"),
        new(5357, L.T("port-catalog.wsd-printers-windows")), new(5432, "PostgreSQL"), new(5555, L.T("port-catalog.android-adb"), L.T("port-catalog.remote-debugging-best-turned-off")),
        new(5800, "VNC (web)"), new(5900, "VNC", L.T("port-catalog.remote-screen-control")), new(5985, "WinRM"), new(5986, L.T("port-catalog.winrm-encrypted")),
        new(6379, "Redis"), new(6466, L.T("port-catalog.android-tv-remote")), new(6467, L.T("port-catalog.android-tv-pairing")), new(6667, "IRC"),
        new(7000, "AirPlay"), new(7100, "AirPlay"), new(7547, "TR-069", L.T("port-catalog.providers-remote-management-router")),
        new(8000, L.T("port-catalog.http-alternate")), new(8008, L.T("port-catalog.http-alternate-chromecast")), new(8009, "Chromecast"), new(8060, "Roku"),
        new(8080, L.T("port-catalog.http-alternate"), L.T("port-catalog.web-page-or-proxy")), new(8081, L.T("port-catalog.http-alternate")), new(8086, "InfluxDB"), new(8088, L.T("port-catalog.http-alternate")),
        new(8123, "Home Assistant"), new(8200, "DLNA (MiniDLNA)"), new(8443, L.T("port-catalog.https-alternate")), new(8554, L.T("port-catalog.rtsp-alternate")),
        new(8883, L.T("port-catalog.mqtt-encrypted")), new(8888, L.T("port-catalog.http-alternate")), new(9000, L.T("port-catalog.http-alternate-portainer")), new(9090, L.T("port-catalog.web-panel")),
        new(9100, L.T("port-catalog.direct-printing-raw"), L.T("port-catalog.network-printers")), new(9200, "Elasticsearch"), new(9295, "PlayStation Remote Play"),
        new(10000, "Webmin"), new(32400, "Plex"), new(49152, L.T("port-catalog.upnp-dynamic-services")), new(49153, "UPnP"), new(51413, "BitTorrent"),
        new(55443, L.T("port-catalog.cameras-onvif")), new(62078, L.T("port-catalog.iphone-sync")),
    ];

    private static readonly Dictionary<int, PortInfo> ByPort = Known.ToDictionary(p => p.Port);

    /// <summary>Porte dell'analisi rapida: i servizi dell'elenco (circa 100).</summary>
    public static IReadOnlyList<int> Quick { get; } = Known.Select(p => p.Port).Order().ToArray();

    /// <summary>Porte dell'analisi completa: 1-1024 più tutti i servizi dell'elenco sopra la 1024.</summary>
    public static IReadOnlyList<int> Full { get; } = Enumerable.Range(1, 1024).Concat(Quick).Distinct().Order().ToArray();

    public static IReadOnlyList<int> Ports(PortScanDepth depth) => depth == PortScanDepth.Full ? Full : Quick;

    /// <summary>Servizio tipico della porta ("porta 1234" se non è nell'elenco).</summary>
    public static PortInfo Describe(int port) => ByPort.TryGetValue(port, out var info) ? info : new PortInfo(port, L.T("port-catalog.unknown"));

    /// <summary>Durata stimata in secondi (prove in parallelo, attesa massima per porta chiusa o filtrata).</summary>
    public static int EstimatedSeconds(PortScanDepth depth, int parallel, double timeoutSeconds) =>
        (int)Math.Ceiling(Ports(depth).Count / (double)Math.Max(1, parallel) * timeoutSeconds);
}
