using System.Windows.Threading;
using IntExt.Core;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Batteria del portatile seguita nel tempo (1.1.3, riquadro «Batteria» di Sistema › Risorse): la carica ogni secondo
/// (una lettura di Windows che non costa nulla) e ogni 15 secondi capacità, potenza e cicli. Parte solo quando una pagina
/// la chiede, cioè solo sui portatili; con la dashboard chiusa si ferma.
/// </summary>
internal static class BatteryWatch
{
    private static readonly ScopedEvent<Action> UpdatedEvent = new();
    public static event Action? Updated { add => UpdatedEvent.Add(value); remove => UpdatedEvent.Remove(value); }

    private static DispatcherTimer? _timer;
    private static DateTime _reportAt = DateTime.MinValue;

    /// <summary>Carica in percento, un campione al secondo da quando la pagina è stata aperta la prima volta.</summary>
    public static MetricHistory Charge { get; } = new();

    public static (int Percent, bool Charging, TimeSpan? Left)? Latest { get; private set; }

    public static BatteryInfo.Report? Report { get; private set; }

    public static void Start()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Sample();
        _timer.Start();
        Sample();
    }

    private static void Sample()
    {
        // Nessuna pagina in ascolto (dashboard chiusa): ci si ferma, alla prossima apertura riparte.
        if (UpdatedEvent.Count == 0 && Latest is not null)
        {
            _timer?.Stop();
            _timer = null;
            return;
        }
        Latest = PowerState.Battery();
        if (Latest is { } b) Charge.Add(b.Percent);
        if (DateTime.UtcNow - _reportAt >= TimeSpan.FromSeconds(15))
        {
            _reportAt = DateTime.UtcNow;
            try { Report = PowerState.BatteryReport(); }
            catch (Exception ex) { CrashLog.Write("Batteria: capacità e cicli non letti", ex); Report = null; }
        }
        UpdatedEvent.Handlers?.Invoke();
    }
}
