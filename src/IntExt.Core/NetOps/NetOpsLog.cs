using System.Text.Json;
using IntExt.Core.NetOps.Iperf;

namespace IntExt.Core.NetOps;

/// <summary>
/// Strumenti del Net-Ops Center (PublicIp = "Leggi IP pubblico" della Sentinella, solo a mano; Rir = scheda RiR Query, solo su
/// "Cerca"; Throughput = test di throughput locale iperf3; InternetSpeed = prova della linea verso un server pubblico; i nuovi in fondo per non cambiare i numeri salvati).
/// </summary>
public enum NetTool { Ping, Trace, Dns, Ports, Router, PublicIp, Rir, Throughput, InternetSpeed }

/// <summary>Una prova fatta dall'utente nel Net-Ops Center, per il registro (storico delle prove).</summary>
public sealed class NetOpsEntry
{
    public DateTimeOffset Time { get; set; }
    public NetTool Tool { get; set; }
    public string Target { get; set; } = "";
    /// <summary>Traceroute (dalla 1.2.1): l'indirizzo IP verso cui è partita la prova, anche se il bersaglio era un nome o non ha risposto.</summary>
    public string? Address { get; set; }
    /// <summary>Esito in una riga ("12 ms medi, 0% persi").</summary>
    public string Summary { get; set; } = "";
    /// <summary>Opzioni usate ("10 ping", "MTR 30 giri", "completa"), per ripetere la prova uguale.</summary>
    public string? Options { get; set; }
    /// <summary>False se la prova è andata male (nessuna risposta, perdite, blacklist).</summary>
    public bool Ok { get; set; } = true;
    /// <summary>Tempo medio del ping (ms), per il grafico dello storico delle prove di un indirizzo.</summary>
    public double? AvgMs { get; set; }
    public double? LossPercent { get; set; }
    /// <summary>Tempo minimo e massimo (ms): ping, o la destinazione finale di un traceroute.</summary>
    public double? MinMs { get; set; }
    public double? MaxMs { get; set; }
    /// <summary>Traceroute: passaggi fino alla destinazione (o fino all'ultimo provato).</summary>
    public int? Hops { get; set; }
    /// <summary>Traceroute: i passaggi, per il dettaglio al clic nello storico della latenza.</summary>
    public List<NetOpsHop>? HopDetails { get; set; }
    /// <summary>RiR Query: i dati trovati, per riaprirli col doppio clic senza contattare di nuovo Internet.</summary>
    public RirResult? Rir { get; set; }
    /// <summary>Test di throughput: velocità, opzioni, etichetta e (UDP) jitter e persi.</summary>
    public IntExt.Core.NetOps.Iperf.ThroughputResult? Throughput { get; set; }
    /// <summary>Prova della linea Internet: velocità nei due versi, ping, server e collegamento del PC.</summary>
    public IntExt.Core.NetOps.Iperf.InternetSpeedResult? InternetSpeed { get; set; }

    /// <summary>True se la prova misura la latenza verso il bersaglio (ping, o traceroute con tempi della destinazione).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasLatency => (Tool is NetTool.Ping or NetTool.Trace) && (AvgMs is not null || LossPercent is not null);
}

/// <summary>Un passaggio di un traceroute salvato nel registro; Network = "AS3269 Telecom Italia · IT" se la Ricerca ASN era accesa.</summary>
public sealed record NetOpsHop(int Ttl, string? Address, string? HostName, double? AvgMs, double LossPercent, bool Destination, string? Network = null);

/// <summary>Una lettura manuale dell'IP pubblico ("Leggi IP pubblico"): quando, l'indirizzo e la rete di casa (se nota).</summary>
public sealed record PublicIpReading(DateTimeOffset Time, string Ip, string? Network = null);

public sealed class NetOpsData
{
    /// <summary>Archivio delle letture manuali dell'IP pubblico (dalla più recente), 90 giorni come il registro.</summary>
    public List<PublicIpReading> PublicIps { get; set; } = new();

    public List<NetOpsEntry> Entries { get; set; } = new();
    /// <summary>Ultimi bersagli scritti, il più recente per primo.</summary>
    public List<string> Recent { get; set; } = new();
}

/// <summary>
/// Registro locale del Net-Ops Center (%LOCALAPPDATA%\IntExtMonitor\netops.json): le prove degli ultimi 90 giorni e gli ultimi bersagli.
/// Resta sul PC.
/// </summary>
public sealed class NetOpsLog(NetOpsData data)
{
    /// <summary>Le prove restano 90 giorni, come il resto degli storici dell'app.</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    /// <summary>Limite di sicurezza sul numero di prove (il file resta piccolo anche con molti ping al giorno).</summary>
    public const int MaxEntries = 20000;
    public const int MaxRecent = 15;

