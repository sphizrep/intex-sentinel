using IntExt.Core.Ipc;

namespace IntExt.Core.Processes;

/// <summary>Risorse misurate per applicazione nei grafici.</summary>
public enum UsageMetric { Cpu, Memory, Disk, Network }

/// <summary>
/// Un'applicazione in un istante: tutti i suoi processi sommati (es. tutti i firefox.exe).
/// CPU in %, memoria privata in byte, disco e rete in byte al secondo.
/// </summary>
public sealed record AppUsage(string Key, string Name, string? Path, int Processes, double Cpu, double Memory, double Disk, double Network)
{
    public double Value(UsageMetric metric) => metric switch
    {
        UsageMetric.Cpu => Cpu,
        UsageMetric.Memory => Memory,
        UsageMetric.Disk => Disk,
        _ => Network,
    };

    /// <summary>
    /// Raggruppa i processi per applicazione: stesso eseguibile (percorso) = stessa app; senza percorso leggibile
    /// (processi di sistema o protetti) si usa il nome. Il processo "CPU inutilizzata" (PID 0) non è un'app e non conta.
    /// </summary>
    public static IReadOnlyList<AppUsage> Group(IEnumerable<ProcessDto> processes) =>
        processes
            .Where(p => p.ProcessId != 0)
            .GroupBy(KeyOf, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new AppUsage(g.Key, first.Name, first.Path, g.Count(),
                    g.Sum(p => p.CpuPercent), g.Sum(p => (double)p.PrivateBytes),
                    g.Sum(p => p.DiskReadPerSecond + p.DiskWritePerSecond),
                    g.Sum(p => p.NetSentPerSecond + p.NetReceivedPerSecond));
            })
            .ToList();

    public static string KeyOf(ProcessDto p) => (p.Path ?? p.Name).ToLowerInvariant();
}

/// <summary>
/// Storico del consumo di risorse per applicazione (fino a 24 ore, in memoria; all'avvio le app più attive ricevono i minuti salvati dal servizio),
/// per i grafici di Sistema · App. Tiene al massimo <paramref name="maxApps"/> app: quando sono troppe dimentica
/// quella vista meno di recente, mai quelle che l'utente segue.
/// </summary>
public sealed class AppUsageHistory(int maxApps = 40)
{
    private sealed class Track
    {
        public required string Name { get; set; }
        public string? Path { get; set; }
        public Dictionary<UsageMetric, MetricHistory> Metrics { get; } = Enum.GetValues<UsageMetric>().ToDictionary(m => m, _ => new MetricHistory());
        public long LastSeen { get; set; }
        public double Activity { get; set; }
    }

    private readonly Dictionary<string, Track> _tracks = new(StringComparer.OrdinalIgnoreCase);
    private long _tick;

    /// <summary>App da non dimenticare mai (seguite dall'utente).</summary>
    public IReadOnlyCollection<string> Pinned { get; set; } = [];

    public int SecondsCollected { get; private set; }

    public int Count => _tracks.Count;

    public bool Contains(string key) => _tracks.ContainsKey(key);

