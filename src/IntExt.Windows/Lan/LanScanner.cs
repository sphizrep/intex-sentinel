using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Lan;

namespace IntExt.Windows.Lan;

/// <summary>La scheda di rete collegata alla rete di casa: indirizzo del PC, maschera, router.</summary>
public sealed record LanInterface(int Index, string Name, IPAddress Address, int PrefixLength, IPAddress? Gateway, string? Mac)
{
    public string Description => LanSubnet.Describe(Address, PrefixLength);
}

/// <summary>
/// Scoperta dei dispositivi della rete di casa, da utente normale (nessun privilegio di amministratore,
/// nessuna modifica al firewall):
/// tabella ARP di Windows (GetIpNetTable2), ping a ogni indirizzo della rete per svegliare i dispositivi
/// (anche chi non risponde al ping risponde all'ARP e finisce nella tabella), nomi chiesti direttamente al
/// dispositivo con NetBIOS e mDNS. Nessuna domanda al DNS, che potrebbe essere un server esterno.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class LanScanner
{
    private const int PingTimeoutMs = 700;
    private const int PingParallel = 64;
    private const int NameTimeoutMs = 800;

    /// <summary>
    /// Le schede di rete attive con un indirizzo IPv4 privato, quelle con un router per prime
    /// (di solito c'è una sola rete di casa: Wi-Fi o cavo).
    /// </summary>
    public static IReadOnlyList<LanInterface> Interfaces()
    {
        var list = new List<(LanInterface Lan, bool Preferred)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            IPInterfaceProperties props;
            int index;
            try
            {
                props = nic.GetIPProperties();
                index = props.GetIPv4Properties()?.Index ?? -1;
            }
            catch (NetworkInformationException)
            {
                continue;
            }
            if (index < 0) continue;
            var gateway = props.GatewayAddresses.Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            var mac = MacAddresses.FromBytes(nic.GetPhysicalAddress().GetAddressBytes());
            foreach (var u in props.UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork || !LanSubnet.IsPrivate(u.Address)) continue;
                var lan = new LanInterface(index, nic.Name, u.Address, u.PrefixLength, gateway, mac);
                // Le schede virtuali (Hyper-V, WSL, VPN) di solito non hanno router: vengono dopo.
                list.Add((lan, gateway is not null && nic.NetworkInterfaceType is NetworkInterfaceType.Ethernet
                    or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet));
            }
        }
        return list.OrderByDescending(l => l.Preferred).ThenByDescending(l => l.Lan.Gateway is not null).Select(l => l.Lan).ToList();
    }

    /// <summary>La tabella dei vicini di Windows, come "arp -a" più le voci IPv6 ("netsh interface ipv6 show neighbors"). Solo lettura.</summary>
    public static List<NeighborEntry> ReadNeighbors()
    {
        var error = GetIpNetTable2(0, out var table); // AF_UNSPEC: IPv4 (ARP) e IPv6 (Neighbor Discovery)
        if (error != 0 || table == IntPtr.Zero) return [];
        try
        {
            var count = Marshal.ReadInt32(table);
            var size = NeighborTableParser.FirstRow + count * NeighborTableParser.RowSize;
            var bytes = new byte[size];
            Marshal.Copy(table, bytes, 0, size);
            return NeighborTableParser.Parse(bytes);
        }
        finally
        {
            FreeMibTable(table);
        }
    }

    /// <summary>
    /// Un ping a ogni indirizzo (al massimo 64 alla volta, 0,7 secondi di attesa): circa 3 secondi per una rete /24.
    /// Ritorna gli indirizzi che hanno risposto. <paramref name="progress"/> riceve (indirizzi provati, risposte) a ogni ping.
    /// </summary>
    public static async Task<HashSet<string>> PingSweepAsync(IReadOnlyList<IPAddress> hosts, CancellationToken cancel,
        IProgress<(int Done, int Replied)>? progress = null)
    {
        var replied = new HashSet<string>();
        var done = 0;
        using var gate = new SemaphoreSlim(PingParallel);
        var tasks = hosts.Select(async host =>
        {
            await gate.WaitAsync(cancel);
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(host, TimeSpan.FromMilliseconds(PingTimeoutMs), null, null, cancel);
                if (reply.Status == IPStatus.Success)
                    lock (replied) replied.Add(host.ToString());
            }
            catch (Exception ex) when (ex is PingException or InvalidOperationException or SocketException)
            {
            }
            finally
            {
                gate.Release();
                if (progress is not null)
                {
                    int count;
                    lock (replied) count = replied.Count;
                    progress.Report((Interlocked.Increment(ref done), count));
                }
            }
        });
        await Task.WhenAll(tasks);
        return replied;
    }

    /// <summary>
    /// Chiede il nome direttamente al dispositivo: prima NetBIOS (porta 137), poi mDNS (porta 5353).
    /// Il socket è legato all'indirizzo del PC nella rete di casa, così le domande non escono da altre schede.
    /// </summary>
    public static async Task<string?> QueryNameAsync(IPAddress local, IPAddress target, CancellationToken cancel)
    {
        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        var name = await AskAsync(local, target, NameQueries.NetBiosPort, NameQueries.NetBiosStatusRequest(id), cancel);
        if (name is not null && NameQueries.ParseNetBiosStatus(name) is { } n) return n;
        var mdns = await AskAsync(local, target, NameQueries.MdnsPort, NameQueries.MdnsReverseRequest(target, id), cancel);
        return mdns is null ? null : NameQueries.ParseMdnsReverse(mdns);
    }

    private static async Task<byte[]?> AskAsync(IPAddress local, IPAddress target, int port, byte[] request, CancellationToken cancel)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(local, 0));
            var remote = new IPEndPoint(target, port);
            await udp.SendAsync(request, remote, cancel);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(NameTimeoutMs);
            while (true)
            {
                var result = await udp.ReceiveAsync(timeout.Token);
                if (result.RemoteEndPoint.Address.Equals(target)) return result.Buffer;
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

    [LibraryImport("iphlpapi.dll")]
    private static partial int GetIpNetTable2(ushort family, out IntPtr table);

    [LibraryImport("iphlpapi.dll")]
    private static partial void FreeMibTable(IntPtr memory);
}
