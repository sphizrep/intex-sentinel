using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Una sola app utente per sessione: se ne esiste già una, la nuova le chiede di aprire la dashboard ed esce.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle? showEvent)
    {
        _mutex = mutex;
        _showEvent = showEvent;
    }

    /// <summary>True se questo processo è la prima istanza e deve continuare ad avviarsi.</summary>
    public bool IsFirst => _showEvent is not null;

    public static SingleInstance Acquire()
    {
        var mutex = new Mutex(initiallyOwned: true, AppIdentity.SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            // C'è già un'istanza: le chiediamo di mostrarsi. Se l'evento non esiste ancora (avvio in corso) non facciamo nulla.
            if (EventWaitHandle.TryOpenExisting(AppIdentity.ShowDashboardEventName, out var existing))
            {
                existing.Set();
                existing.Dispose();
            }
            return new SingleInstance(mutex, null);
        }

        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppIdentity.ShowDashboardEventName);
        return new SingleInstance(mutex, showEvent);
    }

    /// <summary>Aspetta (al massimo <paramref name="limit"/>) che l'istanza già attiva sia uscita.</summary>
    public static void WaitForExit(TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < until)
        {
            try
            {
                if (!Mutex.TryOpenExisting(AppIdentity.SingleInstanceMutexName, out var existing)) return;
                existing.Dispose();
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            Thread.Sleep(250);
        }
    }

    /// <summary>Esegue <paramref name="onShowRequested"/> (su un thread del pool) ogni volta che un'altra istanza lo chiede.</summary>
    public void ListenForShowRequests(Action onShowRequested)
    {
        if (_showEvent is null) return;
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showEvent?.Dispose();
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
