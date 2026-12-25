using IntExt.Core.Ipc;

namespace IntExt.Core.Resources;

/// <summary>
/// Un intervallo dello storico di sistema (un minuto, o un'ora per i dati più vecchi di una settimana).
/// Minutes = minuti registrati; le somme divise per Minutes danno le medie. Byte = totali dell'intervallo.
/// CPU, memoria e attività del disco sono percentuali.
/// </summary>
public sealed record SystemSlice(
    long Time,
    int Minutes,
    double CpuSum,
    double CpuMax,
    double MemorySum,
    double MemoryMax,
    double DiskSum,
    double DiskMax,
    long ReadBytes,
    long WriteBytes,
    long SentBytes,
    long ReceivedBytes);

/// <summary>
/// Consumo di un'applicazione in un intervallo (minuto o ora). Minutes = minuti in cui era tra le app più attive;
/// CpuSum (punti % × minuti) e MemorySum (byte × minuti) divisi per i minuti danno le medie.
/// </summary>
public sealed record AppSlice(
    string Key,
    string Name,
    string? Path,
    long Time,
    int Minutes,
    double CpuSum,
    double CpuMax,
    double MemorySum,
    double MemoryMax,
    long ReadBytes,
    long WriteBytes,
    long NetBytes);

/// <summary>Un punto del grafico dello storico di sistema. Minutes = 0: nessun dato in quell'intervallo.</summary>
public sealed record ResourcePointDto(
    DateTimeOffset Start,
    int Minutes,
    double CpuAvg,
    double CpuMax,
    double MemoryAvg,
    double MemoryMax,
    double DiskAvg,
    double DiskMax,
    double ReadPerSecond,
    double WritePerSecond,
    double SentPerSecond,
    double ReceivedPerSecond,
    double? PowerAvg = null,
    double? PowerMax = null)
{
    /// <summary>Scritture temporanee, permanenti e non classificate al secondo (null: storico delle scritture spento in quell'intervallo).</summary>
    public double? TemporaryWritePerSecond { get; init; }
    public double? PermanentWritePerSecond { get; init; }
    public double? UnknownWritePerSecond { get; init; }

    /// <summary>GPU (la scheda più usata, in %) media e picco; null: nessuna lettura in quell'intervallo (prima della 0.18).</summary>
    public double? GpuAvg { get; init; }
    public double? GpuMax { get; init; }
}

/// <summary>
/// "Consumo stimato" di un minuto (o un'ora): Minutes = minuti con almeno una lettura; WattsSum / Minutes = media in watt.
/// </summary>
public sealed record PowerSlice(long Time, int Minutes, double WattsSum, double WattsMax);

/// <summary>
/// Scritture sul disco di un minuto (o un'ora) divise per tipo, in byte. Minutes = minuti con l'ascolto attivo.
/// Solo con lo storico delle scritture acceso (Impostazioni o Preferenze).
/// </summary>
public sealed record WriteSplitSlice(long Time, int Minutes, long TemporaryBytes, long PermanentBytes, long UnknownBytes);

/// <summary>Un punto del grafico di una sola app. Minutes = minuti in cui era tra le più attive (0 = mai).</summary>
public sealed record AppPointDto(
    DateTimeOffset Start,
    int Minutes,
    double Cpu,
    double Memory,
    double ReadPerSecond,
    double WritePerSecond,
    double NetPerSecond);

/// <summary>
/// Totali di un'app nel periodo. CpuAvg = media sull'intero periodo registrato; MemoryAvg = media nei minuti in cui c'era.
/// CpuPeak = minuto più pesante (media di quel minuto).
/// </summary>
public sealed record AppTotalDto(
    string Key,
    string Name,
    string? Path,
    int Minutes,
    double CpuAvg,
    double CpuPeak,
    double MemoryAvg,
    double MemoryPeak,
    long ReadBytes,
    long WriteBytes,
    long NetBytes);

