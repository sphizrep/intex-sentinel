namespace IntExt.Core.Traffic;

/// <summary>Byte cumulativi di una connessione in un istante (come arrivano dal servizio).</summary>
public readonly record struct ConnectionBytes(string Key, string Program, long Sent, long Received);

/// <summary>
/// Trasforma i contatori cumulativi delle connessioni in velocità (byte/s) e totali per programma,
/// per i grafici del traffico. Funziona anche quando le connessioni si chiudono: si contano solo gli incrementi.
/// </summary>
public sealed class TrafficRates(int capacity)
{
    private readonly Dictionary<string, (long Sent, long Received)> _last = new();
    private readonly Dictionary<string, (History Sent, History Received)> _perProgram = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long Sent, long Received)> _totals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (History Sent, History Received)> _perConnection = new();
    private readonly Dictionary<string, LongHistory> _long = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _lastTime;

    /// <summary>Storico lungo (fino a 24 ore) di un programma, con il numero di secondi registrati.</summary>
    private sealed class LongHistory
    {
        public MetricHistory Sent { get; } = new();
        public MetricHistory Received { get; } = new();
        public int Seconds { get; set; }
    }

    /// <summary>Traffico totale su intervalli lunghi (fino a 24 ore): un campione al secondo.</summary>
    public MetricHistory TotalSentLong { get; } = new();
    public MetricHistory TotalReceivedLong { get; } = new();

    /// <summary>Secondi di storico lungo raccolti finora.</summary>
    public int SecondsCollected { get; private set; }

    /// <summary>Velocità di un programma sugli ultimi <paramref name="seconds"/> secondi (fino a 24 ore).</summary>
    public (RangeSeries Sent, RangeSeries Received)? ProgramRange(string program, int seconds, int maxPoints = 300) =>
        _long.TryGetValue(program, out var h) ? (h.Sent.Range(seconds, maxPoints), h.Received.Range(seconds, maxPoints)) : null;

    /// <summary>I programmi con più traffico negli ultimi <paramref name="seconds"/> secondi.</summary>
    public IReadOnlyList<string> TopPrograms(int count, int seconds) =>
        _long
            .Select(kv => (Program: kv.Key, Avg: (kv.Value.Sent.Stats(seconds)?.Average ?? 0) + (kv.Value.Received.Stats(seconds)?.Average ?? 0)))
            .Where(p => p.Avg > 0)
            .OrderByDescending(p => p.Avg)
            .Take(count)
            .Select(p => p.Program)
            .ToList();

    /// <summary>Velocità dell'ultimo campione per ogni programma (byte/s), per le soglie di traffico.</summary>
    public IReadOnlyDictionary<string, (double Sent, double Received)> LatestProgramRates { get; private set; } =
        new Dictionary<string, (double, double)>();

    public int Capacity => capacity;
    public History TotalSent { get; } = new(capacity);
    public History TotalReceived { get; } = new(capacity);

    /// <summary>Byte per programma da quando la dashboard è attiva.</summary>
    public IReadOnlyDictionary<string, (long Sent, long Received)> Totals => _totals;

    public (double[] Sent, double[] Received) ProgramHistory(string program) =>
        _perProgram.TryGetValue(program, out var h) ? (h.Sent.ToArray(), h.Received.ToArray()) : ([], []);

    /// <summary>Velocità di una singola connessione (per chiave) da quando è comparsa, al massimo l'intervallo visibile.</summary>
    public (double[] Sent, double[] Received) ConnectionHistory(string key) =>
        _perConnection.TryGetValue(key, out var h) ? (h.Sent.ToArray(), h.Received.ToArray()) : ([], []);

    /// <summary>I programmi con più traffico nell'intervallo visibile.</summary>
    public IReadOnlyList<string> TopPrograms(int count) =>
        _perProgram
            .Select(kv => (Program: kv.Key, Sum: kv.Value.Sent.ToArray().Sum() + kv.Value.Received.ToArray().Sum()))
            .Where(p => p.Sum > 0)
            .OrderByDescending(p => p.Sum)
            .Take(count)
            .Select(p => p.Program)
            .ToList();

    public void Add(IEnumerable<ConnectionBytes> connections, DateTimeOffset time)
    {
        var seconds = _lastTime is { } prev ? Math.Max(0.5, (time - prev).TotalSeconds) : 0;
        var deltas = new Dictionary<string, (long Sent, long Received)>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>();
        var perKey = new Dictionary<string, (long Sent, long Received)>();

        foreach (var c in connections)
        {
            if (c.Sent < 0 || c.Received < 0 || !seen.Add(c.Key)) continue; // byte non disponibili
            var known = _last.TryGetValue(c.Key, out var before);
            // Un contatore che scende vuol dire connessione nuova con la stessa chiave: riparte da zero.
            var ds = c.Sent >= before.Sent ? c.Sent - before.Sent : c.Sent;
            var dr = c.Received >= before.Received ? c.Received - before.Received : c.Received;
            _last[c.Key] = (c.Sent, c.Received);
            // Per la singola connessione il primo campione fa solo da riferimento (niente picco iniziale).
            perKey[c.Key] = known ? (ds, dr) : (0, 0);
            deltas.TryGetValue(c.Program, out var d);
            deltas[c.Program] = (d.Sent + ds, d.Received + dr);
        }
        foreach (var gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(gone);
        foreach (var gone in _perConnection.Keys.Where(k => !seen.Contains(k)).ToList()) _perConnection.Remove(gone);

        foreach (var (program, d) in deltas)
        {
            _totals.TryGetValue(program, out var t);
            _totals[program] = (t.Sent + d.Sent, t.Received + d.Received);
        }

        // Il primo campione serve solo da riferimento: nessuna velocità finché non c'è un intervallo.
        if (_lastTime is not null)
        {
            LatestProgramRates = deltas.ToDictionary(kv => kv.Key, kv => (kv.Value.Sent / seconds, kv.Value.Received / seconds),
                StringComparer.OrdinalIgnoreCase);
            foreach (var program in _perProgram.Keys.Union(deltas.Keys).ToList())
            {
                if (!_perProgram.TryGetValue(program, out var h))
                {
                    h = (new History(capacity), new History(capacity));
                    _perProgram[program] = h;
                }
                deltas.TryGetValue(program, out var d);
                h.Sent.Add(d.Sent / seconds);
                h.Received.Add(d.Received / seconds);
            }
            foreach (var (key, d) in perKey)
            {
                if (!_perConnection.TryGetValue(key, out var h))
                {
                    h = (new History(capacity), new History(capacity));
                    _perConnection[key] = h;
                }
                h.Sent.Add(d.Sent / seconds);
                h.Received.Add(d.Received / seconds);
            }
            // Storico lungo: un campione per ogni secondo trascorso (di solito 2 per aggiornamento).
            var repeat = Math.Clamp((int)Math.Round(seconds), 1, 10);
            foreach (var program in _long.Keys.Union(deltas.Keys).ToList())
            {
                if (!_long.TryGetValue(program, out var lh)) _long[program] = lh = new LongHistory();
                deltas.TryGetValue(program, out var d);
                for (var i = 0; i < repeat; i++)
                {
                    lh.Sent.Add(d.Sent / seconds);
                    lh.Received.Add(d.Received / seconds);
                }
                lh.Seconds += repeat;
            }
            var totalSentRate = deltas.Values.Sum(d => d.Sent) / seconds;
            var totalReceivedRate = deltas.Values.Sum(d => d.Received) / seconds;
            for (var i = 0; i < repeat; i++)
            {
                TotalSentLong.Add(totalSentRate);
                TotalReceivedLong.Add(totalReceivedRate);
            }
            SecondsCollected += repeat;
            // Programmi fermi da più di un'ora: via dallo storico lungo.
            foreach (var idle in _long.Where(kv => kv.Value.Seconds >= MetricHistory.FineSeconds
                         && kv.Value.Sent.Stats(MetricHistory.FineSeconds)?.Max == 0
                         && kv.Value.Received.Stats(MetricHistory.FineSeconds)?.Max == 0).Select(kv => kv.Key).ToList())
                _long.Remove(idle);

            TotalSent.Add(deltas.Values.Sum(d => d.Sent) / seconds);
            TotalReceived.Add(deltas.Values.Sum(d => d.Received) / seconds);

            // Programmi fermi da un intervallo intero: via, per non crescere all'infinito.
            foreach (var idle in _perProgram.Where(kv => kv.Value.Sent.Count == capacity
                         && kv.Value.Sent.Max == 0 && kv.Value.Received.Max == 0).Select(kv => kv.Key).ToList())
                _perProgram.Remove(idle);
        }
        _lastTime = time;
    }
}
