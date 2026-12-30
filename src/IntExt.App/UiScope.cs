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
                Missed.Clear();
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
        if (scope == 0)
        {
            NoteMissed();
            return;
        }
        lock (Gate)
        {
            if (!Cleanups.TryGetValue(scope, out var list)) Cleanups[scope] = list = new();
            list.Add(cleanup);
        }
    }

    private const int MissedLimit = 12;
    private static readonly List<string> Missed = new();

    /// <summary>
    /// Una pulizia chiesta sul thread dell'interfaccia quando nessuna dashboard è aperta e l'ultima è già chiusa da un po':
    /// non verrà mai eseguita. Se a chiederla è una pagina della finestra chiusa che ha finito tardi un lavoro, quella
    /// pagina resta agganciata: si tiene da parte chi l'ha chiesta, per dirlo in crash.log se la finestra non esce dalla memoria.
    /// </summary>
    private static void NoteMissed()
    {
        if (_last == 0 || Application.Current?.Dispatcher.CheckAccess() != true) return;
        lock (Gate)
        {
            if (Missed.Count >= MissedLimit) return;
        }
        string? who = null;
        foreach (var frame in new System.Diagnostics.StackTrace(1, false).GetFrames())
        {
            if (frame.GetMethod() is not { DeclaringType: { } type } method || type == typeof(UiScope)) continue;
            who = $"{type.FullName}.{method.Name}";
            break;
        }
        if (who is null) return;
        lock (Gate)
        {
            if (Missed.Count < MissedLimit && !Missed.Contains(who)) Missed.Add(who);
        }
    }

    /// <summary>Chi ha chiesto una pulizia che non verrà eseguita, dall'ultima chiusura della dashboard.</summary>
    public static IReadOnlyList<string> MissedCleanups()
    {
        lock (Gate) return Missed.ToArray();
    }

    /// <summary>
    /// Rete di sicurezza per una dashboard chiusa che non esce dalla memoria: stacca dagli eventi degli oggetti dell'app i
    /// gestori che appartengono ancora a quella finestra, in qualunque periodo siano finiti (una pagina che finisce un lavoro
    /// lungo dopo la chiusura si aggancia nel periodo 0 o in quello della dashboard riaperta nel frattempo). Ritorna, per
    /// crash.log, il metodo di ogni gestore staccato e il suo periodo: dicono quale pagina teneva la finestra.
    /// </summary>
    public static List<string> DropHandlersOf(Window closed)
    {
        IScopedEvent[] events;
        lock (Gate) events = Events.ToArray();
        var found = new List<string>();
        foreach (var e in events)
            foreach (var (handler, scope) in e.List())
            {
                if (!Reaches(handler.Target, closed, 0, new HashSet<object>(ReferenceEqualityComparer.Instance))) continue;
                e.RemoveHandler(handler);
                found.Add($"{handler.Method.DeclaringType?.FullName}.{handler.Method.Name} (periodo {scope})");
            }
        return found;
    }

    /// <summary>
    /// Vero se da <paramref name="o"/> (la pagina del gestore, oppure l'oggetto che il compilatore crea per una lambda, o una
    /// classe d'aiuto dell'app) si arriva a un elemento che sta nella finestra. Si guardano solo i campi di oggetti di
    /// questo programma, per pochi livelli: non raccolte né oggetti di Windows.
    /// </summary>
    private static bool Reaches(object? o, Window window, int depth, HashSet<object> seen)
    {
        if (o is null || seen.Count > 400 || !seen.Add(o)) return false;
        if (o is DependencyObject element) return ReferenceEquals(RootOf(element), window);
        if (depth >= 3 || o.GetType().Assembly != typeof(UiScope).Assembly) return false;
        for (var type = o.GetType(); type is not null && type != typeof(object); type = type.BaseType)
            foreach (var field in type.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                         | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (field.FieldType.IsValueType || field.FieldType == typeof(string)) continue;
                if (Reaches(field.GetValue(o), window, depth + 1, seen)) return true;
            }
        return false;
    }

    /// <summary>L'elemento più in alto sopra questo: la finestra, se l'elemento è in una finestra (anche chiusa).</summary>
    private static DependencyObject RootOf(DependencyObject element)
    {
        for (var i = 0; i < 1000; i++)
        {
            // Un nodo di testo (Run) non è un Visual: lì VisualTreeHelper darebbe errore.
            var parent = (element is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                             ? System.Windows.Media.VisualTreeHelper.GetParent(element) : null)
                         ?? LogicalTreeHelper.GetParent(element)
                         ?? (element as System.Windows.Controls.ContextMenu)?.PlacementTarget
                         ?? (element as System.Windows.Controls.ToolTip)?.PlacementTarget;
            if (parent is null) break;
            element = parent;
        }
        return element;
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

    /// <summary>I gestori agganciati adesso, ognuno con il suo periodo.</summary>
    IReadOnlyList<(Delegate Handler, int Scope)> List();

    void RemoveHandler(Delegate handler);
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

    public IReadOnlyList<(Delegate Handler, int Scope)> List()
    {
        lock (_gate) return _handlers.Select(h => ((Delegate)h.Handler, h.Scope)).ToList();
    }

    public void RemoveHandler(Delegate handler) => Remove(handler as T);

    private void Rebuild() => Handlers = (T?)Delegate.Combine(_handlers.Select(h => (Delegate)h.Handler).ToArray());
}