/// <summary>Report dello storico di sistema e delle app tra From e To, a intervalli di BucketSeconds.</summary>
public sealed record ResourceHistoryDto(
    DateTimeOffset From,
    DateTimeOffset To,
    int BucketSeconds,
    IReadOnlyList<ResourcePointDto> Points,
    IReadOnlyList<AppTotalDto> Apps)
{
    /// <summary>App scelta (chiave) e i suoi punti, se il report è filtrato su un'app.</summary>
    public string? App { get; init; }
    public IReadOnlyList<AppPointDto>? AppPoints { get; init; }

    /// <summary>Minuti registrati nel periodo (il servizio non registra quando il PC è spento).</summary>
    public int RecordedMinutes { get; init; }

    public long DatabaseBytes { get; init; }
    public int RetentionDays { get; init; }
    public DateTimeOffset? Oldest { get; init; }

    /// <summary>Fine dell'ultimo minuto salvato dal servizio (che salva una volta al minuto); null = storico vuoto.</summary>
    public DateTimeOffset? SavedUntil { get; init; }

    /// <summary>Ultimo "Cancella lo storico" (null = mai, o prima della 0.19.8).</summary>
    public DateTimeOffset? LastCleared { get; init; }

    /// <summary>Dopo quanti giorni i minuti diventano ore.</summary>
    public int MinuteDays { get; init; }

    /// <summary>Energia stimata nel periodo (dal "Consumo stimato"), in wattora; null se mai letto.</summary>
    public double? EnergyWh { get; init; }

    /// <summary>Byte scritti nel periodo per tipo (null se lo storico delle scritture non ha mai registrato nel periodo).</summary>
    public long? TemporaryWriteBytes { get; init; }
    public long? PermanentWriteBytes { get; init; }
    public long? UnknownWriteBytes { get; init; }

    /// <summary>Stato dello storico delle scritture temporanee e permanenti (messo dal servizio).</summary>
    public WriteSplitStatusDto? WriteSplit { get; init; }
}

/// <summary>
/// Storico delle scritture temporanee e permanenti: acceso dall'utente (Enabled); Running = l'ascolto ETW gira; Problem = perché no.
/// </summary>
public sealed record WriteSplitStatusDto(bool Enabled, bool Running, string? Problem);

/// <summary>Un'app ridotta a quello che serve allo storico: CPU %, memoria privata (byte), disco e rete (byte/s).</summary>
public sealed record AppMinuteUsage(string Key, string Name, string? Path, double Cpu, double Memory, double ReadPerSecond, double WritePerSecond, double NetPerSecond)
{
    public double Disk => ReadPerSecond + WritePerSecond;
}

/// <summary>Scelta delle app da registrare a ogni minuto: poche righe, ma le più pesanti per ogni risorsa.</summary>
public static class TopApps
{
    /// <summary>Quante app per risorsa (CPU, memoria, disco, rete).</summary>
    public const int PerMetric = 10;

    /// <summary>Righe al massimo per minuto (le liste delle quattro risorse si sovrappongono quasi sempre).</summary>
    public const int Cap = 25;

    // Sotto queste soglie un'app non è "attiva" per quella risorsa e non entra per quel motivo.
    private const double MinCpu = 0.1, MinDisk = 1024, MinNet = 256, MinMemory = 1024 * 1024;

    /// <summary>Raggruppa i processi per applicazione (stesso eseguibile = stessa app, come in Sistema · App).</summary>
    public static IReadOnlyList<AppMinuteUsage> Group(IEnumerable<ProcessDto> processes) =>
        processes
            .Where(p => p.ProcessId != 0)
            .GroupBy(Processes.AppUsage.KeyOf, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var first = g.First();
                return new AppMinuteUsage(g.Key, first.Name, first.Path,
                    g.Sum(p => p.CpuPercent), g.Sum(p => (double)p.PrivateBytes),
                    g.Sum(p => p.DiskReadPerSecond), g.Sum(p => p.DiskWritePerSecond),
                    g.Sum(p => p.NetSentPerSecond + p.NetReceivedPerSecond));
            })
            .ToList();

    /// <summary>Le prime <see cref="PerMetric"/> per CPU, disco, rete e memoria (solo se attive), al massimo <see cref="Cap"/>.</summary>
    public static IReadOnlyList<AppMinuteUsage> Select(IReadOnlyList<AppMinuteUsage> apps)
    {
        var chosen = new Dictionary<string, AppMinuteUsage>(StringComparer.OrdinalIgnoreCase);
        void Take(Func<AppMinuteUsage, double> value, double min)
        {
            foreach (var a in apps.Where(a => value(a) >= min).OrderByDescending(value).ThenBy(a => a.Key, StringComparer.OrdinalIgnoreCase).Take(PerMetric))
                chosen.TryAdd(a.Key, a);
        }
        Take(a => a.Cpu, MinCpu);
        Take(a => a.Disk, MinDisk);
        Take(a => a.NetPerSecond, MinNet);
        Take(a => a.Memory, MinMemory);
        return chosen.Values
            .OrderByDescending(Score)
            .ThenBy(a => a.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Cap)
            .ToList();
    }

    /// <summary>Peso complessivo per tagliare l'elenco: 1% di CPU ≈ 1 MB/s di disco o rete ≈ 100 MB di memoria.</summary>
    private static double Score(AppMinuteUsage a) =>
        a.Cpu + (a.Disk + a.NetPerSecond) / (1024 * 1024) + a.Memory / (100 * 1024 * 1024);
}

