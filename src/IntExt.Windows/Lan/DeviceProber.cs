using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using IntExt.Core.Lan;

namespace IntExt.Windows.Lan;

/// <summary>
/// Chiede ai dispositivi della rete di casa come si presentano, da utente normale (nessun privilegio di amministratore,
/// nessuna regola del firewall, nessun driver):
/// <list type="bullet">
/// <item>mDNS (Bonjour/Zeroconf): una domanda al gruppo 224.0.0.251 porta 5353, "quali servizi ci sono?", poi i servizi trovati.
/// Rispondono stampanti, TV, Chromecast, Apple, altoparlanti, dispositivi domotici.</item>
/// <item>SSDP (UPnP): una domanda "M-SEARCH" al gruppo 239.255.255.250 porta 1900. Rispondono TV, decoder, NAS, router,
/// console; ognuno indica dove leggere la sua descrizione (XML con nome, produttore e modello), che si legge con una
/// richiesta HTTP diretta al dispositivo, solo se l'indirizzo è il suo nella rete di casa.</item>
/// </list>
/// I pacchetti partono dalla scheda della rete di casa (socket legato al suo indirizzo) e non escono dalla rete locale:
/// i gruppi multicast usati non attraversano il router. Le risposte arrivano entro 3 secondi, finestra in cui il Firewall
/// di Windows lascia passare le risposte dirette a una domanda multicast.
/// </summary>
[SupportedOSPlatform("windows")]
public static class DeviceProber
{
    private static readonly TimeSpan MdnsListen = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan SsdpListen = TimeSpan.FromMilliseconds(2800);
    private static readonly TimeSpan DescriptionTimeout = TimeSpan.FromSeconds(3);
    private const int MaxDescriptions = 64;

    /// <summary>Tipi di servizio comuni chiesti subito, insieme all'elenco generale (alcuni dispositivi non rispondono a quello).</summary>
    private static readonly string[] CommonServices =
    [
        "_googlecast._tcp.local", "_airplay._tcp.local", "_raop._tcp.local", "_ipp._tcp.local", "_printer._tcp.local",
        "_pdl-datastream._tcp.local", "_hap._tcp.local", "_companion-link._tcp.local", "_device-info._tcp.local",
        "_smb._tcp.local", "_sonos._tcp.local", "_spotify-connect._tcp.local", "_amzn-wplay._tcp.local",
        "_androidtvremote2._tcp.local", "_workstation._tcp.local", "_matter._tcp.local", "_hue._tcp.local",
    ];

