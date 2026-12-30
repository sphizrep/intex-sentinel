using System.Collections.ObjectModel;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>
/// Chiede al servizio le letture dei sensori per tutto il tempo in cui l'app è in esecuzione: ogni 2 secondi
/// con la pagina Sensori aperta, ogni 6 secondi altrimenti. Tiene lo storico per i grafici (in memoria, riparte
/// a ogni avvio dell'app) e controlla le soglie degli avvisi. Nessun dato esce dal PC.
/// </summary>
public sealed class SensorMonitor(DashboardModel model, UiSettings settings) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SensorThresholdMonitor _thresholds = new();
    private readonly Dictionary<string, MetricHistory> _history = new();
    // Tempo che non segue l'orologio del PC: se viene corretto (a mano o dalla rete), durate e pause delle soglie e i
    // secondi dello storico restano quelli veri. L'ora scritta negli avvisi è quella dell'orologio.
    private readonly SteadyClock _steady = new();
    private DateTimeOffset? _lastSample;
    private int _tick;
    private bool _busy;

    private readonly HashSet<object> _watchers = new();

    /// <summary>True mentre almeno una pagina che mostra i sensori è visibile: letture più frequenti.</summary>
    public bool Fast => _watchers.Count > 0;

    /// <summary>Una pagina dichiara se sta mostrando i sensori (visibile) oppure no.</summary>
    public void Watch(object page, bool visible)
    {
        if (visible)
        {
            if (_watchers.Add(page)) UiScope.OnEnd(() => _watchers.Remove(page)); // non tiene la pagina dopo la chiusura
        }
        else _watchers.Remove(page);
    }

    public SensorsDto? Latest { get; private set; }

    /// <summary>Messaggio se il servizio non risponde.</summary>
    public string? Error { get; private set; }

    /// <summary>Secondi di storico raccolti finora.</summary>
    public int SecondsCollected { get; private set; }

    /// <summary>Avvisi recenti, il più nuovo in cima (al massimo 100).</summary>
    public ObservableCollection<SensorAlertRow> Recent { get; } = new();

    /// <summary>
    /// Allarmi in corso adesso: sensori oltre la soglia da almeno il tempo della regola, con le soglie di adesso.
    /// Si svuota quando i valori rientrano, quando la soglia viene alzata o spenta e quando il servizio non risponde.
    /// </summary>
    public IReadOnlyList<SensorAlert> Active => _thresholds.Active;

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }
    private readonly ScopedEvent<Action<SensorAlert>> _raisedEvent = new();
    public event Action<SensorAlert>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            if (!Fast && _tick++ % 3 != 0) return;
            await PollAsync();
        };
        _timer.Start();
    }

    /// <summary>Storico del "Consumo stimato" in watt (vuoto se il PC non ha sensori di potenza).</summary>
    public MetricHistory Power { get; } = new();

    /// <summary>Il "Consumo stimato" è mai stato letto?</summary>
    public bool HasPower { get; private set; }

    /// <summary>Storico di un sensore (null se non è mai stato letto).</summary>
    public MetricHistory? History(string key) => _history.GetValueOrDefault(key);

    /// <summary>Legge subito i sensori (es. quando si apre la pagina).</summary>
    public async Task PollAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var response = await model.SendAsync(new IpcRequest(IpcRequestKind.GetSensors));
            if (response is not { Ok: true, Sensors: { } s })
            {
                Error = response?.Error ?? L.T("sensor-monitor.service-not-reachable");
                _thresholds.Unknown();
                _updatedEvent.Handlers?.Invoke();
                return;
            }
            Error = null;
            Latest = s;

            // Lo storico conta un campione al secondo: una lettura vale per i secondi passati dalla precedente.
            var now = DateTimeOffset.Now;
            var steady = _steady.Now;
            var seconds = _lastSample is { } last ? (int)Math.Clamp(Math.Round((steady - last).TotalSeconds), 1, 30) : 1;
            _lastSample = steady;
            SecondsCollected += seconds;
            foreach (var (sensor, key) in SensorGroups.UniqueKeys(s.Sensors))
            {
                if (!SensorGroups.HasHistory(sensor)) continue;
                if (!_history.TryGetValue(key, out var history)) _history[key] = history = new MetricHistory();
                for (var i = 0; i < seconds; i++) history.Add(sensor.Value!.Value);
            }

            if (s.PowerWatts is { } watts)
            {
                HasPower = true;
                for (var i = 0; i < seconds; i++) Power.Add(watts);
            }

            foreach (var alert in _thresholds.Check(steady, settings.SensorThresholds, s.Sensors))
            {
                Recent.Insert(0, new SensorAlertRow(now, alert.Title, alert.Text));
                while (Recent.Count > 100) Recent.RemoveAt(Recent.Count - 1);
                // Un avviso nato dai dati d'esempio della prova con le foto resta nell'elenco, ma non diventa una notifica di Windows.
                if (ServiceClient.Example is null) _raisedEvent.Handlers?.Invoke(alert);
            }
            _updatedEvent.Handlers?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose() => _timer.Stop();
}

public sealed record SensorAlertRow(DateTimeOffset Time, string Title, string Text)
{
    public string TimeText => DisplayUnits.When(Time);
}
