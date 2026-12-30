using System.Collections.ObjectModel;
using System.Windows.Threading;
using IntExt.Core.Disks;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>
/// Salute dei dischi per tutto il tempo in cui l'app è in esecuzione: chiede al servizio i dati SMART un minuto dopo
/// l'avvio e poi ogni 30 minuti, e avvisa quando un disco peggiora (DiskHealthWatch). Usa una sua connessione al
/// servizio, così le operazioni lunghe della pagina Dischi (anteprima e pulizia) non fermano il resto della dashboard.
/// </summary>
public sealed class DiskMonitor(UiSettings settings) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly ServiceClient _client = new();
    private bool _busy;

    public DisksDto? Latest { get; private set; }
    public string? Error { get; private set; }

    /// <summary>Avvisi recenti, il più nuovo in cima (al massimo 50).</summary>
    public ObservableCollection<SensorAlertRow> Recent { get; } = new();

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }
    private readonly ScopedEvent<Action<DiskHealthAlert>> _raisedEvent = new();
    public event Action<DiskHealthAlert>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromMinutes(30);
            await PollAsync();
        };
        _timer.Start();
    }

    /// <summary>Richiesta al servizio sulla connessione dei dischi (può durare qualche secondo).</summary>
    public Task<IpcResponse?> SendAsync(IpcRequest request) => _client.RequestAsync(request);

    /// <summary>Legge subito i dischi (anche all'apertura della pagina) e controlla le soglie.</summary>
    public async Task PollAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var response = await SendAsync(new IpcRequest(IpcRequestKind.GetDisks));
            if (response is not { Ok: true, Disks: { } disks })
            {
                Error = response?.Error ?? L.T("disk-monitor.intex-sentinel-service-isnt-responding");
                _updatedEvent.Handlers?.Invoke();
                return;
            }
            Error = null;
            Latest = disks;
            Check();
            _updatedEvent.Handlers?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Ricontrolla con le soglie attuali (anche dopo che l'utente le ha cambiate).</summary>
    public void Check()
    {
        if (Latest is not { } disks) return;
        var watch = new DiskHealthWatch(settings.DiskWatch);
        var before = settings.DiskWatch.ToDictionary(kv => kv.Key, kv => kv.Value);
        var alerts = watch.Check(disks.Disks, settings.DiskThresholds);
        if (!before.OrderBy(kv => kv.Key).SequenceEqual(settings.DiskWatch.OrderBy(kv => kv.Key))) settings.Save();
        foreach (var alert in alerts)
        {
            Recent.Insert(0, new SensorAlertRow(DateTimeOffset.Now, alert.Title, alert.Text));
            while (Recent.Count > 50) Recent.RemoveAt(Recent.Count - 1);
            _raisedEvent.Handlers?.Invoke(alert);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _client.Dispose();
    }
}