/// <summary>
/// Raccoglie i campioni di sistema (ogni pochi secondi) e consegna un <see cref="SystemSlice"/> per ogni minuto concluso.
/// I byte sono stimati dalle velocità medie del minuto.
/// </summary>
public sealed class SystemMinuteAccumulator
{
    private long _minute = long.MinValue;
    private int _count;
    private double _cpu, _cpuMax, _mem, _memMax, _disk, _diskMax, _read, _write, _sent, _received;

    public static long MinuteOf(DateTimeOffset time)
    {
        var s = time.ToUnixTimeSeconds();
        return s - (((s % 60) + 60) % 60);
    }

    /// <summary>Aggiunge un campione; se è iniziato un nuovo minuto ritorna quello appena concluso.</summary>
    public SystemSlice? Add(DateTimeOffset time, double cpu, double memory, double disk, double read, double write, double sent, double received)
    {
        var minute = MinuteOf(time);
        SystemSlice? done = null;
        if (minute != _minute)
        {
            done = Complete();
            _minute = minute;
            _count = 0;
            _cpu = _cpuMax = _mem = _memMax = _disk = _diskMax = _read = _write = _sent = _received = 0;
        }
        _count++;
        _cpu += cpu; _cpuMax = Math.Max(_cpuMax, cpu);
        _mem += memory; _memMax = Math.Max(_memMax, memory);
        _disk += disk; _diskMax = Math.Max(_diskMax, disk);
        _read += read; _write += write; _sent += sent; _received += received;
        return done;
    }

    /// <summary>Il minuto in corso (es. alla chiusura del servizio), se ha almeno un campione.</summary>
    public SystemSlice? Complete()
    {
        if (_count == 0 || _minute == long.MinValue) return null;
        double n = _count;
        // Un minuto vale un minuto anche con pochi campioni: le velocità medie × 60 secondi danno i byte.
        return new SystemSlice(_minute, 1, _cpu / n, _cpuMax, _mem / n, _memMax, _disk / n, _diskMax,
            (long)(_read / n * 60), (long)(_write / n * 60), (long)(_sent / n * 60), (long)(_received / n * 60));
    }
}

/// <summary>
/// GPU di un minuto (o un'ora): Minutes = minuti con almeno una lettura; UsageSum / Minutes = media in percentuale
/// della scheda più usata in ogni istante, UsageMax il picco.
/// </summary>
public sealed record GpuSlice(long Time, int Minutes, double UsageSum, double UsageMax);

/// <summary>Raccoglie le letture della GPU e consegna un <see cref="GpuSlice"/> per ogni minuto concluso (riusa la logica del consumo).</summary>
public sealed class GpuMinuteAccumulator
{
    private readonly PowerMinuteAccumulator _inner = new();

    public GpuSlice? Add(DateTimeOffset time, double percent) => Convert(_inner.Add(time, percent));

    public GpuSlice? Complete() => Convert(_inner.Complete());

    private static GpuSlice? Convert(PowerSlice? s) => s is null ? null : new GpuSlice(s.Time, s.Minutes, s.WattsSum, s.WattsMax);
}

/// <summary>Raccoglie le letture del "Consumo stimato" e consegna un <see cref="PowerSlice"/> per ogni minuto concluso.</summary>
public sealed class PowerMinuteAccumulator
{
    private long _minute = long.MinValue;
    private int _count;
    private double _sum, _max;

    public PowerSlice? Add(DateTimeOffset time, double watts)
    {
        var minute = SystemMinuteAccumulator.MinuteOf(time);
        PowerSlice? done = null;
        if (minute != _minute)
        {
            done = Complete();
            _minute = minute;
            _count = 0;
            _sum = _max = 0;
        }
        _count++;
        _sum += watts;
        _max = Math.Max(_max, watts);
        return done;
    }

    public PowerSlice? Complete() =>
        _count == 0 || _minute == long.MinValue ? null : new PowerSlice(_minute, 1, _sum / _count, _max);
}
