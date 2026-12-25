using System.Collections.Concurrent;
using System.Net;
using IntExt.Core.Connections;

namespace IntExt.Core.Traffic;

/// <summary>Un flusso visto da ETW: programma, porta locale, destinazione remota.</summary>
public readonly record struct FlowKey(TransportProtocol Protocol, int ProcessId, int LocalPort, IPAddress RemoteAddress, int RemotePort);

public sealed class FlowCounter
{
    private long _sent;
    private long _received;
    private long _lastSeenTicks;

    public long Sent => Interlocked.Read(ref _sent);
    public long Received => Interlocked.Read(ref _received);
    public DateTime LastSeenUtc => new(Interlocked.Read(ref _lastSeenTicks), DateTimeKind.Utc);
    public IPAddress? LocalAddress { get; internal set; }

    internal void Add(long bytes, bool sent, DateTime nowUtc)
    {
        if (sent) Interlocked.Add(ref _sent, bytes);
        else Interlocked.Add(ref _received, bytes);
        Interlocked.Exchange(ref _lastSeenTicks, nowUtc.Ticks);
    }
}

public sealed record UdpFlow(int ProcessId, IPEndPoint Local, IPEndPoint Remote, long Sent, long Received, DateTime LastSeenUtc);

/// <summary>
/// Byte inviati e ricevuti per flusso, alimentati dagli eventi di rete del kernel (ETW).
/// I conteggi partono dall'avvio del servizio. Thread-safe: gli eventi arrivano da un thread, le letture da un altro.
/// </summary>
public sealed class TrafficCounters(Func<DateTime>? clock = null)
{
    private readonly ConcurrentDictionary<FlowKey, FlowCounter> _flows = new();
    private readonly Func<DateTime> _clock = clock ?? (() => DateTime.UtcNow);

    public int Count => _flows.Count;

    private long _events;

    /// <summary>Eventi ricevuti in totale: diagnostica, per capire se ETW sta davvero arrivando.</summary>
    public long EventCount => Interlocked.Read(ref _events);

    private long _udpEvents;

    /// <summary>Eventi UDP ricevuti in totale (diagnostica della barra di stato).</summary>
    public long UdpEventCount => Interlocked.Read(ref _udpEvents);

    /// <summary>Registra un evento di invio o ricezione. Gli indirizzi IPv4 mappati su IPv6 vengono normalizzati.</summary>
    public void Add(TransportProtocol protocol, int processId, IPEndPoint local, IPEndPoint remote, long bytes, bool sent)
    {
        if (bytes <= 0) return;
        Interlocked.Increment(ref _events);
        if (protocol == TransportProtocol.Udp) Interlocked.Increment(ref _udpEvents);
        var key = new FlowKey(protocol, processId, local.Port, Normalize(remote.Address), remote.Port);
        var counter = _flows.GetOrAdd(key, _ => new FlowCounter { LocalAddress = Normalize(local.Address) });
        counter.Add(bytes, sent, _clock());
    }

    /// <summary>
    /// Registra il programma che ha aperto, accettato o chiuso una connessione TCP, anche senza byte (eventi di
    /// connessione ETW): una connessione brevissima senza dati (es. Test-NetConnection, o un tentativo bloccato) non ha
    /// eventi di invio/ricezione, e la tabella di Windows la mostra solo già chiusa con PID 0.
    /// </summary>
    public void Touch(TransportProtocol protocol, int processId, IPEndPoint local, IPEndPoint remote)
    {
        if (processId <= 4) return;
        var key = new FlowKey(protocol, processId, local.Port, Normalize(remote.Address), remote.Port);
        var counter = _flows.GetOrAdd(key, _ => new FlowCounter { LocalAddress = Normalize(local.Address) });
        counter.Add(0, sent: true, _clock());
    }

