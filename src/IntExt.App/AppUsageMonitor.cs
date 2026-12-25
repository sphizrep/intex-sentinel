using System.Windows.Threading;
using IntExt.Core.Ipc;
using IntExt.Core.Processes;

namespace IntExt.App;

/// <summary>
/// Legge i processi dal servizio per tutto il tempo in cui l'app è in esecuzione: ogni 2 secondi con la pagina
/// Processi o App aperta, ogni 6 secondi altrimenti. Tiene lo storico del consumo per applicazione (in memoria,
/// riparte a ogni avvio dell'app) per i grafici di Sistema · App. Nessun dato esce dal PC.
/// </summary>
public sealed class AppUsageMonitor(DashboardModel model, UiSettings settings) : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly HashSet<object> _watchers = new();
    private DateTimeOffset? _lastSample;
    private int _tick;
    private bool _busy;

    public AppUsageHistory History { get; } = new() { Pinned = settings.FollowedApps };

    public ProcessesDto? Latest { get; private set; }
    public IReadOnlyList<AppUsage> LatestApps { get; private set; } = [];

    /// <summary>Messaggio se il servizio non risponde o non legge i processi.</summary>
    public string? Error { get; private set; }

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    public bool Fast => _watchers.Count > 0;

    /// <summary>Una pagina dichiara se sta mostrando i processi (visibile) oppure no.</summary>
    public void Watch(object page, bool visible)
    {
        if (visible)
        {
            // Alla chiusura della dashboard la pagina smette comunque di guardare (non resta tenuta in memoria da qui).
            if (_watchers.Add(page)) UiScope.OnEnd(() => _watchers.Remove(page));
        }
        else _watchers.Remove(page);
    }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            if (!Fast && _tick++ % 3 != 0) return;
            await PollAsync();
        };
        _timer.Start();
    }

    public async Task PollAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var response = await model.SendAsync(new IpcRequest(IpcRequestKind.GetProcesses));
            if (response is not { Ok: true, Processes: { } data })
            {
                Error = response?.Error is { } error
                    ? $"Il servizio non ha potuto leggere i processi: {error}"
                    : "Il servizio di InteX Sentinel non risponde: l'elenco dei processi non è disponibile.";
                _updatedEvent.Handlers?.Invoke();
                return;
            }
            Error = null;
            Latest = data;
            LatestApps = AppUsage.Group(data.Processes);

            // Lo storico conta un campione al secondo: una lettura vale per i secondi passati dalla precedente.
            var now = DateTimeOffset.Now;
            var seconds = _lastSample is { } last ? (int)Math.Clamp(Math.Round((now - last).TotalSeconds), 1, 30) : 1;
            _lastSample = now;
            History.Pinned = settings.FollowedApps;
            History.Add(LatestApps, seconds);
            _updatedEvent.Handlers?.Invoke();
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose() => _timer.Stop();
}