    /// <summary>Limite di sicurezza sulle letture dell'IP pubblico (sono solo manuali: non si arriva mai qui).</summary>
    public const int MaxPublicIps = 5000;

    public IReadOnlyList<PublicIpReading> PublicIps => Data.PublicIps;

    /// <summary>
    /// Archivia una lettura manuale dell'IP pubblico; restituisce la lettura precedente (null se è la prima), così si vede
    /// se l'indirizzo è cambiato.
    /// </summary>
    public PublicIpReading? AddPublicIp(PublicIpReading reading)
    {
        var previous = Data.PublicIps.Count > 0 ? Data.PublicIps[0] : null;
        Data.PublicIps.Insert(0, reading);
        Prune(reading.Time);
        return previous;
    }

    public NetOpsData Data { get; } = data;

    public IReadOnlyList<NetOpsEntry> Entries => Data.Entries;

    public void Add(NetOpsEntry entry)
    {
        Data.Entries.Insert(0, entry);
        Prune(entry.Time);
        Remember(entry.Target);
    }

    /// <summary>
    /// Toglie le prove più vecchie di 90 giorni (e oltre il limite di sicurezza). Le prove sono dalla più recente: di norma
    /// basta guardare la coda; <paramref name="full"/> controlla tutte (al caricamento del file).
    /// </summary>
    public void Prune(DateTimeOffset now, bool full = false)
    {
        var cutoff = now - KeepFor;
        if (full) Data.Entries.RemoveAll(e => e.Time < cutoff);
        else
            while (Data.Entries.Count > 0 && Data.Entries[^1].Time < cutoff) Data.Entries.RemoveAt(Data.Entries.Count - 1);
        if (Data.Entries.Count > MaxEntries) Data.Entries.RemoveRange(MaxEntries, Data.Entries.Count - MaxEntries);
        Data.PublicIps.RemoveAll(r => r.Time < cutoff);
        if (Data.PublicIps.Count > MaxPublicIps) Data.PublicIps.RemoveRange(MaxPublicIps, Data.PublicIps.Count - MaxPublicIps);
    }

    /// <summary>
    /// Ping e traceroute con latenza verso il bersaglio dal momento <paramref name="since"/>, dal più vecchio:
    /// i punti del grafico della latenza storica.
    /// </summary>
    public IReadOnlyList<NetOpsEntry> LatencyHistory(string target, DateTimeOffset since) => Data.Entries
        .Where(e => e.HasLatency && e.Time >= since && string.Equals(e.Target, target, StringComparison.OrdinalIgnoreCase))
        .OrderBy(e => e.Time).ToList();

    /// <summary>Bersagli con almeno una misura di latenza dal momento <paramref name="since"/>, il più usato per primo.</summary>
    public IReadOnlyList<(string Target, int Count, DateTimeOffset Last)> LatencyTargets(DateTimeOffset since) => Data.Entries
        .Where(e => e.HasLatency && e.Time >= since)
        .GroupBy(e => e.Target, StringComparer.OrdinalIgnoreCase)
        .Select(g => (g.First().Target, g.Count(), g.Max(e => e.Time)))
        .OrderByDescending(t => t.Item2).ThenByDescending(t => t.Item3).ToList();

    /// <summary>
    /// Registra una prova della linea Internet. Il server non va tra i bersagli recenti: è scelto dall'app, non un indirizzo
    /// da proporre in Ping o Porte.
    /// </summary>
    public NetOpsEntry AddInternetSpeed(DateTimeOffset time, InternetServer server, InternetSpeedResult result)
    {
        var entry = new NetOpsEntry
        {
            Time = time, Tool = NetTool.InternetSpeed, Target = server.Host, Summary = result.Summary, InternetSpeed = result,
            Options = L.T("net-ops-log.tcp-streams-s-each-way", result.Streams, result.Seconds), Ok = result.UploadMbps is not null,
        };
        Data.Entries.Insert(0, entry);
        Prune(time);
        return entry;
    }

    public void Remember(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        Data.Recent.RemoveAll(t => string.Equals(t, target, StringComparison.OrdinalIgnoreCase));
        Data.Recent.Insert(0, target);
        if (Data.Recent.Count > MaxRecent) Data.Recent.RemoveRange(MaxRecent, Data.Recent.Count - MaxRecent);
    }

