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
        new(20, "FTP (dati)"), new(21, "FTP", "trasferimento file senza cifratura"), new(22, "SSH", "accesso remoto a riga di comando"),
        new(23, "Telnet", "accesso remoto senza cifratura: andrebbe spento"), new(25, "SMTP (posta)"), new(37, "Time"),
        new(53, "DNS", "risolve i nomi (router)"), new(67, "DHCP"), new(69, "TFTP"), new(80, "HTTP", "pagina web del dispositivo"),
        new(81, "HTTP alternativo", "spesso telecamere IP"), new(82, "HTTP alternativo"), new(88, "Kerberos"),
        new(110, "POP3 (posta)"), new(111, "RPC (portmapper)"), new(119, "NNTP"), new(123, "NTP"), new(135, "RPC di Windows"),
        new(137, "NetBIOS (nomi)"), new(139, "NetBIOS (condivisioni)"), new(143, "IMAP (posta)"), new(161, "SNMP"),
        new(179, "BGP"), new(389, "LDAP"), new(427, "SLP"), new(443, "HTTPS", "pagina web cifrata del dispositivo"),
        new(445, "SMB", "cartelle condivise di Windows o NAS"), new(465, "SMTP cifrato"), new(497, "Retrospect (backup)"),
        new(515, "LPD (stampa)"), new(548, "AFP", "condivisioni Apple"), new(554, "RTSP", "flusso video di telecamere"),
        new(587, "SMTP (invio posta)"), new(593, "RPC su HTTP"), new(631, "IPP", "stampa di rete"), new(636, "LDAP cifrato"),
        new(873, "rsync"), new(902, "VMware"), new(990, "FTP cifrato"), new(993, "IMAP cifrato"), new(995, "POP3 cifrato"),
        new(1080, "Proxy SOCKS"), new(1194, "OpenVPN"), new(1400, "Sonos"), new(1433, "SQL Server"), new(1521, "Oracle DB"),
        new(1701, "L2TP"), new(1723, "PPTP (VPN vecchia)"), new(1883, "MQTT", "domotica"), new(1900, "UPnP"),
        new(2000, "Cisco SCCP"), new(2049, "NFS", "cartelle condivise Linux/NAS"), new(2082, "cPanel"), new(2375, "Docker senza cifratura", "andrebbe chiuso"),
        new(2376, "Docker"), new(3000, "Servizio web di sviluppo"), new(3128, "Proxy"), new(3260, "iSCSI", "dischi di rete (NAS)"),
        new(3306, "MySQL/MariaDB"), new(3389, "Desktop remoto", "accesso remoto a Windows"), new(3478, "STUN"),
        new(3689, "iTunes/DAAP"), new(4070, "Spotify Connect"), new(4443, "HTTPS alternativo"), new(4567, "Modem/TR-064"),
        new(5000, "Synology DSM / UPnP", "pagina di gestione del NAS"), new(5001, "Synology DSM (cifrato)"),
        new(5060, "SIP (telefono VoIP)"), new(5061, "SIP cifrato"), new(5222, "XMPP"), new(5353, "mDNS"),
        new(5357, "WSD (stampanti, Windows)"), new(5432, "PostgreSQL"), new(5555, "ADB Android", "debug remoto: andrebbe spento"),
        new(5800, "VNC (web)"), new(5900, "VNC", "controllo remoto dello schermo"), new(5985, "WinRM"), new(5986, "WinRM cifrato"),
        new(6379, "Redis"), new(6466, "Android TV (telecomando)"), new(6467, "Android TV (abbinamento)"), new(6667, "IRC"),
        new(7000, "AirPlay"), new(7100, "AirPlay"), new(7547, "TR-069", "gestione remota del router da parte dell'operatore"),
        new(8000, "HTTP alternativo"), new(8008, "HTTP alternativo / Chromecast"), new(8009, "Chromecast"), new(8060, "Roku"),
        new(8080, "HTTP alternativo", "pagina web o proxy"), new(8081, "HTTP alternativo"), new(8086, "InfluxDB"), new(8088, "HTTP alternativo"),
        new(8123, "Home Assistant"), new(8200, "DLNA (MiniDLNA)"), new(8443, "HTTPS alternativo"), new(8554, "RTSP alternativo"),
        new(8883, "MQTT cifrato"), new(8888, "HTTP alternativo"), new(9000, "HTTP alternativo / Portainer"), new(9090, "Pannello web"),
        new(9100, "Stampa diretta (RAW)", "stampanti di rete"), new(9200, "Elasticsearch"), new(9295, "PlayStation Remote Play"),
        new(10000, "Webmin"), new(32400, "Plex"), new(49152, "UPnP (servizi dinamici)"), new(49153, "UPnP"), new(51413, "BitTorrent"),
        new(55443, "Telecamere (ONVIF)"), new(62078, "iPhone (sincronizzazione)"),
    ];

    private static readonly Dictionary<int, PortInfo> ByPort = Known.ToDictionary(p => p.Port);

    /// <summary>Porte dell'analisi rapida: i servizi dell'elenco (circa 100).</summary>
    public static IReadOnlyList<int> Quick { get; } = Known.Select(p => p.Port).Order().ToArray();

    /// <summary>Porte dell'analisi completa: 1-1024 più tutti i servizi dell'elenco sopra la 1024.</summary>
    public static IReadOnlyList<int> Full { get; } = Enumerable.Range(1, 1024).Concat(Quick).Distinct().Order().ToArray();

    public static IReadOnlyList<int> Ports(PortScanDepth depth) => depth == PortScanDepth.Full ? Full : Quick;

    /// <summary>Servizio tipico della porta ("porta 1234" se non è nell'elenco).</summary>
    public static PortInfo Describe(int port) => ByPort.TryGetValue(port, out var info) ? info : new PortInfo(port, "sconosciuto");

    /// <summary>Durata stimata in secondi (prove in parallelo, attesa massima per porta chiusa o filtrata).</summary>
    public static int EstimatedSeconds(PortScanDepth depth, int parallel, double timeoutSeconds) =>
        (int)Math.Ceiling(Ports(depth).Count / (double)Math.Max(1, parallel) * timeoutSeconds);
}
