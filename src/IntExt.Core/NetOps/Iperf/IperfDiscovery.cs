using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace IntExt.Core.NetOps.Iperf;

/// <summary>Un altro InteX trovato in «Ricevi test» sulla rete di casa.</summary>
public sealed record DiscoveredReceiver(IPAddress Address, string Name, int Port, bool NeedsCode, string? Version)
{
    public string Label => $"{Name} · {Address}" + (NeedsCode ? L.T("iperf-discovery.asks-for-code") : "");
}

/// <summary>
/// Come due InteX si trovano sulla rete di casa: chi vuole misurare manda una domanda in broadcast alla porta 5201 UDP
/// (la stessa del test, quindi un solo permesso del firewall sul PC che riceve) e ogni InteX in «Ricevi test» risponde
/// direttamente con il suo nome. Il PC che chiede non riceve niente di non richiesto: Windows lascia passare la risposta
/// a un suo broadcast per pochi secondi. Nessun dato esce di casa: i broadcast non attraversano il router.
/// Non si usa mDNS (porta 5353) perché su Windows la tiene già il servizio DNS di sistema e servirebbe un secondo permesso.
/// </summary>
public static class IperfDiscovery
{
    private static readonly byte[] Query = Encoding.ASCII.GetBytes("INTEX-THROUGHPUT?1");
    private static readonly byte[] ReplyHead = Encoding.ASCII.GetBytes("INTEX-THROUGHPUT!1\n");
    private const int MaxNameLength = 64;

    public static bool IsQuery(ReadOnlySpan<byte> data) => data.SequenceEqual(Query);

    public static byte[] Reply(string name, int port, bool needsCode, string? version)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { name = Trim(name), port, code = needsCode, version });
        return [.. ReplyHead, .. json];
    }

    public static DiscoveredReceiver? ParseReply(IPAddress from, ReadOnlySpan<byte> data)
    {
        if (data.Length > 1024 || !data.StartsWith(ReplyHead)) return null;
        try
        {
            using var doc = JsonDocument.Parse(data[ReplyHead.Length..].ToArray());
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? Trim(n.GetString()!) : from.ToString();
            var port = root.TryGetProperty("port", out var p) && p.TryGetInt32(out var pv) && pv is > 0 and < 65536 ? pv : IperfWire.DefaultPort;
            var code = !root.TryGetProperty("code", out var c) || c.ValueKind != JsonValueKind.False;
            var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? Trim(v.GetString()!) : null;
            return new DiscoveredReceiver(from, name.Length == 0 ? from.ToString() : name, port, code, version);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Nome dell'altro PC senza caratteri di controllo e non più lungo di 64 caratteri (arriva dalla rete).</summary>
    private static string Trim(string text)
    {
        var clean = new string(text.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return clean.Length > MaxNameLength ? clean[..MaxNameLength] : clean;
    }

    /// <summary>Indirizzi di broadcast delle schede di rete attive (192.168.1.255 …) più 255.255.255.255.</summary>
    public static IReadOnlyList<IPAddress> BroadcastAddresses()
    {
        var list = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask is null || !IperfWire.IsAllowedPeer(u.Address)) continue;
                    list.Add(Broadcast(u.Address, u.IPv4Mask));
                }
            }
        }
        catch (NetworkInformationException) { }
        return list.Distinct().ToList();
    }

    public static IPAddress Broadcast(IPAddress address, IPAddress mask)
    {
        var a = address.GetAddressBytes();
        var m = mask.GetAddressBytes();
        for (var i = 0; i < 4; i++) a[i] = (byte)(a[i] | ~m[i]);
        return new IPAddress(a);
    }

    private static HashSet<IPAddress> LocalAddresses()
    {
        var set = new HashSet<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                    set.Add(u.Address);
        }
        catch (NetworkInformationException) { }
        return set;
    }

    /// <summary>
    /// Cerca gli InteX in «Ricevi test» per <paramref name="wait"/> (la domanda parte due volte). Solo indirizzi della rete
    /// di casa; questo PC escluso, salvo <paramref name="includeSelf"/> (prove). Il tempo parte dalla prima domanda spedita e
    /// alla fine si leggono anche le risposte già arrivate: su un PC molto carico prima si perdevano.
    /// </summary>
    public static async Task<IReadOnlyList<DiscoveredReceiver>> FindAsync(TimeSpan wait, int port = IperfWire.DefaultPort,
        IEnumerable<IPAddress>? targets = null, bool includeSelf = false, CancellationToken cancel = default)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
        IperfClient.IgnoreUdpReset(s);
        s.Bind(new IPEndPoint(IPAddress.Any, 0));
        var destinations = (targets ?? BroadcastAddresses()).Select(a => new IPEndPoint(a, port)).ToList();
        var local = includeSelf ? [] : LocalAddresses();
        var found = new Dictionary<IPAddress, DiscoveredReceiver>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        async Task AskAsync()
        {
            foreach (var d in destinations)
            {
                try { await s.SendToAsync(Query, SocketFlags.None, d, cts.Token); }
                catch (SocketException) { } // una scheda senza rete non ferma le altre
            }
        }
        async Task AskAgainAsync()
        {
            try
            {
                await Task.Delay(400, cts.Token);
                await AskAsync();
            }
            catch (OperationCanceledException) { }
        }
        await AskAsync();
        cts.CancelAfter(wait);
        var sender = Task.Run(AskAgainAsync, CancellationToken.None);
        var buffer = new byte[2048];
        void Add(EndPoint remote, int bytes)
        {
            var from = ((IPEndPoint)remote).Address;
            if (from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
            if (!IperfWire.IsAllowedPeer(from) || local.Contains(from)) return;
            if (ParseReply(from, buffer.AsSpan(0, bytes)) is { } hit) found[from] = hit;
        }
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var r = await s.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), cts.Token);
                Add(r.RemoteEndPoint, r.ReceivedBytes);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
        await sender;
        try
        {
            // Al massimo 256: chi manda pacchetti a raffica non può tenere aperta la ricerca.
            for (var i = 0; i < 256 && !cancel.IsCancellationRequested && s.Available > 0; i++)
            {
                EndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                var bytes = s.ReceiveFrom(buffer, ref remote);
                Add(remote, bytes);
            }
        }
        catch (SocketException) { }
        return found.Values.OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