    /// <summary>
    /// Test di throughput verso il bersaglio dal momento <paramref name="since"/>, dal più vecchio (storico dei risultati).
    /// Dalla 1.1.3 il bersaglio vale come dispositivo: entrano anche le prove verso lo stesso PC fatte quando aveva un altro IP
    /// (<see cref="ThroughputDevice.Same"/>, a partire dalla prova più recente verso quell'indirizzo).
    /// </summary>
    /// <summary>Le prove di throughput raggruppate per dispositivo (per dare il nome anche a quelle che non lo hanno).</summary>
    public ThroughputBook ThroughputBook() => ThroughputDevice.Book(Data.Entries.Where(e => e.Tool == NetTool.Throughput));

    public IReadOnlyList<NetOpsEntry> ThroughputHistory(string target, DateTimeOffset since)
    {
        var all = Data.Entries.Where(e => e.Tool == NetTool.Throughput && e.Throughput is not null).ToList();
        var book = ThroughputDevice.Book(all);
        // Tutte le prove dei dispositivi che hanno avuto quell'indirizzo o quel nome, anche con un altro IP o senza nome.
        var references = all.Where(e => book.Matches(e, target)).ToList();
        return all.Where(e => e.Time >= since && (book.Matches(e, target) || references.Any(r => book.SameDevice(e, r))))
            .OrderBy(e => e.Time).ToList();
    }

    /// <summary>Prove della linea Internet, dalla più recente.</summary>
    public IEnumerable<NetOpsEntry> InternetSpeedTests => Data.Entries.Where(e => e is { Tool: NetTool.InternetSpeed, InternetSpeed: not null });

    /// <summary>Ping passati verso lo stesso bersaglio, dal più vecchio (per il grafico "storico delle prove").</summary>
    public IReadOnlyList<NetOpsEntry> PingHistory(string target) => Data.Entries
        .Where(e => e.Tool == NetTool.Ping && e.AvgMs is not null && string.Equals(e.Target, target, StringComparison.OrdinalIgnoreCase))
        .OrderBy(e => e.Time).ToList();

    public void Clear()
    {
        Data.Entries.Clear();
        Data.Recent.Clear();
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static NetOpsLog Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<NetOpsData>(File.ReadAllText(path), Json) is { } data)
            {
                data.Entries ??= new();
                data.Recent ??= new();
                data.PublicIps ??= new();
                RepairReceivedSummaries(data.Entries);
                foreach (var e in data.Entries) (e.Summary, e.Options) = (SavedText.Now(e.Summary), SavedText.Now(e.Options));
                var log = new NetOpsLog(data);
                log.Prune(DateTimeOffset.Now, full: true);
                return log;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
        return new NetOpsLog(new NetOpsData());
    }

    /// <summary>
    /// Prove di throughput ricevute fino alla 1.1.0: salvate senza i secondi, l'esito diceva «picco 0,0 Mbit/s».
    /// Si riscrive l'esito da quello che c'è (velocità media, jitter e persi restano veri).
    /// </summary>
    public static void RepairReceivedSummaries(IEnumerable<NetOpsEntry> entries)
    {
        foreach (var e in entries)
            if (e is { Tool: NetTool.Throughput, Ok: true, Throughput: { Received: true, Udp: false, PerSecond.Length: 0 } r })
                e.Summary = r.Summary;
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Serialize());
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Una prova che non si può scrivere (es. un valore infinito) si toglie: non deve impedire di salvare tutte le altre.</summary>
    private string Serialize()
    {
        try
        {
            return JsonSerializer.Serialize(Data, Json);
        }
        catch (ArgumentException)
        {
            Data.Entries.RemoveAll(e =>
            {
                try { JsonSerializer.Serialize(e, Json); return false; }
                catch (ArgumentException) { return true; }
            });
            return JsonSerializer.Serialize(Data, Json);
        }
    }

    public static string ToolName(NetTool tool) => tool switch
    {
        NetTool.Ping => "Ping",
        NetTool.Trace => "Traceroute",
        NetTool.Dns => L.T("net-ops-log.dns-lookup"),
        NetTool.Ports => L.T("net-ops-log.port-scan"),
        NetTool.PublicIp => L.T("net-ops-log.public-ip"),
        NetTool.Rir => "RiR Query",
        NetTool.Throughput => "Throughput",
        NetTool.InternetSpeed => L.T("net-ops-log.internet-speed"),
        _ => L.T("net-ops-log.router-test"),
    };
}
