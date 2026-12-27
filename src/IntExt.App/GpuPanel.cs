using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Hardware;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>Storico in memoria di una scheda video o dell'NPU (come per CPU e memoria: fino alle ultime 24 ore).</summary>
public sealed class GpuHistory
{
    public MetricHistory Utilization { get; } = new();
    public MetricHistory DedicatedUsed { get; } = new();
    public MetricHistory SharedUsed { get; } = new();

    /// <summary>Un'ora al secondo per ogni tipo di motore (3D, Copia, Decodifica video…), per i piccoli grafici della pagina GPU.</summary>
    public Dictionary<string, MetricHistory> Engines { get; } = new();
}

/// <summary>
/// Campiona schede video e NPU ogni secondo, in sottofondo (i contatori per processo possono essere migliaia),
/// per tutto il tempo in cui l'app è aperta. Nessun privilegio richiesto.
/// </summary>
public sealed class GpuPanel : IDisposable
{
    public static GpuPanel Shared { get; } = new();

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private Timer? _timer;
    private GpuSampler? _sampler;
    private int _busy;

    public GpuSample? Last { get; private set; }
    public Dictionary<string, GpuHistory> History { get; } = new();
    public int SecondsCollected { get; private set; }

    /// <summary>Messaggio se i contatori delle schede video non sono disponibili.</summary>
    public string? Failure { get; private set; }

    /// <summary>Scatta sul thread della finestra dopo ogni lettura.</summary>
    private readonly ScopedEvent<Action> _updatedEvent = new();
    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    public IEnumerable<GpuAdapterSample> Gpus => Last?.Adapters.Where(a => a.Kind == GpuKind.Gpu) ?? [];
    public GpuAdapterSample? Npu => Last?.Adapters.FirstOrDefault(a => a.Kind == GpuKind.Npu);

    /// <summary>Percentuale di GPU di un processo (la scheda più usata), 0 se non la usa.</summary>
    public double ProcessUsage(int pid) => Last?.PerProcess.GetValueOrDefault(pid) ?? 0;

    public GpuHistory? HistoryOf(string luid) => History.GetValueOrDefault(luid);

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    private volatile bool _example;

    /// <summary>
    /// Solo la prova con le foto (vedi <see cref="ExampleData"/>): una lettura d'esempio, trattata come quelle dei
    /// contatori di Windows, che da qui in poi non vengono più letti; con null si torna alle letture vere.
    /// </summary>
    internal void ShowExample(GpuSample? sample)
    {
        _example = sample is not null;
        if (sample is null) return;
        Failure = null;
        Apply(sample);
    }

    private void Tick()
    {
        if (_example) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // lettura precedente ancora in corso
        try
        {
            GpuSample sample;
            try
            {
                _sampler ??= new GpuSampler();
                sample = _sampler.Sample();
            }
            catch (Exception ex)
            {
                _timer?.Dispose();
                _ui.InvokeAsync(() =>
                {
                    if (_example) return;
                    Failure = ex.Message;
                    _updatedEvent.Handlers?.Invoke();
                });
                return;
            }
            _ui.InvokeAsync(() => { if (!_example) Apply(sample); });
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private IntExt.Core.Resources.MinuteSeries? _pendingSeed;

    /// <summary>
    /// Antepone all'utilizzo della scheda video i minuti salvati dal servizio. Il servizio salva solo «la scheda più usata»:
    /// i minuti vanno a una scheda soltanto se nel PC ce n'è una sola (con più schede non si saprebbe di quale fossero).
    /// Se la prima lettura non è ancora arrivata, aspetta quella.
    /// </summary>
    public void Seed(IntExt.Core.Resources.MinuteSeries utilization)
    {
        if (utilization.Count == 0) return;
        _pendingSeed = utilization;
        if (Last is not null) ApplySeed();
    }

    private void ApplySeed()
    {
        if (_pendingSeed is not { } seed) return;
        _pendingSeed = null;
        var gpus = Gpus.ToList();
        if (gpus.Count != 1 || !History.TryGetValue(gpus[0].Luid, out var h)) return;
        h.Utilization.Prepend(seed.Avg, seed.Min, seed.Max);
        SecondsCollected += seed.Count * 60;
    }

    private void Apply(GpuSample sample)
    {
        Last = sample;
        SecondsCollected++;
        foreach (var a in sample.Adapters)
        {
            if (!History.TryGetValue(a.Luid, out var h)) History[a.Luid] = h = new GpuHistory();
            h.Utilization.Add(a.Utilization);
            h.DedicatedUsed.Add(a.DedicatedUsed);
            h.SharedUsed.Add(a.SharedUsed);
            foreach (var type in h.Engines.Keys.Union(a.Engines.Keys).ToList())
            {
                if (!h.Engines.TryGetValue(type, out var e)) h.Engines[type] = e = new MetricHistory();
                e.Add(a.Engines.GetValueOrDefault(type));
            }
        }
        ApplySeed();
        _updatedEvent.Handlers?.Invoke();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _sampler?.Dispose();
    }
}
