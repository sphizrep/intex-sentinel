using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Disks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;

namespace IntExt.Windows.Etw;

/// <summary>
/// Letture e scritture fisiche per disco e per processo, dagli eventi ETW di Windows (nessun driver aggiuntivo):
///  - DiskIO (sessione del kernel): ogni trasferimento sul disco, con numero del disco, byte e thread che l'ha chiesto;
///  - FileIOInit (solo letture e scritture): chi ha usato ogni file, per attribuire le scritture
///    che Windows rimanda dalla cache (partono da un thread di sistema).
///  - DiskFileIO: i nomi dei file (alla creazione o alla prima scrittura su disco), solo per dire se una scrittura è
///    temporanea o permanente (<see cref="WriteSplit"/>): si ricorda il tipo del file, non il nome.
/// Due modi: con <c>perApp</c> (scheda Dischi · Salute aperta) anche FileIOInit per attribuire le scritture alle app;
/// senza (storico delle scritture acceso, scheda chiusa) solo gli eventi del disco, molto meno numerosi.
/// Si avvia solo su richiesta e si ferma con <see cref="Stop"/>: la sessione ETW ha un nome
/// fisso e viene chiusa anche se era rimasta aperta da un'esecuzione interrotta (<see cref="StopLeftover"/>).
/// Richiede privilegi di amministratore: gira nel servizio.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class DiskActivityListener : IDisposable
{
    public const string SessionName = "IntExtMonitor-DiskActivity";

    private readonly Lock _lock = new();
    private readonly Dictionary<int, (int Pid, long Tick)> _threads = new();
    private TraceEventSession? _session;
    private int _generation;
    private volatile string? _lastError;

    public DiskActivityCounters Counters { get; } = new();

    /// <summary>Scritture temporanee e permanenti: restano anche quando la sessione si riavvia per cambiare modo.</summary>
    public WriteSplitCounters WriteSplit { get; } = new();

    public bool Running { get; private set; }

    /// <summary>True se la sessione attiva attribuisce letture e scritture alle app (FileIOInit).</summary>
    public bool PerApp { get; private set; }

    /// <summary>Ultimo errore della sessione (per il messaggio nella scheda).</summary>
    public string? LastError => _lastError;

    /// <summary>Chiude una sessione rimasta aperta (es. dopo un arresto improvviso del servizio).</summary>
    public static void StopLeftover()
    {
        try
        {
            if (TraceEventSession.GetActiveSessionNames().Contains(SessionName))
                TraceEventSession.GetActiveSession(SessionName)?.Stop(noThrow: true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Avvia l'ascolto (se non è già attivo) e azzera i contatori per app. <paramref name="perApp"/> = false: solo eventi del disco
    /// e nomi dei file (per <see cref="WriteSplit"/>), senza attribuzione alle app.
    /// </summary>
    public void Start(bool perApp = true)
    {
        lock (_lock)
        {
            if (_session is not null) return;
            if (!(TraceEventSession.IsElevated() ?? false))
                throw new UnauthorizedAccessException("Le sessioni ETW richiedono privilegi di amministratore.");
            Counters.Reset();
            _threads.Clear();
            _lastError = null;
            // Il costruttore chiude un'eventuale sessione omonima rimasta aperta.
            var session = new TraceEventSession(SessionName) { StopOnDispose = true, BufferSizeMB = 4 };
            _session = session;
            // Sessione del kernel con nome proprio (Windows 8 e successivi): i provider manifest Kernel-Disk/Kernel-File
            // in una sessione normale non portano eventi su tutti i PC (come per la rete).
            var keywords = KernelTraceEventParser.Keywords.DiskIO | KernelTraceEventParser.Keywords.DiskFileIO;
            if (perApp) keywords |= KernelTraceEventParser.Keywords.FileIOInit;
            session.EnableKernelProvider(keywords);
            PerApp = perApp;
            var generation = Interlocked.Increment(ref _generation);
            session.Source.AllEvents += _ => Interlocked.Increment(ref _rawEvents);
            var k = session.Source.Kernel;
            k.DiskIORead += d => OnDisk(d, write: false);
            k.DiskIOWrite += d => OnDisk(d, write: true);
            // L'evento del disco porta l'oggetto file (TraceEvent lo chiama FileKey): si ricordano entrambi gli identificativi.
            k.FileIORead += f => { Counters.RecordFile(f.FileObject, f.ProcessID); Counters.RecordFile(f.FileKey, f.ProcessID); };
            k.FileIOWrite += f => { Counters.RecordFile(f.FileObject, f.ProcessID); Counters.RecordFile(f.FileKey, f.ProcessID); };
            // Nomi dei file: alla creazione, quando Windows nomina un file usato dal disco, all'elenco dei file aperti (rundown).
            // Il campo del file di questi eventi corrisponde a quello degli eventi del disco (TraceEvent li chiama entrambi FileKey).
            k.FileIOName += OnName;
            k.FileIOFileCreate += OnName;
            k.FileIOFileRundown += OnName;
            Running = true;
            var thread = new Thread(() =>
            {
                try { session.Source.Process(); }
                catch (Exception ex) { _lastError = $"{ex.GetType().Name} {ex.Message}"; }
                finally
                {
                    // Una sessione già sostituita (cambio di modo) non deve spegnere quella nuova. Niente lucchetto qui:
                    // Stop lo tiene mentre chiude la sessione.
                    if (Volatile.Read(ref _generation) == generation) Running = false;
                }
            })
            {
                IsBackground = true,
                Name = "ETW dischi",
            };
            thread.Start();
        }
    }

    /// <summary>Ferma l'ascolto e chiude la sessione ETW.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            var session = _session;
            _session = null;
            Interlocked.Increment(ref _generation);
            Running = false;
            session?.Dispose();
        }
    }

    private long _rawEvents;

    /// <summary>Eventi ricevuti dalla sessione, anche non interpretati (diagnostica).</summary>
    public long RawEvents => Interlocked.Read(ref _rawEvents);

    private void OnDisk(DiskIOTraceData d, bool write)
    {
        try
        {
            // TraceEvent mette in ThreadID il thread che ha chiesto il trasferimento (IssuingThreadId), quando c'è.
            var thread = d.ThreadID;
            var pid = thread > 0 ? ProcessOfThread(thread, d.TimeStampRelativeMSec) : -1;
            if (pid < 0) pid = d.ProcessID;
            Counters.RecordDisk(d.DiskNumber, write, d.TransferSize, pid, d.FileKey);
            if (write) WriteSplit.RecordWrite(d.FileKey, d.TransferSize);
        }
        catch (Exception ex)
        {
            // Un evento strano non deve fermare l'ascolto.
            _lastError = L.T("disk-activity-listener.disk-event", ex.GetType().Name, ex.Message);
        }
    }

    private void OnName(FileIONameTraceData f)
    {
        try
        {
            WriteSplit.RecordName(f.FileKey, f.FileName);
        }
        catch (Exception ex)
        {
            _lastError = L.T("disk-activity-listener.file-name-event", ex.GetType().Name, ex.Message);
        }
    }

    /// <summary>Processo di un thread (in cache per 30 secondi: i numeri dei thread si riusano). -1 se il thread non c'è più.</summary>
    private int ProcessOfThread(int thread, double nowMs)
    {
        var tick = (long)nowMs;
        if (_threads.TryGetValue(thread, out var known) && tick - known.Tick < 30_000) return known.Pid;
        if (_threads.Count > 50_000) _threads.Clear();
        var pid = -1;
        var handle = OpenThread(ThreadQueryLimitedInformation, false, (uint)thread);
        if (handle != IntPtr.Zero)
        {
            try
            {
                var p = GetProcessIdOfThread(handle);
                if (p != 0) pid = (int)p;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
        _threads[thread] = (pid, tick);
        return pid;
    }

    private const uint ThreadQueryLimitedInformation = 0x0800;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenThread(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint threadId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint GetProcessIdOfThread(IntPtr thread);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    public void Dispose() => Stop();
}
