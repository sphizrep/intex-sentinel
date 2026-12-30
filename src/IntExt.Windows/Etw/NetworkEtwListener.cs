using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using IntExt.Core.Connections;
using IntExt.Core.Traffic;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace IntExt.Windows.Etw;

/// <summary>
/// Ascolta in tempo reale due fonti ETW di Windows, senza driver aggiuntivi:
///  - eventi di rete (invio/ricezione TCP e UDP con PID e byte) → <see cref="TrafficCounters"/>: prima dal provider
///    "Microsoft-Windows-Kernel-Network" in una sessione normale, come il DNS; se non arriva nulla, dalla sessione
///    del kernel (NetworkTCPIP), con nome proprio o con il nome classico "NT Kernel Logger";
///  - client DNS di Windows (risposte alle query) → <see cref="HostNameCache"/>.
/// Richiede privilegi di amministratore: per questo gira nel servizio.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class NetworkEtwListener(TrafficCounters traffic, HostNameCache hosts) : IDisposable
{
    private const string KernelSessionName = "IntExtMonitor-Network";
    private const string KernelNetworkSessionName = "IntExtMonitor-KernelNetwork";
    private const string KernelNetworkProvider = "Microsoft-Windows-Kernel-Network";
    private static readonly Guid KernelNetworkGuid = new("7dd42a49-5329-4832-8dfd-43d979153a88");
    private long _rawNetworkEvents;

    /// <summary>Eventi ricevuti dalla fonte di rete attuale, anche se non interpretati (diagnostica e scelta della fonte).</summary>
    public long RawNetworkEvents => Interlocked.Read(ref _rawNetworkEvents);
    private const string DnsSessionName = "IntExtMonitor-Dns";
    private const string DnsClientProvider = "Microsoft-Windows-DNS-Client";
    private const int DnsQueryCompletedEventId = 3008;

    private volatile TraceEventSession? _kernel;
    private TraceEventSession? _dns;
    private HashSet<IPAddress> _localAddresses = new();
    private DateTime _localAddressesAt = DateTime.MinValue;

    public bool TrafficRunning { get; private set; }

    /// <summary>Fonte attuale degli eventi di rete, per il log e la diagnostica.</summary>
    public string TrafficSource { get; private set; } = L.T("network-etw-listener.none");
    public bool DnsRunning { get; private set; }

    /// <summary>Errori non fatali (es. sessione non avviabile), per il log del servizio.</summary>
    public event Action<string, Exception>? Error;

    public void Start()
    {
        if (!(TraceEventSession.IsElevated() ?? false))
            throw new UnauthorizedAccessException(L.T("network-etw-listener.etw-sessions-need-administrator-privileges"));

        StartKernelNetwork();
        StartDns();
    }

    private void StartDns()
    {
        DnsRunning = true; // subito, così un controllo ravvicinato non la riavvia due volte
        var generation = Interlocked.Increment(ref _dnsGeneration);
        StartThread("DNS", () =>
        {
            TraceEventSession? session = null;
            try
            {
                // Il costruttore chiude un'eventuale sessione omonima rimasta aperta.
                session = new TraceEventSession(DnsSessionName) { StopOnDispose = true };
                _dns = session;
                session.Source.Dynamic.All += OnDnsEvent;
                session.EnableProvider(DnsClientProvider);
                session.Source.Process();
            }
            finally
            {
                if (Volatile.Read(ref _dnsGeneration) == generation) DnsRunning = false;
            }
        });
    }

    private volatile bool _disposed;

    // Una sessione già sostituita (cambio di fonte o riavvio) non deve segnare come ferma quella nuova.
    private int _trafficGeneration;
    private int _dnsGeneration;

    /// <summary>
    /// Fa ripartire le sessioni che si sono fermate (chiuse da Windows, da un altro strumento o per un errore): senza,
    /// byte, UDP e nomi host resterebbero spenti fino al riavvio del servizio. Ritorna i nomi di quelle riavviate.
    /// </summary>
    public IReadOnlyList<string> RestartStopped()
    {
        var restarted = new List<string>();
        if (_disposed) return restarted;
        if (!TrafficRunning)
        {
            _kernel?.Dispose();
            if (TrafficSource == KernelNetworkProvider) StartKernelNetwork(keepCount: true);
            else StartKernel(TrafficSource == KernelSessionName ? KernelSessionName : KernelTraceEventParser.KernelSessionName, keepCount: true);
            restarted.Add(L.T("network-etw-listener.traffic"));
        }
        if (!DnsRunning)
        {
            _dns?.Dispose();
            StartDns();
            restarted.Add("DNS");
        }
        return restarted;
    }

    /// <summary>
    /// Passa alla fonte successiva se quella attuale non riceve eventi: provider Kernel-Network → sessione del
    /// kernel con nome proprio → "NT Kernel Logger". Ritorna false se erano già state provate tutte.
    /// </summary>
    public bool TryNextTrafficSource()
    {
        _tried.Add($"{ShortName(TrafficSource)} {RawNetworkEvents}");
        _kernel?.Dispose();
        switch (TrafficSource)
        {
            case KernelNetworkProvider:
                StartKernel(KernelSessionName);
                return true;
            case KernelSessionName:
                StartKernel(KernelTraceEventParser.KernelSessionName);
                return true;
            default:
                return false;
        }
    }

    private void StartKernelNetwork(bool keepCount = false)
    {
        TrafficSource = KernelNetworkProvider;
        if (!keepCount) Interlocked.Exchange(ref _rawNetworkEvents, 0);
        TrafficRunning = true; // subito, così un controllo ravvicinato non la riavvia due volte
        var generation = Interlocked.Increment(ref _trafficGeneration);
        StartThread(L.T("network-etw-listener.traffic"), () =>
        {
            TraceEventSession? session = null;
            try
            {
                session = new TraceEventSession(KernelNetworkSessionName) { StopOnDispose = true };
                _kernel = session;
                // AllEvents riceve ogni evento anche se TraceEvent non sa interpretarne i campi: li leggiamo noi dai byte.
                session.Source.AllEvents += OnKernelNetworkEvent;
                // Tutte le parole chiave (IPv4 0x10, IPv6 0x20, ...), livello massimo.
                session.EnableProvider(KernelNetworkGuid, TraceEventLevel.Verbose, ulong.MaxValue);
                session.Source.Process();
            }
            finally
            {
                // Anche se la sessione cade per un errore; una sessione già sostituita non spegne quella nuova.
                if (Volatile.Read(ref _trafficGeneration) == generation) TrafficRunning = false;
            }
        });
    }

    // Eventi del provider Microsoft-Windows-Kernel-Network: TCP 10/11 (IPv4) e 26/27 (IPv6), UDP 42/43 e 58/59.
    // Tutti iniziano con PID (UInt32), size (UInt32), daddr, saddr (4 o 16 byte), dport, sport (UInt16 in ordine di rete).
    private void OnKernelNetworkEvent(TraceEvent e)
    {
        if (e.ProviderGuid != KernelNetworkGuid) return;
        Interlocked.Increment(ref _rawNetworkEvents);
        var id = (int)e.ID;
        if (_seenIds.Count < 12) lock (_seenIds) _seenIds.Add(id);
        try
        {
            var (protocol, sent, v6) = id switch
            {
                10 => (TransportProtocol.Tcp, true, false),
                11 => (TransportProtocol.Tcp, false, false),
                26 => (TransportProtocol.Tcp, true, true),
                27 => (TransportProtocol.Tcp, false, true),
                42 => (TransportProtocol.Udp, true, false),
                43 => (TransportProtocol.Udp, false, false),
                58 => (TransportProtocol.Udp, true, true),
                59 => (TransportProtocol.Udp, false, true),
                _ => ((TransportProtocol?)null, false, false),
            };
            if (protocol is null)
            {
                // TCP: tentativo di connessione 12/28, chiusura 13/29, accettazione 15/31, nuovo tentativo 16/32.
                // Non portano byte ma dicono quale programma ha aperto la connessione (anche se poi bloccata).
                var connV6 = id is 28 or 29 or 31 or 32;
                if (id is 12 or 13 or 15 or 16 || connV6)
                    if (KernelNetworkPayload.TryParse(e.EventData(), connV6, out var c, allowEmpty: true))
                        Touch(c.ProcessId, c.Source, c.SourcePort, c.Destination, c.DestinationPort);
                return;
            }
            if (KernelNetworkPayload.TryParse(e.EventData(), v6, out var p))
                Record(protocol.Value, p.ProcessId, p.Source, p.SourcePort, p.Destination, p.DestinationPort, p.Size, sent);
        }
        catch (Exception ex)
        {
            // Un evento strano non deve fermare l'ascolto: si annota e si prosegue.
            _lastError = L.T("network-etw-listener.event", id, ex.GetType().Name, ex.Message);
        }
    }

    private readonly HashSet<int> _seenIds = new();

    private void StartKernel(string sessionName, bool keepCount = false)
    {
        TrafficSource = sessionName;
        if (!keepCount) Interlocked.Exchange(ref _rawNetworkEvents, 0);
        TrafficRunning = true; // subito, così un controllo ravvicinato non la riavvia due volte
        var generation = Interlocked.Increment(ref _trafficGeneration);
        StartThread(L.T("network-etw-listener.traffic"), () =>
        {
            TraceEventSession? session = null;
            try
            {
                // Il costruttore chiude un'eventuale sessione omonima rimasta aperta da un'esecuzione precedente.
                session = new TraceEventSession(sessionName) { StopOnDispose = true };
                _kernel = session;
                session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
                session.Source.AllEvents += _ => Interlocked.Increment(ref _rawNetworkEvents);
                var k = session.Source.Kernel;
                k.TcpIpSend += e => OnTcp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: true);
                k.TcpIpRecv += e => OnTcp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: false);
                k.TcpIpSendIPV6 += e => OnTcp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: true);
                k.TcpIpRecvIPV6 += e => OnTcp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: false);
                // Eventi di connessione: il programma di una connessione brevissima senza dati.
                k.TcpIpConnect += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpConnectIPV6 += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpAccept += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpAcceptIPV6 += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpReconnect += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpReconnectIPV6 += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpDisconnect += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.TcpIpDisconnectIPV6 += e => Touch(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport);
                k.UdpIpSend += e => OnUdp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: true);
                k.UdpIpRecv += e => OnUdp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: false);
                k.UdpIpSendIPV6 += e => OnUdp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: true);
                k.UdpIpRecvIPV6 += e => OnUdp(e.ProcessID, e.saddr, e.sport, e.daddr, e.dport, e.size, sent: false);
                session.Source.Process(); // blocca finché la sessione non viene chiusa
            }
            finally
            {
                if (Volatile.Read(ref _trafficGeneration) == generation) TrafficRunning = false;
            }
        });
    }

    private readonly List<string> _tried = new();
    private long _dnsEvents;
    private volatile string? _lastError;

    /// <summary>
    /// Riassunto per la barra di stato: fonti di rete già provate con i loro eventi, eventi DNS (per sapere se ETW
    /// funziona in generale) e l'ultimo errore di una sessione.
    /// </summary>
    public string Diagnostics
    {
        get
        {
            var parts = new List<string>();
            if (_tried.Count > 0) parts.Add(L.T("network-etw-listener.tried", string.Join(", ", _tried)));
            parts.Add($"DNS {Interlocked.Read(ref _dnsEvents):N0}");
            lock (_seenIds)
                if (_seenIds.Count > 0) parts.Add("id " + string.Join(",", _seenIds.Order()));
            if (_lastError is { } err) parts.Add(L.T("network-etw-listener.error", err));
            return string.Join("; ", parts);
        }
    }

    private static string ShortName(string source) => source switch
    {
        KernelNetworkProvider => "Kernel-Network",
        KernelSessionName => L.T("network-etw-listener.kernel-session"),
        _ => source,
    };

    private void StartThread(string name, Action body)
    {
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex)
            {
                _lastError = $"{name}: {ex.GetType().Name} {ex.Message}";
                Error?.Invoke(name, ex);
            }
        })
        {
            IsBackground = true,
            Name = $"ETW {name}",
        };
        thread.Start();
    }

    private void OnTcp(int pid, IPAddress saddr, int sport, IPAddress daddr, int dport, int size, bool sent) =>
        Record(TransportProtocol.Tcp, pid, saddr, sport, daddr, dport, size, sent);

    private void OnUdp(int pid, IPAddress saddr, int sport, IPAddress daddr, int dport, int size, bool sent) =>
        Record(TransportProtocol.Udp, pid, saddr, sport, daddr, dport, size, sent);

    private void Record(TransportProtocol protocol, int pid, IPAddress saddr, int sport, IPAddress daddr, int dport, int size, bool sent)
    {
        // Di norma saddr è l'indirizzo locale; se risulta il contrario (dipende dal tipo di evento) li scambiamo.
        var local = new IPEndPoint(saddr, sport);
        var remote = new IPEndPoint(daddr, dport);
        var locals = LocalAddresses();
        if (locals.Contains(Normalize(daddr)) && !locals.Contains(Normalize(saddr)))
            (local, remote) = (remote, local);
        traffic.Add(protocol, pid, local, remote, size, sent);
    }

    private void Touch(int pid, IPAddress saddr, int sport, IPAddress daddr, int dport)
    {
        var local = new IPEndPoint(saddr, sport);
        var remote = new IPEndPoint(daddr, dport);
        var locals = LocalAddresses();
        if (locals.Contains(Normalize(daddr)) && !locals.Contains(Normalize(saddr)))
            (local, remote) = (remote, local);
        traffic.Touch(TransportProtocol.Tcp, pid, local, remote);
    }

    private HashSet<IPAddress> LocalAddresses()
    {
        if (DateTime.UtcNow - _localAddressesAt < TimeSpan.FromSeconds(30)) return _localAddresses;
        try
        {
            _localAddresses = NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => Normalize(u.Address))
                .Append(IPAddress.Loopback).Append(IPAddress.IPv6Loopback)
                .ToHashSet();
        }
        catch (NetworkInformationException)
        {
        }
        _localAddressesAt = DateTime.UtcNow;
        return _localAddresses;
    }

    private static IPAddress Normalize(IPAddress a) => IpNormalize.Normalize(a);

    private void OnDnsEvent(TraceEvent e)
    {
        Interlocked.Increment(ref _dnsEvents);
        if ((int)e.ID != DnsQueryCompletedEventId) return;
        if (!string.Equals(e.ProviderName, DnsClientProvider, StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            hosts.Record(e.PayloadByName("QueryName") as string, e.PayloadByName("QueryResults") as string);
        }
        catch (Exception ex)
        {
            // Il testo dell'evento lo può scrivere qualunque programma: uno malformato non deve fermare l'ascolto degli altri.
            // Uno solo per avvio finisce nel registro, altrimenti chi li manda potrebbe riempirlo.
            if (Interlocked.Exchange(ref _dnsEventErrorReported, 1) == 0) Error?.Invoke(L.T("network-etw-listener.dns-event-skipped"), ex);
        }
    }

    private int _dnsEventErrorReported;

    public void Dispose()
    {
        _disposed = true;
        _kernel?.Dispose();
        _dns?.Dispose();
    }
}
