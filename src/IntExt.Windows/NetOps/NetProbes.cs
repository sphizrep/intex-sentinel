using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;

namespace IntExt.Windows.NetOps;

/// <summary>Una risposta (o la sua mancanza) a un ping.</summary>
public sealed record PingResult(int Sequence, DateTimeOffset Time, double? Ms, string? From, string Status);

/// <summary>Una prova di un giro di traceroute: chi ha risposto a quel numero di salti e in quanto tempo.</summary>
public sealed record HopReply(int Ttl, string? Address, double? Ms, bool Destination);

/// <summary>Esito della prova di una porta TCP.</summary>
public sealed record PortResult(int Port, bool Open, double? Ms);

/// <summary>
/// Strumenti del Net-Ops Center, da utente normale: niente privilegi di amministratore, niente regole del firewall,
/// niente driver. Ping e traceroute usano l'ICMP di Windows (System.Net.NetworkInformation.Ping, come ping.exe e
/// tracert.exe); l'analisi delle porte prova una connessione TCP e la chiude subito. Ogni prova parte solo quando
/// l'utente la lancia: nessuna sonda continua.
/// </summary>
public static class NetProbes
{
    public const int PingTimeoutMs = 2000;
    public const int HopTimeoutMs = 1500;
    public const int MaxHops = 30;
    private static readonly byte[] Payload = Encoding.ASCII.GetBytes("IntExtMonitor-NetOps-32-bytes!!!"); // 32 byte come ping.exe

    /// <summary>Risolve un nome con il DNS di Windows (preferisce IPv4); null se non si risolve.</summary>
    public static async Task<IPAddress?> ResolveAsync(NetTarget target, CancellationToken cancel)
    {
        if (target.Address is { } ip) return ip;
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(target.HostName!, cancel);
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>Un ping (ICMP echo). Il tempo si misura con un cronometro: Windows non lo dà per alcune risposte.</summary>
    public static async Task<PingResult> PingOnceAsync(IPAddress address, int sequence, int ttl = 128, int timeoutMs = PingTimeoutMs)
    {
        using var ping = new Ping();
        var watch = Stopwatch.StartNew();
        try
        {
            var reply = await ping.SendPingAsync(address, timeoutMs, Payload, new PingOptions(ttl, dontFragment: false));
            watch.Stop();
            var ms = reply.Status == IPStatus.Success ? (reply.RoundtripTime > 0 ? reply.RoundtripTime : watch.Elapsed.TotalMilliseconds) : (double?)null;
            return new PingResult(sequence, DateTimeOffset.Now, ms, reply.Address?.ToString(), StatusText(reply.Status));
        }
        catch (PingException ex)
        {
            return new PingResult(sequence, DateTimeOffset.Now, null, null, ex.InnerException?.Message ?? ex.Message);
        }
    }

    /// <summary>
    /// Un giro di traceroute: un ping per ogni numero di salti da 1 a <paramref name="maxHops"/>, tutti insieme (come MTR).
    /// Si tengono i salti fino a quello in cui risponde la destinazione.
    /// </summary>
    public static async Task<IReadOnlyList<HopReply>> TraceRoundAsync(IPAddress address, int maxHops, CancellationToken cancel)
    {
        var tasks = Enumerable.Range(1, maxHops).Select(async ttl =>
        {
            using var ping = new Ping();
            var watch = Stopwatch.StartNew();
            try
            {
                var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(HopTimeoutMs), Payload, new PingOptions(ttl, true), cancel);
                watch.Stop();
                var answered = reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded
                               or IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable or IPStatus.DestinationPortUnreachable;
                if (!answered || reply.Address is null || reply.Address.Equals(IPAddress.Any)) return new HopReply(ttl, null, null, false);
                var ms = reply.Status == IPStatus.Success && reply.RoundtripTime > 0 ? reply.RoundtripTime : watch.Elapsed.TotalMilliseconds;
                return new HopReply(ttl, reply.Address.ToString(), ms, reply.Status == IPStatus.Success);
            }
            catch (PingException)
            {
                return new HopReply(ttl, null, null, false);
            }
        }).ToList();
        var replies = await Task.WhenAll(tasks);
        var end = replies.FirstOrDefault(r => r.Destination)?.Ttl ?? LastAnswered(replies);
        return replies.Where(r => r.Ttl <= end).ToList();
    }

