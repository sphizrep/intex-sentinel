using System.Windows.Threading;
using IntExt.Core;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Processore in dettaglio per Componenti · Processore: ogni processore logico (ultimi 60 secondi), frequenza,
/// processi, thread e handle. Campiona in sottofondo una volta al secondo solo mentre la pagina è aperta.
/// </summary>
public sealed class CpuDetailPanel : IDisposable
{
    public static CpuDetailPanel Shared { get; } = new();

    public const int CoreSeconds = 60;

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private Timer? _timer;
    private CpuDetailSampler? _sampler;
    private int _busy;

    public CpuDetailSample? Last { get; private set; }

    /// <summary>Ultimi 60 secondi di ogni processore logico.</summary>
    public List<History> Logical { get; } = new();

    /// <summary>Frequenza attuale in MHz, con lo storico come le altre misure.</summary>
    public MetricHistory Frequency { get; } = new();

    public int? PhysicalCores { get; private set; }
    public string? Failure { get; private set; }

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    /// <summary>Accende o spegne la lettura (solo con la pagina visibile: i dati sono soltanto per lei).</summary>
    public void Watch(bool visible)
    {
        if (visible && _timer is null)
        {
            _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
        }
        else if (!visible && _timer is not null)
        {
            _timer.Dispose();
            _timer = null;
        }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            CpuDetailSample sample;
            try
            {
                if (_sampler is null)
                {
                    _sampler = new CpuDetailSampler();
                    var cores = CpuDetailSampler.PhysicalCores();
                    _ui.InvokeAsync(() => PhysicalCores = cores);
                }
                sample = _sampler.Sample();
            }
            catch (Exception ex)
            {
                _ui.InvokeAsync(() => { Failure = ex.Message; _updatedEvent.Handlers?.Invoke(); });
                return;
            }
            _ui.InvokeAsync(() => Apply(sample));
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private void Apply(CpuDetailSample sample)
    {
        Last = sample;
        while (Logical.Count < sample.Logical.Count) Logical.Add(new History(CoreSeconds));
        for (var i = 0; i < sample.Logical.Count; i++) Logical[i].Add(sample.Logical[i]);
        if (sample.FrequencyMhz > 0) Frequency.Add(sample.FrequencyMhz);
        _updatedEvent.Handlers?.Invoke();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _sampler?.Dispose();
    }
}
