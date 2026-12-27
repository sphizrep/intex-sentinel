using System.Collections.ObjectModel;
using IntExt.Core.Traffic;

namespace IntExt.App;

/// <summary>
/// Controlla le soglie di traffico a ogni aggiornamento, anche a dashboard chiusa, e tiene gli ultimi avvisi.
/// Tutto avviene sul PC: nessun dato esce.
/// </summary>
public sealed class TrafficAlerts(UiSettings settings)
{
    private readonly ThresholdMonitor _monitor = new();
    // Durate e pause delle soglie si contano con un tempo che non segue l'orologio del PC: se viene corretto mentre un
    // programma è sopra la soglia, «da oltre 30 secondi» non diventa vero (o falso) per il salto dell'ora.
    private readonly IntExt.Core.SteadyClock _steady = new();

    /// <summary>Avvisi recenti, il più nuovo in cima (al massimo 100).</summary>
    public ObservableCollection<TrafficAlertRow> Recent { get; } = new();

    private readonly ScopedEvent<Action<ThresholdAlert>> _raisedEvent = new();

    public event Action<ThresholdAlert>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    /// <summary>Avvisi delle quote di traffico, decisi dal servizio: arrivano con la fotografia e si mostrano una volta.</summary>
    public void AddQuotaEvents(IEnumerable<IntExt.Core.NetControl.QuotaEventDto> events, DateTimeOffset notBefore, Action<IntExt.Core.NetControl.QuotaEventDto> notify)
    {
        foreach (var e in events.Where(e => e.Id > _lastQuotaEvent).OrderBy(e => e.Id))
        {
            _lastQuotaEvent = e.Id;
            if (e.Time < notBefore) continue; // avvisi vecchi (di prima dell'avvio dell'app): restano nella scheda Regole e quote
            Recent.Insert(0, new TrafficAlertRow(e.Time, e.Title, e.Text));
            while (Recent.Count > 100) Recent.RemoveAt(Recent.Count - 1);
            notify(e);
        }
    }

    private long _lastQuotaEvent;

    public void Check(TrafficRates rates, DateTimeOffset now)
    {
        if (rates.SecondsCollected < 2) return;
        var alerts = _monitor.Check(_steady.Now, settings.TrafficThresholds, settings.Line, rates.LatestProgramRates,
            rates.TotalSentLong.Last, rates.TotalReceivedLong.Last);
        foreach (var a in alerts)
        {
            Recent.Insert(0, new TrafficAlertRow(now, a.Title, a.Text));
            while (Recent.Count > 100) Recent.RemoveAt(Recent.Count - 1);
            _raisedEvent.Handlers?.Invoke(a);
        }
    }
}

public sealed record TrafficAlertRow(DateTimeOffset Time, string Title, string Text)
{
    public string TimeText => DisplayUnits.When(Time);
}
