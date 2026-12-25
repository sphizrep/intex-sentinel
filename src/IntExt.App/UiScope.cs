using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;

namespace IntExt.App;

/// <summary>
/// Vita della dashboard (1.0, memoria a finestra chiusa). Tutto ciò che pagine e grafici agganciano agli oggetti che
/// restano vivi con l'app (modello, monitor, impostazioni statiche) viene registrato nel «periodo» della finestra aperta
/// e staccato in un colpo solo quando la finestra si chiude: così la dashboard chiusa non resta in memoria agganciata
/// agli aggiornamenti (la causa delle perdite di memoria) e i suoi timer si fermano.
/// Quello che l'app aggancia all'avvio (notifiche, avvisi, Blocca/Consenti) sta nel periodo 0, che non finisce mai.
/// </summary>
internal static class UiScope
{
    private static int _current;
    private static int _last;
    private static int _late;
    private static DateTime _lateUntil;

    /// <summary>
    /// Dopo la chiusura la finestra può ancora finire lavori già in coda (pagine costruite a Loaded, BeginInvoke):
    /// per qualche secondo ciò che agganciano finisce nel periodo appena chiuso e viene staccato dai passaggi successivi.
    /// </summary>
    private static readonly TimeSpan LateWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan[] Sweeps = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6)];
    private static readonly object Gate = new();
    private static readonly List<IScopedEvent> Events = new();
    private static readonly Dictionary<int, List<Action>> Cleanups = new();

    /// <summary>Periodo attuale: quello della dashboard aperta, solo sul thread della finestra (0 = app, non finisce mai).</summary>
    public static int Current
    {
        get
        {
            if (Application.Current?.Dispatcher.CheckAccess() != true) return 0;
            if (_current != 0) return _current;
            return _late != 0 && DateTime.UtcNow < _lateUntil ? _late : 0;
        }
    }

    /// <summary>Apre un periodo nuovo (alla creazione della dashboard).</summary>
    public static int Begin()
    {
        lock (Gate)
        {
            _late = 0;
            _current = ++_last;
        }
        return _current;
    }

    /// <summary>
    /// Chiude un periodo: stacca tutti i gestori agganciati in quel periodo agli eventi degli oggetti dell'app ed esegue
    /// le pulizie registrate (timer fermati, iscrizioni tolte). Ritorna quanti gestori sono stati staccati.
    /// </summary>
    public static int End(int scope)
    {
        var dropped = Release(scope, closing: true);
        // Passaggi successivi per quello che la finestra chiusa aggancia ancora mentre finisce i lavori in coda.
        if (Application.Current?.Dispatcher is { } dispatcher)
            foreach (var delay in Sweeps)
            {
                var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = delay };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    Release(scope, closing: false);
                };
                timer.Start();
            }
        return dropped;
    }

    private static int Release(int scope, bool closing)
    {
        List<Action>? cleanups;
        IScopedEvent[] events;
        lock (Gate)
        {
            if (closing && _current == scope)
            {
                _current = 0;
                _late = scope;
                _lateUntil = DateTime.UtcNow + LateWindow;
            }
            Cleanups.Remove(scope, out cleanups);
            events = Events.ToArray();
        }
        foreach (var cleanup in cleanups ?? [])
        {
            try
            {
                cleanup();
            }
            catch (Exception ex)
            {
                CrashLog.Write("Pulizia alla chiusura della dashboard", ex);
            }
        }
        var dropped = 0;
        foreach (var e in events) dropped += e.Drop(scope);
        return dropped;
    }

    /// <summary>Da eseguire quando la dashboard si chiude (nulla se chiamato fuori dalla dashboard).</summary>
    public static void OnEnd(Action cleanup)
    {
        var scope = Current;
        if (scope == 0) return;
        lock (Gate)
        {
            if (!Cleanups.TryGetValue(scope, out var list)) Cleanups[scope] = list = new();
            list.Add(cleanup);
        }
    }

    /// <summary>Un timer di una pagina si ferma quando la dashboard si chiude (un timer acceso tiene viva la pagina).</summary>
    public static DispatcherTimer Track(DispatcherTimer timer)
    {
        OnEnd(timer.Stop);
        return timer;
    }

    /// <summary>Si iscrive ai cambi di una raccolta che vive con l'app; l'iscrizione si toglie alla chiusura della dashboard.</summary>
    public static void Subscribe(INotifyCollectionChanged collection, NotifyCollectionChangedEventHandler handler)
    {
        collection.CollectionChanged += handler;
        OnEnd(() => collection.CollectionChanged -= handler);
    }

    internal static void Register(IScopedEvent e)
    {
        lock (Gate) Events.Add(e);
    }
}

internal interface IScopedEvent
{
    int Drop(int scope);
}

/// <summary>
/// Evento di un oggetto che vive con l'app: ricorda in quale periodo di <see cref="UiScope"/> è stato agganciato ogni gestore,
/// così alla chiusura della dashboard si staccano tutti quelli delle sue pagine. Si dichiara così:
/// <c>public event Action? Updated { add =&gt; _updated.Add(value); remove =&gt; _updated.Remove(value); }</c>
/// e si lancia con <c>_updated.Handlers?.Invoke()</c>.
/// </summary>
internal sealed class ScopedEvent<T> : IScopedEvent where T : Delegate
{
    private readonly object _gate = new();
    private readonly List<(T Handler, int Scope)> _handlers = new();

    public ScopedEvent() => UiScope.Register(this);

    /// <summary>Tutti i gestori insieme (null se nessuno), da chiamare come l'evento.</summary>
    public T? Handlers { get; private set; }

    public int Count
    {
        get { lock (_gate) return _handlers.Count; }
    }

    public void Add(T? handler)
    {
        if (handler is null) return;
        var scope = UiScope.Current;
        lock (_gate)
        {
            _handlers.Add((handler, scope));
            Rebuild();
        }
    }

    public void Remove(T? handler)
    {
        if (handler is null) return;
        lock (_gate)
        {
            for (var i = _handlers.Count - 1; i >= 0; i--)
            {
                if (!_handlers[i].Handler.Equals(handler)) continue;
                _handlers.RemoveAt(i);
                Rebuild();
                return;
            }
        }
    }

    public int Drop(int scope)
    {
        lock (_gate)
        {
            var n = _handlers.RemoveAll(h => h.Scope == scope);
            if (n > 0) Rebuild();
            return n;
        }
    }

    private void Rebuild() => Handlers = (T?)Delegate.Combine(_handlers.Select(h => (Delegate)h.Handler).ToArray());
}
