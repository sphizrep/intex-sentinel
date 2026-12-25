namespace IntExt.Core.Resources;

/// <summary>
/// Tiene in memoria i minuti appena registrati e li salva tutti insieme ogni <see cref="FlushInterval"/>:
/// sul disco arriva una piccola transazione al minuto, non una scrittura continua (dalla 0.19.8 ogni minuto invece di
/// ogni 5: lo Storico mostra i dati quasi in diretta, e la transazione resta di poche righe).
/// </summary>
public sealed class ResourceRecorder(ResourceHistoryDatabase database)
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaintainInterval = TimeSpan.FromHours(1);

    private readonly SystemMinuteAccumulator _system = new();
    private readonly List<SystemSlice> _pendingSystem = new();
    private readonly List<AppSlice> _pendingApps = new();
    private readonly PowerMinuteAccumulator _power = new();
    private readonly List<PowerSlice> _pendingPower = new();
    private readonly List<WriteSplitSlice> _pendingWrites = new();
    private readonly GpuMinuteAccumulator _gpu = new();
    private readonly List<GpuSlice> _pendingGpu = new();
    private DateTimeOffset _lastFlush = DateTimeOffset.MinValue;
    private DateTimeOffset _lastMaintain = DateTimeOffset.MinValue;

    public ResourceHistoryDatabase Database => database;

    /// <summary>Un campione di sistema (ogni pochi secondi). True se ha chiuso un minuto.</summary>
    public bool AddSystem(DateTimeOffset time, double cpu, double memory, double disk, double read, double write, double sent, double received)
    {
        if (_system.Add(time, cpu, memory, disk, read, write, sent, received) is not { } minute) return false;
        _pendingSystem.Add(minute);
        return true;
    }

    /// <summary>Una lettura del "Consumo stimato" in watt (ogni pochi secondi, solo se i sensori ne danno uno).</summary>
    public void AddPower(DateTimeOffset time, double watts)
    {
        if (_power.Add(time, watts) is { } minute) _pendingPower.Add(minute);
    }

    /// <summary>Utilizzo della GPU più usata in percentuale (ogni pochi secondi, solo se Windows la espone).</summary>
    public void AddGpu(DateTimeOffset time, double percent)
    {
        if (_gpu.Add(time, percent) is { } minute) _pendingGpu.Add(minute);
    }

    /// <summary>Scritture temporanee e permanenti del minuto che inizia a <paramref name="minute"/> (secondi Unix).</summary>
    public void AddWriteSplit(long minute, IntExt.Core.Disks.WriteSplitBytes bytes) =>
        _pendingWrites.Add(new WriteSplitSlice(minute, 1, bytes.Temporary, bytes.Permanent, bytes.Unknown));

    /// <summary>Le app del minuto che inizia a <paramref name="minute"/> (secondi Unix): si tengono solo le più pesanti.</summary>
    public void AddApps(long minute, IReadOnlyList<AppMinuteUsage> apps)
    {
        foreach (var a in TopApps.Select(apps))
            _pendingApps.Add(new AppSlice(a.Key, a.Name, a.Path, minute, 1, a.Cpu, a.Cpu, a.Memory, a.Memory,
                (long)(a.ReadPerSecond * 60), (long)(a.WritePerSecond * 60), (long)(a.NetPerSecond * 60)));
    }

    /// <summary>Salva se è passato abbastanza tempo dall'ultimo salvataggio (o sempre con <paramref name="force"/>).</summary>
    public bool FlushIfDue(DateTimeOffset now, bool force = false)
    {
        if (_lastFlush == DateTimeOffset.MinValue) _lastFlush = now;
        if (!force && now - _lastFlush < FlushInterval) return false;
        if (force && _system.Complete() is { } current && !_pendingSystem.Any(s => s.Time == current.Time))
            _pendingSystem.Add(current);
        if (force && _power.Complete() is { } watts && !_pendingPower.Any(s => s.Time == watts.Time))
            _pendingPower.Add(watts);
        if (force && _gpu.Complete() is { } gpu && !_pendingGpu.Any(s => s.Time == gpu.Time))
            _pendingGpu.Add(gpu);
        _lastFlush = now;
        if (_pendingSystem.Count == 0 && _pendingApps.Count == 0 && _pendingPower.Count == 0 && _pendingWrites.Count == 0 && _pendingGpu.Count == 0) return false;
        database.Add(_pendingSystem.ToList(), _pendingApps.ToList(), _pendingPower.ToList(), _pendingWrites.ToList(), _pendingGpu.ToList());
        _pendingGpu.Clear();
        _pendingSystem.Clear();
        _pendingApps.Clear();
        _pendingPower.Clear();
        _pendingWrites.Clear();
        return true;
    }

    /// <summary>Riassunto per ora e potatura, al massimo una volta all'ora.</summary>
    public bool MaintainIfDue(DateTimeOffset now)
    {
        if (now - _lastMaintain < MaintainInterval) return false;
        _lastMaintain = now;
        database.Maintain(now);
        return true;
    }
}
