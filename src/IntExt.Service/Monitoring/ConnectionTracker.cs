using IntExt.Core.Blacklists;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;
using IntExt.Windows.Connections;

namespace IntExt.Service.Monitoring;

/// <summary>
/// Tiene l'elenco aggiornato delle connessioni con interlocutore remoto, arricchite con
/// programma, liste che segnalano l'IP, nome host e byte (questi ultimi quando disponibili).
/// </summary>
public sealed class ConnectionTracker(
    BlacklistMatcher matcher,
    ProcessInfoResolver processes,
    TrafficCounters traffic,
    HostNameCache hosts,
    TcpEStats estats)
{
    /// <summary>Un flusso UDP resta in elenco per un minuto dall'ultimo pacchetto.</summary>
    private static readonly TimeSpan UdpVisibleFor = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();
    private IReadOnlyList<ConnectionDto> _current = [];

    /// <summary>
    /// Chiamato la prima volta che una connessione risulta in blacklist: appena compare oppure più tardi, quando arriva
    /// il nome DNS che la fa segnalare (l'evento del DNS può arrivare dopo la connessione) o quando cambia una lista.
    /// </summary>
    public event Action<ConnectionDto>? BlacklistedConnectionSeen;

    /// <summary>Chiamato per ogni connessione vista per la prima volta (qualsiasi destinazione).</summary>
    public event Action<ConnectionDto>? ConnectionSeen;

    /// <summary>Chiamato dopo ogni rilettura con l'elenco completo (storico del traffico).</summary>
    public event Action<IReadOnlyList<ConnectionDto>>? Refreshed;

    /// <summary>True se i byte arrivano davvero da ETW (servizio con privilegi).</summary>
    public Func<bool> TrafficAvailable { get; set; } = () => false;

    private readonly ConnectionByteMeter _meter = new();

    private HashSet<ConnectionKey> _known = new();

    /// <summary>Connessioni ancora in elenco già segnalate con <see cref="BlacklistedConnectionSeen"/>.</summary>
    private HashSet<ConnectionKey> _flagged = new();

    /// <summary>
    /// Ultimo programma vero (PID oltre 4) visto per ogni connessione, a parità di protocollo e indirizzi (PID azzerato
    /// nella chiave). Quando una connessione si chiude Windows la lascia qualche minuto in TIME_WAIT con PID 0: senza
    /// questo ricordo i suoi byte finivano sotto "Inattivo di sistema" e venivano contati una seconda volta.
    /// </summary>
    private Dictionary<ConnectionKey, int> _owners = new();

    /// <summary>Quanto si aspetta il programma di una connessione in blacklist vista con PID 0 prima di segnalarla così.</summary>
    public static readonly TimeSpan OwnerGrace = TimeSpan.FromSeconds(3);

    /// <summary>Connessioni in blacklist ancora senza programma, con il momento in cui sono comparse.</summary>
    private Dictionary<ConnectionKey, DateTime> _pendingOwner = new();

    /// <summary>True se la connessione va ancora tenuta in attesa del programma (la annota in <paramref name="pending"/>).</summary>
    private bool WaitForOwner(ConnectionKey key, DateTime nowUtc, Dictionary<ConnectionKey, DateTime> pending)
    {
        var since = _pendingOwner.TryGetValue(key, out var first) ? first : nowUtc;
        if (nowUtc - since >= OwnerGrace) return false;
        pending[key] = since;
        return true;
    }

    public IReadOnlyList<ConnectionDto> Current
    {
        get { lock (_lock) return _current; }
    }

    public void Refresh()
    {
        var connections = TcpConnectionReader.ReadAll().Where(c => c.HasRemoteEndpoint).ToList();
        // UDP: Windows non dà l'indirizzo remoto nelle tabelle, lo ricaviamo dagli eventi ETW recenti.
        var udp = traffic.RecentUdpFlows(UdpVisibleFor);
        connections.AddRange(udp
            .Select(f => new ConnectionInfo(TransportProtocol.Udp, f.Local, f.Remote, TcpState.Unknown, f.ProcessId))
            .Where(c => c.HasRemoteEndpoint));
        // Endpoint UDP aperti senza traffico recente visto da ETW: compaiono come "LISTENING" con remoto "*",
        // così l'UDP è sempre visibile anche se gli eventi di rete non arrivano.
        var withFlows = udp.Select(f => (f.ProcessId, f.Local.Port)).ToHashSet();
        var udpPorts = new Dictionary<int, int>(); // porta locale UDP → PID del socket aperto
        try
        {
            var endpoints = TcpConnectionReader.ReadUdpEndpoints();
            foreach (var e in endpoints)
                if (e.Local.Port != 0 && e.ProcessId > 4) udpPorts.TryAdd(e.Local.Port, e.ProcessId);
            connections.AddRange(endpoints
                .Where(e => e.Local.Port != 0 && !withFlows.Contains((e.ProcessId, e.Local.Port))));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Tabella UDP non leggibile in questo giro: riprova al prossimo.
        }
        connections = Attribute(connections, udpPorts);
        processes.Prune(connections.Select(c => c.ProcessId).ToHashSet());
        var alive = connections.Select(c => c.Key).ToHashSet();
        estats.Prune(alive);
        _meter.Prune(alive);

        var result = new List<ConnectionDto>(connections.Count);
        var seen = new HashSet<ConnectionKey>();
        var fresh = new List<ConnectionDto>();
        var appeared = new List<ConnectionDto>();
        var flagged = new HashSet<ConnectionKey>();
        var pending = new Dictionary<ConnectionKey, DateTime>();
        var nowUtc = DateTime.UtcNow;
        foreach (var c in connections)
        {
            if (!seen.Add(c.Key)) continue;
            var dto = ToDto(c);
            result.Add(dto);
            if (dto.Blacklists.Count > 0)
            {
                // Senza programma: si aspetta qualche secondo che arrivino gli eventi di rete (ETW consegna con un
                // piccolo ritardo), così l'alert nomina il programma vero invece di "Traffico non attribuito".
                if (!(c.ProcessId == 0 && !_flagged.Contains(c.Key) && WaitForOwner(c.Key, nowUtc, pending)))
                {
                    flagged.Add(c.Key);
                    if (!_flagged.Contains(c.Key)) fresh.Add(dto);
                }
            }
            if (!_known.Contains(c.Key)) appeared.Add(dto);
        }

        lock (_lock)
        {
            _current = result;
            _known = seen;
            _flagged = flagged;
            _pendingOwner = pending;
        }
        foreach (var dto in appeared) ConnectionSeen?.Invoke(dto);
        foreach (var dto in fresh) BlacklistedConnectionSeen?.Invoke(dto);
        Refreshed?.Invoke(result);
    }

    /// <summary>
    /// Dà un programma alle connessioni con PID 0 ("non attribuite"): stessa connessione vista prima con un programma
    /// (tipicamente chiusa e in TIME_WAIT), stessa connessione aperta adesso da un programma, oppure, per l'UDP, il
    /// programma che ha aperto quella porta locale. Quelle che restano senza programma sono "Traffico non attribuito".
    /// </summary>
    private List<ConnectionInfo> Attribute(List<ConnectionInfo> connections, IReadOnlyDictionary<int, int> udpPorts)
    {
        var now = new Dictionary<ConnectionKey, int>();
        foreach (var c in connections)
            if (c.ProcessId > 4) now.TryAdd(c.Key with { ProcessId = 0 }, c.ProcessId);

        var result = new List<ConnectionInfo>(connections.Count);
        var owners = new Dictionary<ConnectionKey, int>();
        Dictionary<(TransportProtocol, int, System.Net.IPAddress, int), int>? flowOwners = null;
        foreach (var c in connections)
        {
            var item = c;
            var endpoint = c.Key with { ProcessId = 0 };
            if (c.ProcessId == 0 && c.HasRemoteEndpoint)
            {
                var pid = now.GetValueOrDefault(endpoint);
                if (pid == 0) pid = _owners.GetValueOrDefault(endpoint);
                if (pid == 0 && c.Protocol == TransportProtocol.Udp) pid = udpPorts.GetValueOrDefault(c.Local.Port);
                if (pid == 0) // connessione brevissima vista solo già chiusa: il programma dagli eventi di rete
                {
                    flowOwners ??= traffic.Owners();
                    pid = flowOwners.GetValueOrDefault((c.Protocol, c.Local.Port, Normalize(c.Remote.Address), c.Remote.Port));
                }
                if (pid > 0) item = c with { ProcessId = pid };
            }
            if (item.ProcessId > 4) owners[endpoint] = item.ProcessId;
            result.Add(item);
        }
        _owners = owners; // si ricordano solo le connessioni ancora in elenco
        return result;
    }

    private static System.Net.IPAddress Normalize(System.Net.IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;

    private ConnectionDto ToDto(ConnectionInfo c)
    {
        var process = processes.Resolve(c.ProcessId);
        if (c.Protocol == TransportProtocol.Udp && !c.HasRemoteEndpoint)
            return new ConnectionDto("UDP", c.Local.Address.ToString(), c.Local.Port, "*", 0, "LISTENING",
                c.ProcessId, process.Name, process.Path, null, -1, -1, []);
        var host = hosts.Lookup(c.Remote.Address);
        // TCP: statistiche estese di Windows; se non disponibili (o UDP) gli eventi ETW.
        // Alla chiusura la fonte cambia: il contatore non deve tornare indietro, o lo storico riconta la connessione (vedi ConnectionByteMeter).
        var (sent, received) = _meter.Read(c.Key, estats.Read(c), TrafficAvailable() ? traffic.Lookup(c) : (-1, -1));
        if (TrafficAvailable() && sent < 0) (sent, received) = (0, 0); // vista dalla tabella ma ancora senza traffico
        return new ConnectionDto(
            c.Protocol == TransportProtocol.Tcp ? "TCP" : "UDP",
            c.Local.Address.ToString(), c.Local.Port,
            c.Remote.Address.ToString(), c.Remote.Port,
            c.Protocol == TransportProtocol.Udp ? "" : ConnectionStateNames.ToNetstat(c.State),
            c.ProcessId, process.Name, process.Path,
            host,
            sent, received,
            matcher.Match(c.Remote.Address, host));
    }
}
