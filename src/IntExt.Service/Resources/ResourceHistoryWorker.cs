using IntExt.Core.Processes;
using IntExt.Core.Resources;
using IntExt.Service.Monitoring;
using IntExt.Windows.Processes;
using IntExt.Windows.SystemMetrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Resources;

/// <summary>
/// Apre lo storico di sistema e delle app: %ProgramData%\IntExtMonitor\resource-history.db.
/// Se il database non si apre lo storico resta spento (Problem dice perché), il resto del servizio continua.
/// </summary>
public sealed class ResourceHistoryHost : IDisposable
{
    public ResourceHistoryHost(DataPaths paths, ILogger<ResourceHistoryHost> logger)
    {
        var path = Path.Combine(paths.Root, "resource-history.db");
        try
        {
            Database = new ResourceHistoryDatabase(path);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or DllNotFoundException or TypeInitializationException)
        {
            logger.LogError(ex, "Storico di sistema non disponibile ({Path})", path);
            Problem = L.T("resource-history-worker.history-database-cant-be-opened", ex.Message);
        }
    }

    public ResourceHistoryDatabase? Database { get; }
    public string? Problem { get; }

    public void Dispose() => Database?.Dispose();
}

/// <summary>
/// Registra lo storico anche con l'app chiusa: contatori di sistema ogni 5 secondi (media e picco di ogni minuto),
/// processi una volta al minuto (consumo medio del minuto, dai contatori cumulativi di Windows), solo le app più pesanti.
/// I minuti restano in memoria e vanno su disco insieme ogni 5 minuti; una volta all'ora i minuti più vecchi
/// di una settimana diventano ore e si cancella quello che supera la conservazione.
/// </summary>
public sealed class ResourceHistoryWorker(ResourceHistoryHost host, ConnectionTracker tracker, IntExt.Windows.Sensors.SensorReader sensors,
    IntExt.Service.Disks.DiskActivityMonitor diskActivity, ILogger<ResourceHistoryWorker> logger) : BackgroundService
{
    /// <summary>"Consumo stimato" ogni 2 campioni (10 s): legge solo processore, schede video e alimentatore.</summary>
    private const int PowerEvery = 2;
    private int _tick;
    private bool _noPower;
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(5);
    private ResourceRecorder? _recorder;
    private readonly ProcessSampler _processes = new();
    private readonly ProcessRates _rates = new();
    private bool _ratesPrimed;
    private IntExt.Windows.SystemMetrics.GpuSampler? _gpu;
    private bool _noGpu;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (host.Database is not { } db) return;
        _recorder = new ResourceRecorder(db);
        // Storico delle scritture temporanee e permanenti: la scelta dell'utente è salvata nel database e vale anche con l'app chiusa.
        try
        {
            if (db.WriteSplitEnabled) diskActivity.SetContinuous(true);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            logger.LogError(ex, "Storico delle scritture: impostazione non leggibile");
        }
        SystemSampler sampler;
        try
        {
            sampler = new SystemSampler();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Storico di sistema: contatori non disponibili");
            return;
        }

        using (sampler)
        {
            ReadProcesses(); // prima lettura: serve da riferimento per il consumo del primo minuto
            using var timer = new PeriodicTimer(SampleInterval);
            var failing = false;
            while (await WaitAsync(timer, stoppingToken))
            {
                try
                {
                    var now = DateTimeOffset.Now;
                    var s = sampler.Sample();
                    var memory = s.MemoryTotalBytes == 0 ? 0 : 100.0 * s.MemoryUsedBytes / s.MemoryTotalBytes;
                    if (_recorder.AddSystem(now, s.CpuPercent, memory, s.DiskActivePercent,
                            s.DiskReadBytesPerSec, s.DiskWriteBytesPerSec, s.NetSentBytesPerSec, s.NetReceivedBytesPerSec))
                    {
                        // Si è chiuso un minuto: il consumo delle app dall'ultima lettura (≈ 60 s) appartiene a quel minuto.
                        var minute = SystemMinuteAccumulator.MinuteOf(now) - 60;
                        var apps = ReadProcesses();
                        if (apps is not null) _recorder.AddApps(minute, apps);
                        // Solo con lo storico delle scritture acceso e l'ascolto attivo; altrimenti il minuto resta senza distinzione.
                        if (diskActivity.TakeWriteSplit() is { } writes) _recorder.AddWriteSplit(minute, writes);
                    }
                    // Se il PC non espone alcun sensore di potenza si riprova solo ogni 5 minuti.
                    if (_tick++ % (_noPower ? 60 : PowerEvery) == 0)
                    {
                        var watts = sensors.ReadPowerWatts();
                        _noPower = watts is null;
                        if (watts is { } w) _recorder.AddPower(now, w);
                    }
                    if (ReadGpu() is { } gpu) _recorder.AddGpu(now, gpu);
                    _recorder.FlushIfDue(now);
                    _recorder.MaintainIfDue(now);
                    failing = false;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (!failing) logger.LogError(ex, "Storico di sistema: registrazione non riuscita");
                    failing = true;
                }
            }
        }
    }

    /// <summary>
    /// Utilizzo della GPU più usata (esclusa l'NPU), come in Gestione attività. Se Windows non espone i contatori
    /// delle schede video si smette di provare: nessun dato, nessun errore ripetuto.
    /// </summary>
    private double? ReadGpu()
    {
        if (_noGpu) return null;
        try
        {
            _gpu ??= new IntExt.Windows.SystemMetrics.GpuSampler();
            var gpus = _gpu.Sample().Adapters.Where(a => a.Kind == IntExt.Core.Hardware.GpuKind.Gpu).ToList();
            return gpus.Count == 0 ? null : gpus.Max(a => a.Utilization);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Storico di sistema: GPU non leggibile, non verrà registrata");
            _noGpu = true;
            _gpu?.Dispose();
            _gpu = null;
            return null;
        }
    }

    /// <summary>Consumo medio per app dall'ultima lettura (null alla prima: manca il riferimento).</summary>
    private IReadOnlyList<AppMinuteUsage>? ReadProcesses()
    {
        var samples = _processes.Read();
        _processes.Prune(samples);
        var connections = tracker.Current
            .Where(c => c.RemoteAddress != "*")
            .Select(c => new ProcessConnectionBytes(
                $"{c.Protocol}|{c.LocalAddress}|{c.LocalPort}|{c.RemoteAddress}|{c.RemotePort}|{c.ProcessId}",
                c.ProcessId, c.BytesSent, c.BytesReceived))
            .ToList();
        var list = _rates.Compute(samples, connections, DateTimeOffset.Now, Environment.ProcessorCount, _processes.Details, (_, _) => null);
        if (!_ratesPrimed)
        {
            _ratesPrimed = true;
            return null;
        }
        return TopApps.Group(list);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try { _recorder?.FlushIfDue(DateTimeOffset.Now, force: true); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { logger.LogError(ex, "Storico di sistema: salvataggio finale non riuscito"); }
        _gpu?.Dispose();
        _gpu = null;
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