    /// <summary>Senza risposta della destinazione: fino all'ultimo salto che ha risposto, più uno (si vede dove si ferma).</summary>
    private static int LastAnswered(HopReply[] replies) =>
        Math.Min(replies.Length, (replies.LastOrDefault(r => r.Address is not null)?.Ttl ?? 0) + 1);

    /// <summary>Nome di un indirizzo (DNS inverso), entro 2 secondi; null se non c'è.</summary>
    public static async Task<string?> ReverseAsync(string address, CancellationToken cancel)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(2000);
            var entry = await Dns.GetHostEntryAsync(address, timeout.Token);
            return entry.HostName is { Length: > 0 } name && name != address ? name : null;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Ricerca DNS: indirizzi di un nome, oppure nome di un indirizzo.</summary>
    public static async Task<(IReadOnlyList<IPAddress> Addresses, IReadOnlyList<string> Names, string? Error)> LookupAsync(NetTarget target, CancellationToken cancel)
    {
        try
        {
            if (target.Address is { } ip)
            {
                var entry = await Dns.GetHostEntryAsync(ip.ToString(), cancel);
                var names = new[] { entry.HostName }.Concat(entry.Aliases).Where(n => n.Length > 0 && n != ip.ToString()).Distinct().ToList();
                return ([ip], names, names.Count == 0 ? L.T("net-probes.no-name-registered-for-this-address") : null);
            }
            var host = await Dns.GetHostEntryAsync(target.HostName!, cancel);
            var list = host.AddressList.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToList();
            var aliases = host.HostName is { Length: > 0 } h && !h.Equals(target.HostName, StringComparison.OrdinalIgnoreCase) ? new List<string> { h } : new();
            return (list, aliases, list.Count == 0 ? L.T("net-probes.name-exists-but-has-no-addresses") : null);
        }
        catch (SocketException ex)
        {
            return ([], [], ex.SocketErrorCode == SocketError.HostNotFound ? L.T("net-probes.name-or-address-not-found") : ex.Message);
        }
    }

