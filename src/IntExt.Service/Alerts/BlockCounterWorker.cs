using IntExt.Core.Alerts;
using IntExt.Core.Ipc;
using IntExt.Service.Monitoring;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Alerts;

/// <summary>
/// Conta i tentativi verso destinazioni bloccate, senza modificare impostazioni di Windows:
///  - eventi "scartato" del motore del firewall (WFP), quando Windows li raccoglie (impostazione predefinita);
///  - in più, connessioni verso un indirizzo bloccato che compaiono comunque nella tabella TCP.
/// I tentativi sono salvati in blocked-attempts.json (al massimo ogni 10 secondi).
/// </summary>
public sealed class BlockCounterWorker(
    AlertStore alerts,
    ConnectionTracker tracker,
    DataPaths paths,
    ILogger<BlockCounterWorker> logger) : BackgroundService
{
    private readonly WfpDropMonitor _wfp = new();
    private JsonFileStore<BlockedAttemptState>? _file;
    private volatile bool _dirty;

    public BlockedAttemptLog Log { get; private set; } = new();

    /// <summary>Null se il conteggio funziona del tutto.</summary>
    public string? Problem => _wfp.Problem is null ? null : L.T("block-counter-worker.partial-count", _wfp.Problem);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        _file = new JsonFileStore<BlockedAttemptState>(Path.Combine(paths.Root, "blocked-attempts.json"), logger);
        Log = new BlockedAttemptLog(_file.Load());
        Log.Changed += () => _dirty = true;
        tracker.ConnectionSeen += OnConnection;
        if (_wfp.Start(OnDrop)) logger.LogInformation("Conteggio dei tentativi bloccati attivo (eventi del firewall)");
        else logger.LogWarning("Eventi del firewall non disponibili: {Problem}", _wfp.Problem);
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken)) Flush();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Flush()
    {
        if (!_dirty) return;
        _dirty = false;
        _file?.Save(Log.State);
    }

    private bool IsBlocked(string address) => alerts.Book.StatusOf(address) == VettedStatus.Blocked;

    private void OnDrop(WfpDrop d)
    {
        var address = AlertBook.NormalizeAddress(d.Remote.ToString());
        if (!IsBlocked(address)) return;
        Log.Record(new BlockedAttemptDto(d.Time, address, d.RemotePort, d.LocalPort, d.Program));
    }

    private void OnConnection(ConnectionDto c)
    {
        if (c.Protocol != "TCP" || !IsBlocked(c.RemoteAddress)) return;
        Log.Record(new BlockedAttemptDto(DateTimeOffset.Now, c.RemoteAddress, c.RemotePort, c.LocalPort, c.ProcessName));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        tracker.ConnectionSeen -= OnConnection;
        _wfp.Dispose();
        await base.StopAsync(cancellationToken);
        Flush();
    }
}