    /// <summary>
    /// Aggiunge una lettura che vale <paramref name="seconds"/> secondi (lo storico conta un campione al secondo).
    /// Le app non più in esecuzione ricevono zero, così le linee restano allineate al tempo.
    /// </summary>
    public void Add(IReadOnlyList<AppUsage> apps, int seconds)
    {
        seconds = Math.Clamp(seconds, 1, 60);
        _tick++;
        SecondsCollected += seconds;
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in apps)
        {
            present.Add(app.Key);
            var score = app.Cpu + app.Memory / (100 * 1024 * 1024) + (app.Disk + app.Network) / (1024 * 1024);
            if (!_tracks.TryGetValue(app.Key, out var track))
            {
                // Le app senza attività non entrano nello storico (centinaia di processi inattivi).
                if (score <= 0 && !Pinned.Contains(app.Key, StringComparer.OrdinalIgnoreCase)) continue;
                _tracks[app.Key] = track = new Track { Name = app.Name, Path = app.Path };
            }
            track.LastSeen = _tick;
            track.Activity = track.Activity * 0.9 + score * 0.1;
            foreach (var metric in Enum.GetValues<UsageMetric>())
            {
                var value = app.Value(metric);
                for (var i = 0; i < seconds; i++) track.Metrics[metric].Add(value);
            }
        }
        foreach (var (key, track) in _tracks)
        {
            if (present.Contains(key)) continue;
            track.Activity *= 0.9;
            foreach (var history in track.Metrics.Values)
                for (var i = 0; i < seconds; i++) history.Add(0);
        }
        Evict();
    }

    /// <summary>
    /// Mette davanti allo storico di un'app i minuti salvati dal servizio (vedi <see cref="Resources.HistorySeed"/>).
    /// Le serie devono avere la stessa lunghezza; un'app già seguita qui riceve i minuti davanti a quelli raccolti.
    /// </summary>
    public void Prepend(string key, string name, string? path, IReadOnlyDictionary<UsageMetric, Resources.MinuteSeries> series, double activity)
    {
        if (series.Count == 0 || series.Values.Select(s => s.Count).Distinct().Count() != 1 || series.Values.First().Count == 0) return;
        if (!_tracks.TryGetValue(key, out var track))
        {
            _tracks[key] = track = new Track { Name = name, Path = path, LastSeen = _tick };
            // Un'app nuova qui deve avere tanti secondi quanti le altre, così le linee restano allineate al tempo.
            foreach (var history in track.Metrics.Values)
                for (var i = 0; i < SecondsCollected - SeededSeconds; i++) history.Add(0);
        }
        track.Activity = Math.Max(track.Activity, activity);
        foreach (var (metric, s) in series) track.Metrics[metric].Prepend(s.Avg, s.Min, s.Max);
        Evict();
    }

    /// <summary>Secondi anteposti dallo storico del servizio (contati una volta sola in <see cref="SecondsCollected"/>).</summary>
    public int SeededSeconds { get; private set; }

    /// <summary>Segna quanti minuti sono stati anteposti a tutte le app (per i sottotitoli «raccolti finora»).</summary>
    public void MarkSeeded(int minutes)
    {
        if (SeededSeconds > 0 || minutes <= 0) return;
        SeededSeconds = minutes * 60;
        SecondsCollected += SeededSeconds;
    }

    private void Evict()
    {
        while (_tracks.Count > maxApps)
        {
            var victim = _tracks
                .Where(t => !Pinned.Contains(t.Key, StringComparer.OrdinalIgnoreCase))
                .OrderBy(t => t.Value.LastSeen).ThenBy(t => t.Value.Activity)
                .Select(t => t.Key).FirstOrDefault();
            if (victim is null) return;
            _tracks.Remove(victim);
        }
    }

    public string NameOf(string key) => _tracks.TryGetValue(key, out var t) ? t.Name : key;

    public RangeSeries? Range(string key, UsageMetric metric, int seconds, int maxPoints = 300) =>
        _tracks.TryGetValue(key, out var t) ? t.Metrics[metric].Range(seconds, maxPoints) : null;

    public RangeStats? Stats(string key, UsageMetric metric, int seconds) =>
        _tracks.TryGetValue(key, out var t) ? t.Metrics[metric].Stats(seconds) : null;

    /// <summary>Le app con la media più alta negli ultimi <paramref name="seconds"/> secondi (solo quelle con consumo).</summary>
    public IReadOnlyList<string> Top(UsageMetric metric, int seconds, int count) =>
        _tracks
            .Select(t => (t.Key, Avg: t.Value.Metrics[metric].Stats(seconds)?.Average ?? 0))
            .Where(t => t.Avg > 0)
            .OrderByDescending(t => t.Avg)
            .ThenBy(t => t.Key, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .Select(t => t.Key)
            .ToList();
}