    /// <summary>
    /// Analisi delle porte TCP di un dispositivo della rete di casa: per ogni porta una connessione che si chiude subito,
    /// <paramref name="parallel"/> alla volta. Rifiuta gli indirizzi che non sono della rete locale.
    /// </summary>
    public static async Task ScanPortsAsync(IPAddress address, IReadOnlyList<int> ports, int parallel, int timeoutMs,
        Action<PortResult> onResult, CancellationToken cancel)
    {
        if (NetTarget.ScopeOf(address) is not (TargetScope.Local or TargetScope.Loopback))
            throw new InvalidOperationException(L.T("net-probes.port-scans-are-only-allowed-on"));
        await Parallel.ForEachAsync(ports, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = cancel }, async (port, ct) =>
        {
            onResult(await TryConnectAsync(address, port, timeoutMs, ct));
        });
    }

    public static async Task<PortResult> TryConnectAsync(IPAddress address, int port, int timeoutMs, CancellationToken cancel)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, LingerState = new LingerOption(true, 0) };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(timeoutMs);
        var watch = Stopwatch.StartNew();
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token);
            return new PortResult(port, true, watch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new PortResult(port, false, null);
        }
        catch (SocketException)
        {
            return new PortResult(port, false, null);
        }
    }

    /// <summary>"Accendi da remoto": il pacchetto magico in broadcast nella rete di casa (UDP 9), dalla scheda della rete di casa.</summary>
    public static async Task<string?> WakeAsync(string mac, IPAddress local, int prefixLength)
    {
        if (WakeOnLan.MagicPacket(mac) is not { } packet) return L.T("net-probes.mac-not-valid");
        if (!LanSubnet.IsPrivate(local)) return L.T("net-probes.pc-isnt-connected-to-home-network");
        var b = local.GetAddressBytes();
        var prefix = Math.Clamp(prefixLength, 8, 30);
        var mask = uint.MaxValue << (32 - prefix);
        var self = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
        var broadcast = (self & mask) | ~mask;
        var target = new IPAddress([(byte)(broadcast >> 24), (byte)(broadcast >> 16), (byte)(broadcast >> 8), (byte)broadcast]);
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0)) { EnableBroadcast = true };
            // Due invii, come fanno le app di Wake-on-LAN: un pacchetto UDP può perdersi.
            for (var i = 0; i < 2; i++) await udp.SendAsync(packet, new IPEndPoint(target, WakeOnLan.Port));
            return null;
        }
        catch (SocketException ex)
        {
            return ex.Message;
        }
    }

    public static string StatusText(IPStatus status) => status switch
    {
        IPStatus.Success => L.T("net-probes.answer"),
        IPStatus.TimedOut => L.T("net-probes.no-answer"),
        IPStatus.DestinationHostUnreachable => L.T("net-probes.device-unreachable"),
        IPStatus.DestinationNetworkUnreachable => L.T("net-probes.network-unreachable"),
        IPStatus.TtlExpired or IPStatus.TimeExceeded => L.T("net-probes.too-many-hops"),
        IPStatus.PacketTooBig => L.T("net-probes.packet-too-large"),
        _ => status.ToString(),
    };

    private static HttpClient Http() => new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(3),
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = DeviceDiscovery.MaxDescriptionBytes,
    };

    /// <summary>
    /// Lettura UPnP del router (solo azioni di lettura, solo verso <paramref name="gateway"/>, indirizzo privato): descrizione,
    /// IP pubblico, stato e durata della linea, collegamento fisico e velocità, contatori del traffico e, se
    /// <paramref name="mappings"/>, le porte aperte verso Internet. <paramref name="location"/> è l'indirizzo della descrizione
    /// trovato la volta prima (null = ricerca SSDP). Restituisce anche l'indirizzo da riusare (null se il router non risponde).
    /// </summary>
    public static async Task<(RouterReading Reading, Uri? Location)> ReadRouterAsync(IPAddress local, IPAddress gateway, Uri? location, bool mappings,
        CancellationToken cancel)
    {
        if (!LanSubnet.IsPrivate(gateway)) throw new InvalidOperationException(L.T("net-probes.router-has-no-home-network-address"));
        var reading = new RouterReading { Time = DateTimeOffset.Now };
        if (location is not null && (!IPAddress.TryParse(location.Host, out var host) || !host.Equals(gateway))) location = null;
        if (location is null)
        {
            if (await FindIgdAsync(local, gateway, cancel) is not { } found) return (reading, null);
            location = found;
        }
        using var http = Http();
        try
        {
            var xml = await http.GetStringAsync(location, cancel);
            reading.UpnpFound = true;
            if (DeviceDiscovery.ParseDescription(xml) is { } profile)
            {
                reading.Name = profile.FriendlyName;
                reading.Model = profile.ModelText;
            }
            var services = UpnpGateway.Services(xml, location);
            if (UpnpGateway.Connection(services) is { } conn)
            {
                if (await SoapAsync(http, conn, "GetExternalIPAddress", null, cancel) is { } ext && UpnpGateway.ExternalAddress(ext) is { } ip)
                    reading.ExternalIp = ip.ToString();
                if (await SoapAsync(http, conn, "GetStatusInfo", null, cancel) is { } status)
                    (reading.LineStatus, reading.LineUptime) = UpnpGateway.Status(status);
                if (mappings)
                {
                    reading.MappingsRead = true;
                    await ReadMappingsAsync(http, conn, reading, cancel);
                }
            }
            if (UpnpGateway.CommonInterface(services) is { } common)
            {
                if (await SoapAsync(http, common, "GetTotalBytesReceived", null, cancel) is { } rx) reading.BytesReceived = UpnpGateway.Bytes(rx, "NewTotalBytesReceived");
                if (await SoapAsync(http, common, "GetTotalBytesSent", null, cancel) is { } tx) reading.BytesSent = UpnpGateway.Bytes(tx, "NewTotalBytesSent");
                if (await SoapAsync(http, common, "GetCommonLinkProperties", null, cancel) is { } link)
                    (reading.AccessType, reading.MaxUpBps, reading.MaxDownBps, reading.PhysicalLink) = UpnpGateway.Link(link);
            }
            return (reading, location);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException && !cancel.IsCancellationRequested)
        {
            // Descrizione non raggiungibile: la prossima volta si rifà la ricerca.
            return (reading, null);
        }
    }

    private static async Task ReadMappingsAsync(HttpClient http, UpnpService conn, RouterReading report, CancellationToken cancel)
    {
        for (var i = 0; i < 64; i++)
        {
            var (values, fault) = await SoapRawAsync(http, conn, "GetGenericPortMappingEntry", [("NewPortMappingIndex", i.ToString(System.Globalization.CultureInfo.InvariantCulture))], cancel);
            if (values is null)
            {
                // 713 (SpecifiedArrayIndexInvalid) o 714 = fine dell'elenco: l'elenco si legge, anche se vuoto.
                if (fault is 713 or 714 || i > 0) report.MappingsReadable = true;
                return;
            }
            report.MappingsReadable = true;
            if (UpnpGateway.Mapping(values) is { } mapping) report.Mappings.Add(mapping);
        }
    }

    private static async Task<IReadOnlyDictionary<string, string>?> SoapAsync(HttpClient http, UpnpService service, string action,
        IReadOnlyList<(string, string)>? args, CancellationToken cancel) => (await SoapRawAsync(http, service, action, args, cancel)).Values;

    private static async Task<(IReadOnlyDictionary<string, string>? Values, int? Fault)> SoapRawAsync(HttpClient http, UpnpService service, string action,
        IReadOnlyList<(string, string)>? args, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, service.ControlUrl)
            {
                Content = new StringContent(UpnpGateway.SoapBody(service.ServiceType, action, args), Encoding.UTF8, "text/xml"),
            };
            request.Headers.TryAddWithoutValidation("SOAPAction", UpnpGateway.SoapAction(service.ServiceType, action));
            using var response = await http.SendAsync(request, cancel);
            var xml = await response.Content.ReadAsStringAsync(cancel);
            return response.IsSuccessStatusCode ? (UpnpGateway.ParseResponse(xml), null) : (null, UpnpGateway.FaultCode(xml));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException && !cancel.IsCancellationRequested)
        {
            return (null, null);
        }
    }

    /// <summary>Ricerca SSDP del router (dispositivo "InternetGatewayDevice"): diretta al router e al gruppo multicast; vale solo la sua risposta.</summary>
    private static async Task<Uri?> FindIgdAsync(IPAddress local, IPAddress gateway, CancellationToken cancel)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            const int SioUdpConnReset = -1744830452;
            udp.Client.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
            foreach (var target in new[] { UpnpGateway.IgdSearchTarget, UpnpGateway.IgdSearchTarget2 })
            {
                var search = Encoding.ASCII.GetBytes(
                    "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + target + "\r\n\r\n");
                await udp.SendAsync(search, new IPEndPoint(gateway, DeviceDiscovery.SsdpPort), cancel);
                await udp.SendAsync(search, new IPEndPoint(DeviceDiscovery.SsdpGroup, DeviceDiscovery.SsdpPort), cancel);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(3000);
            while (true)
            {
                var result = await udp.ReceiveAsync(timeout.Token);
                var from = result.RemoteEndPoint.Address;
                if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
                if (!from.Equals(gateway)) continue;
                if (DeviceDiscovery.ParseSsdp(result.Buffer) is { } response && DeviceDiscovery.SafeLocation(response.Location, from) is { } uri)
                    return uri;
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }
}
