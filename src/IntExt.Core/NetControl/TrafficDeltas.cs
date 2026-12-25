using System.Net;
using IntExt.Core.Ipc;

namespace IntExt.Core.NetControl;

/// <summary>Byte scambiati da un programma con una destinazione in un intervallo. Path vuoto se il programma non ha percorso.</summary>
public sealed record TrafficDelta(string Program, string Path, string Remote, string? Host, long Sent, long Received);

/// <summary>
/// Trasforma i contatori cumulativi delle connessioni (uno per connessione, che crescono finché la connessione vive)
/// in byte nuovi per programma e destinazione, da sommare nello storico. Esclude il loopback e le connessioni senza byte misurabili.
/// </summary>
public sealed class TrafficDeltaTracker
{
    private readonly Lock _lock = new();
    private Dictionary<string, (long Sent, long Received)> _last = new();
    private readonly Dictionary<(string Program, string Path, string Remote), TrafficDelta> _pending = new();

    /// <summary>Da chiamare a ogni rilettura delle connessioni.</summary>
    public void Observe(IEnumerable<ConnectionDto> connections)
    {
        var next = new Dictionary<string, (long, long)>();
        lock (_lock)
        {
            foreach (var c in connections)
            {
                if (c.BytesSent < 0 || c.BytesReceived < 0 || c.RemoteAddress == "*") continue;
                if (!IPAddress.TryParse(c.RemoteAddress, out var ip) || IPAddress.IsLoopback(ip)) continue;
                var key = $"{c.Protocol}|{c.ProcessId}|{c.LocalPort}|{c.RemoteAddress}|{c.RemotePort}";
                next[key] = (c.BytesSent, c.BytesReceived);
                var (sent, received) = (c.BytesSent, c.BytesReceived);
                if (_last.TryGetValue(key, out var last))
                {
                    // Un contatore che torna indietro è stato azzerato: conta tutto il valore nuovo.
                    sent = sent >= last.Sent ? sent - last.Sent : sent;
                    received = received >= last.Received ? received - last.Received : received;
                }
                if (sent == 0 && received == 0) continue;
                var remote = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString();
                var pk = (c.ProcessName, c.ProcessPath ?? "", remote);
                _pending[pk] = _pending.TryGetValue(pk, out var d)
                    ? d with { Sent = d.Sent + sent, Received = d.Received + received, Host = c.Host ?? d.Host }
                    : new TrafficDelta(c.ProcessName, c.ProcessPath ?? "", remote, c.Host, sent, received);
            }
            _last = next;
        }
    }

    /// <summary>Byte accumulati dall'ultima volta, che vengono così azzerati (da salvare nello storico).</summary>
    public List<TrafficDelta> TakePending()
    {
        lock (_lock)
        {
            var list = _pending.Values.ToList();
            _pending.Clear();
            return list;
        }
    }

    /// <summary>Byte non ancora salvati di un programma (percorso) o di tutti (null).</summary>
    public long PendingFor(string? path)
    {
        lock (_lock)
        {
            return _pending.Values
                .Where(d => path is null || string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase))
                .Sum(d => d.Sent + d.Received);
        }
    }
}
