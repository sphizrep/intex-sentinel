using System.Windows.Threading;
using IntExt.Core;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Campiona CPU, memoria, disco e rete ogni secondo per tutto il tempo in cui l'app è in esecuzione
/// (anche con la dashboard chiusa), così i grafici possono mostrare fino alle ultime 24 ore.
/// All'avvio riceve davanti i minuti salvati dal servizio (<see cref="HistorySeeder"/>): le viste lunghe non ripartono vuote.
/// </summary>
public sealed class SystemPanel : IDisposable
{
    /// <summary>Unica istanza, avviata all'avvio dell'app.</summary>
    public static SystemPanel Shared { get; } = new();

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private SystemSampler? _sampler;

    public MetricHistory Cpu { get; } = new();
    public MetricHistory Memory { get; } = new();
    public MetricHistory Disk { get; } = new();
    public MetricHistory NetSent { get; } = new();
    public MetricHistory NetReceived { get; } = new();

    public SystemSample? Last { get; private set; }

    /// <summary>Secondi di storico raccolti finora.</summary>
    public int SecondsCollected { get; private set; }

    /// <summary>Messaggio d'errore se i contatori di sistema non sono disponibili.</summary>
    public string? Failure { get; private set; }

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    private SystemPanel()
    {
        _timer.Tick += (_, _) => Tick();
    }

    public void Start()
    {
        try
        {
            _sampler ??= new SystemSampler();
            _timer.Start();
        }
        catch (Exception ex)
        {
            Failure = ex.Message;
            _updatedEvent.Handlers?.Invoke();
        }
    }

    private void Tick()
    {
        if (_sampler is null) return;
        SystemSample s;
        try
        {
            s = _sampler.Sample();
        }
        catch (Exception ex)
        {
            Failure = ex.Message;
            _timer.Stop();
            _updatedEvent.Handlers?.Invoke();
            return;
        }
        Last = s;
        SecondsCollected++;
        Cpu.Add(s.CpuPercent);
        Memory.Add(s.MemoryTotalBytes == 0 ? 0 : 100.0 * s.MemoryUsedBytes / s.MemoryTotalBytes);
        Disk.Add(s.DiskActivePercent);
        NetSent.Add(s.NetSentBytesPerSec);
        NetReceived.Add(s.NetReceivedBytesPerSec);
        _updatedEvent.Handlers?.Invoke();
    }

    /// <summary>Minuti anteposti dallo storico del servizio (0 = nessuno).</summary>
    public int SeededMinutes { get; private set; }

    /// <summary>Antepone i minuti salvati dal servizio (una volta sola, tutte le serie della stessa lunghezza).</summary>
    public void Seed(IntExt.Core.Resources.MinuteSeries cpu, IntExt.Core.Resources.MinuteSeries memory, IntExt.Core.Resources.MinuteSeries disk,
        IntExt.Core.Resources.MinuteSeries sent, IntExt.Core.Resources.MinuteSeries received)
    {
        var n = cpu.Count;
        if (SeededMinutes > 0 || n == 0 || memory.Count != n || disk.Count != n || sent.Count != n || received.Count != n) return;
        Cpu.Prepend(cpu.Avg, cpu.Min, cpu.Max);
        Memory.Prepend(memory.Avg, memory.Min, memory.Max);
        Disk.Prepend(disk.Avg, disk.Min, disk.Max);
        NetSent.Prepend(sent.Avg, sent.Min, sent.Max);
        NetReceived.Prepend(received.Avg, received.Min, received.Max);
        SeededMinutes = n;
        SecondsCollected += n * 60;
        _updatedEvent.Handlers?.Invoke();
    }

    public void Dispose()
    {
        _timer.Stop();
        _sampler?.Dispose();
    }
}