    /// <summary>Byte della connessione TCP, (-1, -1) se nessun evento l'ha ancora vista.</summary>
    public (long Sent, long Received) Lookup(ConnectionInfo connection)
    {
        var remote = Normalize(connection.Remote.Address);
        var key = new FlowKey(connection.Protocol, connection.ProcessId, connection.Local.Port, remote, connection.Remote.Port);
        if (_flows.TryGetValue(key, out var c))
        {
            // Gli eventi elaborati dal kernel fuori dal programma (PID 0 o 4) sulla stessa connessione sono suoi.
            var (s0, r0) = (c.Sent, c.Received);
            foreach (var pid in SystemPids)
                if (pid != connection.ProcessId && _flows.TryGetValue(key with { ProcessId = pid }, out var k))
                {
                    s0 += k.Sent;
                    r0 += k.Received;
                }
            return (s0, r0);
        }

        // Tolleranza: alcuni eventi del kernel riportano un PID diverso (es. System) o le porte in ordine di rete.
        // Le stesse porte locale+remota verso lo stesso IP identificano comunque la connessione.
        long sent = 0, received = 0;
        var found = false;
        foreach (var kv in _flows)
        {
            var k = kv.Key;
            if (k.Protocol != connection.Protocol || !k.RemoteAddress.Equals(remote)) continue;
            var direct = k.LocalPort == connection.Local.Port && k.RemotePort == connection.Remote.Port;
            var swapped = k.LocalPort == Swap(connection.Local.Port) && k.RemotePort == Swap(connection.Remote.Port);
            if (!direct && !swapped) continue;
            sent += kv.Value.Sent;
            received += kv.Value.Received;
            found = true;
        }
        return found ? (sent, received) : (-1, -1);
    }

    private static readonly int[] SystemPids = [0, 4];

    /// <summary>
    /// Il programma (PID oltre 4) che gli eventi di rete hanno visto su ogni connessione, per protocollo, porta locale,
    /// IP e porta remoti (anche con le porte in ordine di rete). Serve per le connessioni brevissime (es. Test-NetConnection)
    /// che la tabella di Windows mostra solo già chiuse, in TIME_WAIT con PID 0: senza questo diventavano "Traffico non attribuito".
    /// </summary>
    public Dictionary<(TransportProtocol, int, IPAddress, int), int> Owners()
    {
        var result = new Dictionary<(TransportProtocol, int, IPAddress, int), int>();
        var last = new Dictionary<(TransportProtocol, int, IPAddress, int), DateTime>();
        foreach (var kv in _flows)
        {
            var k = kv.Key;
            if (k.ProcessId <= 4) continue;
            foreach (var key in new[] { (k.Protocol, k.LocalPort, k.RemoteAddress, k.RemotePort),
                                        (k.Protocol, Swap(k.LocalPort), k.RemoteAddress, Swap(k.RemotePort)) })
            {
                if (last.TryGetValue(key, out var seen) && seen >= kv.Value.LastSeenUtc) continue;
                last[key] = kv.Value.LastSeenUtc;
                result[key] = k.ProcessId;
            }
        }
        return result;
    }

    private static int Swap(int port) => ((port & 0xFF) << 8) | ((port >> 8) & 0xFF);

    /// <summary>Flussi UDP con attività negli ultimi <paramref name="maxIdle"/> (Windows non li elenca nelle tabelle).</summary>
    public List<UdpFlow> RecentUdpFlows(TimeSpan maxIdle)
    {
        var cutoff = _clock() - maxIdle;
        return _flows
            .Where(kv => kv.Key.Protocol == TransportProtocol.Udp && kv.Value.LastSeenUtc >= cutoff)
            .Select(kv => new UdpFlow(
                kv.Key.ProcessId,
                new IPEndPoint(kv.Value.LocalAddress ?? IPAddress.Any, kv.Key.LocalPort),
                new IPEndPoint(kv.Key.RemoteAddress, kv.Key.RemotePort),
                kv.Value.Sent, kv.Value.Received, kv.Value.LastSeenUtc))
            .ToList();
    }

    /// <summary>Dimentica i flussi fermi da più di <paramref name="maxIdle"/>, per non crescere all'infinito.</summary>
    public void Prune(TimeSpan maxIdle)
    {
        var cutoff = _clock() - maxIdle;
        foreach (var kv in _flows)
            if (kv.Value.LastSeenUtc < cutoff) _flows.TryRemove(kv.Key, out _);
    }

    private static IPAddress Normalize(IPAddress a) => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
}
