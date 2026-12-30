using IntExt.Core.Disks;
using IntExt.Windows.Etw;
using IntExt.Windows.Processes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Disks;

/// <summary>
/// App che leggono e scrivono su ogni disco, per la scheda Dischi · Salute, e scritture temporanee/permanenti per lo storico.
/// Per la scheda l'ascolto ETW parte alla prima richiesta dell'app e si ferma quando l'app lo chiede (scheda chiusa) o se non
/// arrivano richieste per <see cref="IdleTimeout"/> (app chiusa o bloccata). Con lo storico delle scritture acceso
/// (<see cref="SetContinuous"/>, scelta dell'utente) resta acceso sempre, ma in modo leggero (solo eventi del disco) quando la
/// scheda è chiusa. Alla partenza e alla chiusura del servizio si chiude anche una sessione rimasta aperta.
/// </summary>
public sealed class DiskActivityMonitor(ILogger<DiskActivityMonitor> logger) : BackgroundService
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

    private readonly Lock _lock = new();
    private readonly DiskActivityListener _listener = new();
    private readonly ProcessSampler _processes = new();
    private readonly Dictionary<int, (string Name, string? Path)> _names = new();
    private DateTimeOffset _since;
    private DateTimeOffset _lastRequest;
    private bool _health;      // scheda Salute aperta (richieste recenti)
    private bool _continuous;  // storico delle scritture acceso
    private string? _continuousProblem;

    /// <summary>Storico delle scritture acceso dall'utente (anche se la sessione non è partita: vedi <see cref="WriteSplitProblem"/>).</summary>
    public bool Continuous { get { lock (_lock) return _continuous; } }

    /// <summary>Perché l'ascolto per lo storico delle scritture non gira (null se gira o se è spento).</summary>
    public string? WriteSplitProblem
    {
        get
        {
            lock (_lock)
                return !_continuous ? null : _continuousProblem ?? (_listener.Running ? null : _listener.LastError ?? L.T("disk-activity-monitor.disk-watch-stopped"));
        }
    }

    /// <summary>Accende o spegne l'ascolto continuo per lo storico delle scritture temporanee e permanenti.</summary>
    public void SetContinuous(bool on)
    {
        lock (_lock)
        {
            if (_continuous == on) return;
            _continuous = on;
            _listener.WriteSplit.Take(); // si riparte da zero: niente byte di prima dell'accensione
            logger.LogInformation("Storico delle scritture temporanee e permanenti: {State}", on ? "acceso" : "spento");
            Apply(on ? "storico delle scritture acceso" : "storico delle scritture spento");
        }
    }

    /// <summary>
    /// Byte scritti dall'ultima chiamata, per tipo. Null se lo storico delle scritture è spento o l'ascolto non gira
    /// (quel minuto resta senza distinzione invece di avere zeri falsi).
    /// </summary>
    public WriteSplitBytes? TakeWriteSplit()
    {
        lock (_lock)
        {
            var bytes = _listener.WriteSplit.Take();
            return _continuous && _listener.Running ? bytes : null;
        }
    }

    /// <summary>
    /// Porta la sessione al modo che serve: con attribuzione alle app se la scheda Salute è aperta, leggera se serve solo allo
    /// storico, spenta se non serve. Cambiare modo riavvia la sessione (pochi millisecondi). Da chiamare con il lucchetto.
    /// </summary>
    private void Apply(string reason)
    {
        var wantPerApp = _health;
        var want = _health || _continuous;
        if (_listener.Running && (!want || _listener.PerApp != wantPerApp))
        {
            _listener.Stop();
            logger.LogInformation("Ascolto ETW dei dischi fermato ({Reason})", reason);
        }
        if (!want || _listener.Running) return;
        try
        {
            _listener.Stop(); // una sessione caduta per errore va chiusa prima di riaprirla
            if (wantPerApp) _names.Clear();
            _listener.Start(perApp: wantPerApp);
            if (wantPerApp) _since = DateTimeOffset.Now;
            _continuousProblem = null;
            logger.LogInformation("Ascolto ETW dei dischi avviato ({Mode}; {Reason})",
                wantPerApp ? "app per disco" : "solo scritture temporanee e permanenti", reason);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _listener.Stop();
            var problem = L.T("disk-activity-monitor.disk-watch-couldnt-start", ex.Message);
            // Con lo storico acceso si riprova ogni 15 secondi: nel registro lo stesso errore una volta sola.
            if (problem != _continuousProblem) logger.LogWarning(ex, "Ascolto ETW dei dischi non avviabile");
            _continuousProblem = problem;
            throw;
        }
    }

    /// <summary>Con <paramref name="enable"/> avvia (o tiene acceso) l'ascolto e dà i totali; senza, lo ferma.</summary>
    public DiskActivityDto Read(bool enable)
    {
        var now = DateTimeOffset.Now;
        lock (_lock)
        {
            if (!enable)
            {
                _health = false;
                TryApply("scheda Salute chiusa");
                return new DiskActivityDto(false, null, now, now, []);
            }
            _lastRequest = now;
            _health = true;
            try
            {
                Apply("scheda Salute aperta");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                return new DiskActivityDto(false, L.T("disk-activity-monitor.disk-watch-couldnt-start-2", ex.Message), now, now, []);
            }
            RefreshNames();
            var disks = DiskActivityCounters.Group(_listener.Counters.Snapshot(),
                pid => _names.TryGetValue(pid, out var n) ? n : null);
            return new DiskActivityDto(_listener.Running, _listener.LastError, _since, now, disks)
            {
                DiskEvents = _listener.Counters.DiskEvents,
                ViaFile = _listener.Counters.ViaFile,
            };
        }
    }

    /// <summary>Nomi dei processi visti: restano anche quando il processo termina, finché l'ascolto è attivo.</summary>
    private void RefreshNames()
    {
        try
        {
            var samples = _processes.Read();
            _processes.Prune(samples);
            foreach (var s in samples)
            {
                if (s.ProcessId is 0 or 4) continue;
                _names[s.ProcessId] = (s.Name, _processes.Details(s).Path);
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            logger.LogDebug(ex, "Elenco dei processi non leggibile");
        }
    }

    /// <summary><see cref="Apply"/> senza eccezioni (il motivo resta in <see cref="WriteSplitProblem"/>).</summary>
    private void TryApply(string reason)
    {
        try { Apply(reason); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    private void Stop(string reason)
    {
        _health = false;
        if (!_listener.Running) return;
        _listener.Stop();
        logger.LogInformation("Ascolto ETW dei dischi fermato ({Reason})", reason);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Una sessione rimasta da un arresto improvviso (se nel frattempo lo storico non ne ha già aperta una nuova).
        lock (_lock)
            if (!_listener.Running) DiskActivityListener.StopLeftover();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                lock (_lock)
                {
                    if (_health && DateTimeOffset.Now - _lastRequest > IdleTimeout)
                    {
                        _health = false;
                        TryApply("nessuna richiesta dalla scheda Salute");
                    }
                    // Storico acceso ma sessione caduta (errore o avvio fallito): si riprova ogni 15 secondi.
                    else if (_continuous && !_listener.Running) TryApply("ripresa dello storico delle scritture");
                }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        lock (_lock) Stop("servizio in chiusura");
    }

    public override void Dispose()
    {
        _listener.Dispose();
        base.Dispose();
    }
}
