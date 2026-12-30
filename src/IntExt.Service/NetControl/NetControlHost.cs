using IntExt.Core.NetControl;
using IntExt.Core.Security;
using IntExt.Service.Monitoring;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.NetControl;

/// <summary>Il Firewall di Windows visto dal modulo Rete avanzata.</summary>
public sealed class WindowsProgramFirewall(FirewallManager firewall) : IProgramFirewall
{
    public void Block(string path, BlockDirection direction) => firewall.BlockProgram(path, direction);
    public void Unblock(string path) => firewall.UnblockProgram(path);
    public BlockDirection Present(string path) => firewall.ProgramRulesPresent(path);
}

/// <summary>
/// Crea il motore della Rete avanzata: stato in %ProgramData%\IntExtMonitor\net-control.json, storico in history.db.
/// Riceve ogni rilettura delle connessioni per contare i byte nuovi.
/// </summary>
public sealed class NetControlHost : IDisposable
{
    private readonly HistoryDatabase? _history;

    public NetControlHost(DataPaths paths, FirewallManager firewall, ConnectionTracker tracker,
        IntExt.Service.Ipc.ActionRecorder actions, ILogger<NetControlHost> logger)
    {
        var store = new JsonFileStore<NetControlState>(Path.Combine(paths.Root, "net-control.json"), logger);
        string? problem = null;
        var dbPath = Path.Combine(paths.Root, "history.db");
        try
        {
            _history = new HistoryDatabase(dbPath);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or DllNotFoundException or TypeInitializationException)
        {
            logger.LogError(ex, "Storico del traffico non disponibile ({Path})", dbPath);
            problem = L.T("net-control-host.history-database-cant-be-opened", ex.Message);
        }
        Engine = new NetControlEngine(new WindowsProgramFirewall(firewall), _history, store.Load(), store.Save,
            TimeZoneInfo.Local, Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.ProcessPath, File.Exists, problem);
        Engine.QuotaChangedProgram = (blocked, path) => actions.RecordAutomatic(ActionOrigin.Quota,
            blocked ? L.T("net-control-host.program-blocked-by-data-limit") : L.T("net-control-host.program-unblocked-new-data-limit-period"), path);
        tracker.Refreshed += Engine.Deltas.Observe;
    }

    public NetControlEngine Engine { get; }

    /// <summary>Storico del traffico su disco (controllo retroattivo dello scudo); null se non disponibile.</summary>
    public HistoryDatabase? History => _history;

    public void Dispose() => _history?.Dispose();
}

/// <summary>Ogni minuto: storico, quote, blocchi scaduti. Alla chiusura del servizio salva il traffico ancora in memoria.</summary>
public sealed class NetControlWorker(NetControlHost host, ILogger<NetControlWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        var failing = false;
        do
        {
            try
            {
                host.Engine.Tick(DateTimeOffset.Now);
                failing = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (!failing) logger.LogError(ex, "Rete avanzata: aggiornamento di storico e quote non riuscito");
                failing = true;
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try { host.Engine.Flush(DateTimeOffset.Now); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException) { logger.LogError(ex, "Storico: salvataggio finale non riuscito"); }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