    /// <summary>
    /// Scoperta completa (circa 3-6 secondi). <paramref name="wantDescription"/> decide per quale IP leggere la
    /// descrizione UPnP (per non rileggerla a ogni scansione). Ritorna, per IPv4 del dispositivo, come si è presentato.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, DeviceProfile>> DiscoverAsync(IPAddress local, Func<string, bool> wantDescription, CancellationToken cancel)
    {
        var now = DateTimeOffset.Now;
        var mdnsTask = MdnsAsync(local, cancel);
        var ssdpTask = SsdpAsync(local, cancel);
        await Task.WhenAll(mdnsTask, ssdpTask);

        var collector = new DeviceDiscovery.Collector();
        foreach (var (source, records) in mdnsTask.Result) collector.AddMdns(source, records, now);
        foreach (var (source, response) in ssdpTask.Result) collector.AddSsdp(source, response, now);

        // Una descrizione per dispositivo, preferendo quella del dispositivo principale ("upnp:rootdevice").
        var locations = ssdpTask.Result
            .Select(r => (r.Source, Uri: DeviceDiscovery.SafeLocation(r.Response.Location, r.Source), Root: r.Response.SearchTarget == "upnp:rootdevice"))
            .Where(r => r.Uri is not null && wantDescription(r.Source.ToString()))
            .GroupBy(r => r.Source)
            .Select(g => (Source: g.Key, Uri: g.OrderByDescending(r => r.Root).First().Uri!))
            .Take(MaxDescriptions)
            .ToList();
        if (locations.Count > 0)
        {
            using var http = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false, // mai attraverso un proxy: la richiesta va solo al dispositivo
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = DescriptionTimeout,
            })
            {
                Timeout = DescriptionTimeout,
                MaxResponseContentBufferSize = DeviceDiscovery.MaxDescriptionBytes,
            };
            using var gate = new SemaphoreSlim(8);
            var descriptions = await Task.WhenAll(locations.Select(async l =>
            {
                await gate.WaitAsync(cancel);
                try
                {
                    var xml = await http.GetStringAsync(l.Uri, cancel);
                    return (l.Source, Profile: DeviceDiscovery.ParseDescription(xml));
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException && !cancel.IsCancellationRequested)
                {
                    return (l.Source, Profile: (DeviceProfile?)null);
                }
                finally
                {
                    gate.Release();
                }
            }));
            foreach (var (source, profile) in descriptions)
                if (profile is not null) collector.AddDescription(source, profile, DateTimeOffset.Now);
        }
        return collector.Finish();
    }

    private static UdpClient Socket(IPAddress local, int ttl)
    {
        var udp = new UdpClient(new IPEndPoint(local, 0));
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, ttl);
        udp.MulticastLoopback = false;
        // Senza questa opzione Windows interrompe la ricezione se un dispositivo risponde "porta irraggiungibile".
        const int SioUdpConnReset = -1744830452;
        udp.Client.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
        return udp;
    }

    private static async Task<List<(IPAddress Source, List<DnsRecord> Records)>> MdnsAsync(IPAddress local, CancellationToken cancel)
    {
        var results = new List<(IPAddress, List<DnsRecord>)>();
        try
        {
            using var udp = Socket(local, 255);
            var group = new IPEndPoint(DeviceDiscovery.MdnsGroup, NameQueries.MdnsPort);
            var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DnsMessage.ServicesQuery };
            asked.UnionWith(CommonServices);
            await udp.SendAsync(DnsMessage.Query([DnsMessage.ServicesQuery, .. CommonServices], DnsRecord.Ptr), group, cancel);
            await ListenAsync(udp, MdnsListen, (from, data) =>
            {
                var records = DnsMessage.ParseRecords(data);
                if (records.Count > 0) results.Add((from, records));
            }, cancel);

            // Secondo giro: i tipi di servizio annunciati che non erano tra quelli già chiesti.
            var more = DeviceDiscovery.ServiceTypesIn(results.SelectMany(r => r.Item2))
                .Select(t => t + ".local").Where(asked.Add).Take(24).ToList();
            if (more.Count > 0)
            {
                await udp.SendAsync(DnsMessage.Query(more, DnsRecord.Ptr), group, cancel);
                await ListenAsync(udp, MdnsListen, (from, data) =>
                {
                    var records = DnsMessage.ParseRecords(data);
                    if (records.Count > 0) results.Add((from, records));
                }, cancel);
            }
        }
        catch (SocketException)
        {
            // Rete non disponibile o multicast non permesso su questa scheda: niente mDNS questa volta.
        }
        return results;
    }

    private static async Task<List<(IPAddress Source, SsdpResponse Response)>> SsdpAsync(IPAddress local, CancellationToken cancel)
    {
        var results = new List<(IPAddress, SsdpResponse)>();
        try
        {
            using var udp = Socket(local, 2);
            var group = new IPEndPoint(DeviceDiscovery.SsdpGroup, DeviceDiscovery.SsdpPort);
            var search = DeviceDiscovery.SsdpSearch();
            await udp.SendAsync(search, group, cancel);
            await Task.Delay(150, cancel);
            await udp.SendAsync(search, group, cancel); // UDP può perdere pacchetti: la domanda si ripete una volta
            await ListenAsync(udp, SsdpListen, (from, data) =>
            {
                if (results.Count < 2000 && DeviceDiscovery.ParseSsdp(data) is { } response) results.Add((from, response));
            }, cancel);
        }
        catch (SocketException)
        {
        }
        return results;
    }

    /// <summary>Riceve per il tempo indicato; considera solo risposte da indirizzi IPv4 privati (la rete di casa).</summary>
    private static async Task ListenAsync(UdpClient udp, TimeSpan duration, Action<IPAddress, byte[]> onPacket, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(duration);
        try
        {
            while (true)
            {
                var result = await udp.ReceiveAsync(timeout.Token);
                var from = result.RemoteEndPoint.Address;
                if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
                if (from.AddressFamily == AddressFamily.InterNetwork && LanSubnet.IsPrivate(from)) onPacket(from, result.Buffer);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
        }
        catch (SocketException)
        {
            // Su Windows una risposta "porta irraggiungibile" interrompe la ricezione: si tiene quello arrivato.
        }
    }
}
