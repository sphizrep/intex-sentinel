using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Service.Alerts;
using IntExt.Service.Blacklists;
using IntExt.Service.Monitoring;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Ipc;

/// <summary>
/// Blocca: crea le regole firewall, chiude le connessioni TCP in corso verso l'IP, segna "Bloccata".
/// Consenti: rimuove le regole dell'app per quell'IP (se ci sono), segna "Consentita".
/// </summary>
public class CommandHandler(
    AlertStore alerts,
    FirewallManager firewall,
    IntExt.Windows.Sensors.SensorReader sensors,
    ConnectionTracker tracker,
    BlacklistMatcher matcher,
    ManualBlacklistStore manual,
    BlockCounterWorker counter,
    IntExt.Service.Processes.ProcessMonitor processes,
    IntExt.Service.NetControl.NetControlHost netControl,
    IntExt.Service.Startup.StartupServicesModule startup,
    IntExt.Service.Disks.DisksModule disks,
    IntExt.Service.Resources.ResourceHistoryHost resources,
    IntExt.Service.Disks.DiskActivityMonitor diskActivity,
    ShieldService shield,
    BlacklistWorker blacklists,
    IntExt.Service.Programs.ProgramWatchService programWatch,
    IntExt.Core.Updates.InstallerStager stager,
    ILogger<CommandHandler> logger)
{
    /// <summary>Quante voci di blacklist si mandano al massimo all'app per una ricerca.</summary>
    public const int BrowseLimit = 2000;

    private static IpcResponse Result(string? error) => error is null ? IpcResponse.Success() : IpcResponse.Failure(error);

    public virtual Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken ct)
    {
        switch (request.Kind)
        {
            case IpcRequestKind.GetBlacklistEntries:
                return Task.FromResult(IpcResponse.Success() with
                {
                    Browse = matcher.Browse(request.Text, BrowseLimit),
                    ManualEntries = manual.List.Entries,
                });

            case IpcRequestKind.AddManualEntry:
            {
                var error = manual.List.Add(request.Address ?? "", request.Text, DateTimeOffset.Now);
                if (error is not null) return Task.FromResult(IpcResponse.Failure(error));
                logger.LogInformation("Aggiunto a mano alla blacklist: {Range}", request.Address);
                return Task.FromResult(IpcResponse.Success() with { ManualEntries = manual.List.Entries });
            }

            case IpcRequestKind.ImportManualEntries:
            {
                var lines = request.Lines ?? [];
                if (lines.Count > ManualBlacklist.MaxEntries * 2)
                    return Task.FromResult(IpcResponse.Failure(L.T("command-handler.file-too-large-entries-at-most", ManualBlacklist.MaxEntries)));
                var result = manual.List.Import(lines, DateTimeOffset.Now);
                logger.LogInformation("Blacklist manuale importata: {Added} aggiunte, {Duplicates} già presenti, {Rejected} scartate",
                    result.Added, result.Duplicates, result.Rejected);
                return Task.FromResult(IpcResponse.Success() with
                {
                    ManualEntries = manual.List.Entries,
                    Import = new ManualImportDto(result.Added, result.Duplicates, result.Rejected, result.Errors),
                });
            }

            case IpcRequestKind.SetListPolicy:
                return Task.FromResult(Result(shield.SetPolicy(request.Text, request.Mode, request.Enabled)));

            case IpcRequestKind.GetProgramWatch:
                return Task.FromResult(IpcResponse.Success() with { ProgramWatch = programWatch.Book.Read(programWatch.Problem) });

            case IpcRequestKind.SetProgramWatch:
                programWatch.SetEnabled(request.Enabled);
                return Task.FromResult(IpcResponse.Success() with { ProgramWatch = programWatch.Book.Read(programWatch.Problem) });

            case IpcRequestKind.DecideProgram:
            {
                // Solo «Va bene»: il blocco passa da BlockProgram (regole del firewall spiegate e confermate nell'app).
                if (request.Decision != IntExt.Core.Programs.ProgramDecision.Known || string.IsNullOrWhiteSpace(request.Text))
                    return Task.FromResult(IpcResponse.Failure(L.T("command-handler.decision-not-valid-program-can-only")));
                programWatch.Book.Decide(request.Text, IntExt.Core.Programs.ProgramDecision.Known, DateTimeOffset.Now);
                logger.LogInformation("Programmi nuovi in rete: «Va bene» per {Path}", request.Text);
                return Task.FromResult(IpcResponse.Success() with { ProgramWatch = programWatch.Book.Read(programWatch.Problem) });
            }

            case IpcRequestKind.UpdateBlacklists:
                logger.LogInformation("Aggiornamento delle blacklist chiesto a mano: {List}", request.Text ?? "tutte");
                return Task.FromResult(Result(blacklists.RequestUpdate(request.Text)));

            case IpcRequestKind.StageUpdate:
                return Task.Run(() =>
                {
                    var (staged, problem) = stager.Stage(request.Text, request.Sha256);
                    logger.LogInformation("Aggiornamento: installer preparato: {Result}", staged ?? problem);
                    return staged is null ? IpcResponse.Failure(problem!) : IpcResponse.Success() with { StagedInstaller = staged };
                }, ct);

            case IpcRequestKind.GetSensors:
                return Task.FromResult(IpcResponse.Success() with { Sensors = sensors.Read() });

            case IpcRequestKind.GetFirewallRules:
                return Task.FromResult(IpcResponse.Success() with { FirewallRules = FirewallManager.ListRules() });

            case IpcRequestKind.GetProcesses:
                return Task.FromResult(IpcResponse.Success() with { Processes = processes.Read() });

            case IpcRequestKind.KillProcess:
            case IpcRequestKind.SetProcessPriority:
            {
                if (request.ProcessId is not { } pid || request.ProcessStart is not { } start)
                    return Task.FromResult(IpcResponse.Failure(L.T("command-handler.no-process-given")));
                var error = request.Kind == IpcRequestKind.KillProcess
                    ? processes.Kill(pid, start, request.Tree)
                    : request.Priority is { } priority
                        ? processes.SetPriority(pid, start, priority)
                        : L.T("command-handler.no-priority-given");
                return Task.FromResult(error is null ? IpcResponse.Success() : IpcResponse.Failure(error));
            }

            case IpcRequestKind.GetStartupEntries:
                return Task.Run(() => IpcResponse.Success() with { Startup = startup.ReadStartup() }, ct);

            case IpcRequestKind.SetStartupEnabled:
                return Task.Run(() => Result(startup.SetStartupEnabled(request.Text, request.Enabled)), ct);

            case IpcRequestKind.GetServices:
                return Task.Run(() => IpcResponse.Success() with { Services = Startup.StartupServicesModule.ReadServices() }, ct);

            case IpcRequestKind.ControlService:
                return request.ServiceAction is { } action
                    ? Task.Run(() => Result(startup.Control(request.Text, action)), ct)
                    : Task.FromResult(IpcResponse.Failure(L.T("command-handler.no-action-given")));

            case IpcRequestKind.SetServiceStartMode:
                return Task.Run(() => Result(startup.SetStartMode(request.Text, request.StartMode)), ct);

            case IpcRequestKind.GetNetControl:
            case IpcRequestKind.BlockProgram:
            case IpcRequestKind.UnblockProgram:
            case IpcRequestKind.SaveQuota:
            case IpcRequestKind.DeleteQuota:
            case IpcRequestKind.GetHistoryReport:
            case IpcRequestKind.SetHistoryRetention:
            case IpcRequestKind.ClearHistory:
                return Task.FromResult(HandleNetControl(request));

            case IpcRequestKind.GetResourceHistory:
            case IpcRequestKind.SetResourceRetention:
            case IpcRequestKind.ClearResourceHistory:
                return Task.Run(() => HandleResources(request), ct);

            case IpcRequestKind.GetDiskActivity:
                return Task.Run(() => IpcResponse.Success() with { DiskActivity = diskActivity.Read(request.Enabled) }, ct);

            case IpcRequestKind.GetWriteSplit:
            case IpcRequestKind.SetWriteSplit:
                return Task.Run(() => HandleWriteSplit(request), ct);

            case IpcRequestKind.GetDisks:
                return Task.Run(() => IpcResponse.Success() with { Disks = disks.ReadDisks() }, ct);

            case IpcRequestKind.StartDiskScan:
                return Task.FromResult(Result(disks.StartScan(request.Text)));

            case IpcRequestKind.GetDiskScan:
                return Task.FromResult(disks.ScanSnapshot(request.Text) is { } scan
                    ? IpcResponse.Success() with { DiskScan = scan }
                    : IpcResponse.Failure(L.T("command-handler.no-space-analysis-started")));

            case IpcRequestKind.CancelDiskScan:
                disks.CancelScan();
                return Task.FromResult(IpcResponse.Success());

            case IpcRequestKind.GetCleanupPreview:
                return Task.Run(() =>
                {
                    var (plan, error) = disks.Preview(request.Categories);
                    return error is null ? IpcResponse.Success() with { CleanupPlan = plan } : IpcResponse.Failure(error);
                }, ct);

            case IpcRequestKind.RunCleanup:
                return Task.Run(() =>
                {
                    var (results, error) = disks.Run(request.Text, request.Categories);
                    return error is null ? IpcResponse.Success() with { CleanupResults = results } : IpcResponse.Failure(error);
                }, ct);

            case IpcRequestKind.RemoveManualEntry:
                manual.List.Remove(request.Address ?? "");
                return Task.FromResult(IpcResponse.Success() with { ManualEntries = manual.List.Entries });
        }


        if (request.Address is null || !IPAddress.TryParse(request.Address, out var ip))
            return Task.FromResult(IpcResponse.Failure(L.T("command-handler.address-missing-or-not-valid")));
        // Le reti locali non si bloccano da qui: si rischierebbe di tagliare fuori router, stampanti o il PC stesso.
        if (!IpClassifier.IsPublic(ip))
            return Task.FromResult(IpcResponse.Failure(L.T("command-handler.is-local-or-reserved-address-it", ip)));

        var address = AlertBook.NormalizeAddress(request.Address);
        switch (request.Kind)
        {
            case IpcRequestKind.GetBlockedAttempts:
                return Task.FromResult(IpcResponse.Success() with { Attempts = counter.Log.For(address) });

            case IpcRequestKind.Block:
                firewall.Block(address);
                var closed = FirewallManager.ResetTcpConnections(tracker.Current
                    .Where(c => c.Protocol == "TCP" && AlertBook.NormalizeAddress(c.RemoteAddress) == address)
                    .Select(c => (new IPEndPoint(IPAddress.Parse(c.LocalAddress), c.LocalPort),
                                  new IPEndPoint(IPAddress.Parse(c.RemoteAddress), c.RemotePort))));
                alerts.Book.Decide(address, VettedStatus.Blocked, DateTimeOffset.Now);
                logger.LogInformation("Bloccato {Address}: regole firewall create, {Closed} connessioni chiuse", address, closed);
                return Task.FromResult(IpcResponse.Success());

            case IpcRequestKind.Allow:
                firewall.Unblock(address);
                alerts.Book.Decide(address, VettedStatus.Allowed, DateTimeOffset.Now);
                logger.LogInformation("Consentito {Address}: regole firewall dell'app rimosse", address);
                return Task.FromResult(IpcResponse.Success());

            default:
                return Task.FromResult(IpcResponse.Failure(L.T("command-handler.unknown-command", request.Kind)));
        }
    }

    /// <summary>Rete avanzata: programmi bloccati, quote, storico.</summary>
    /// <summary>Storico di sistema e delle app (resource-history.db).</summary>
    private IpcResponse HandleResources(IpcRequest request)
    {
        if (resources.Database is not { } db)
            return IpcResponse.Failure(resources.Problem ?? L.T("command-handler.system-history-not-available"));
        var now = DateTimeOffset.Now;
        try
        {
            switch (request.Kind)
            {
                case IpcRequestKind.SetResourceRetention:
                    db.RetentionDays = request.Days ?? IntExt.Core.Resources.ResourceHistoryDatabase.DefaultRetentionDays;
                    db.Maintain(now);
                    logger.LogInformation("Storico di sistema: conservazione {Days} giorni", db.RetentionDays);
                    break;
                case IpcRequestKind.ClearResourceHistory:
                    db.Clear(now);
                    logger.LogInformation("Storico di sistema cancellato su richiesta");
                    break;
            }
            var to = request.To ?? now;
            var from = request.From ?? to.AddDays(-1);
            if (to <= from || to - from > TimeSpan.FromDays(100))
                return IpcResponse.Failure(L.T("command-handler.history-period-not-valid"));
            var bucket = Math.Clamp(request.BucketSeconds ?? 300, 60, 86_400);
            // Al massimo 2000 punti per grafico.
            bucket = Math.Max(bucket, (int)Math.Ceiling((to - from).TotalSeconds / 2000));
            return IpcResponse.Success() with { ResourceHistory = db.Report(from, to, bucket, request.Text, now) with { WriteSplit = WriteSplitStatus() } };
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            logger.LogError(ex, "Storico di sistema: richiesta {Kind} non riuscita", request.Kind);
            return IpcResponse.Failure(L.T("command-handler.system-history-cant-be-read", ex.Message));
        }
    }

    private IntExt.Core.Resources.WriteSplitStatusDto WriteSplitStatus() =>
        new(diskActivity.Continuous, diskActivity.Continuous && diskActivity.WriteSplitProblem is null, diskActivity.WriteSplitProblem);

    /// <summary>Storico delle scritture temporanee e permanenti: stato, accensione e spegnimento (salvati nel database dello storico).</summary>
    private IpcResponse HandleWriteSplit(IpcRequest request)
    {
        if (request.Kind == IpcRequestKind.SetWriteSplit)
        {
            if (resources.Database is not { } db)
                return IpcResponse.Failure(resources.Problem ?? L.T("command-handler.system-history-not-available"));
            try
            {
                db.WriteSplitEnabled = request.Enabled;
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                return IpcResponse.Failure(L.T("command-handler.setting-not-saved", ex.Message));
            }
            diskActivity.SetContinuous(request.Enabled);
        }
        return IpcResponse.Success() with { WriteSplit = WriteSplitStatus() };
    }

    private IpcResponse HandleNetControl(IpcRequest request)
    {
        var engine = netControl.Engine;
        var now = DateTimeOffset.Now;
        try
        {
            switch (request.Kind)
            {
                case IpcRequestKind.GetNetControl:
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };

                case IpcRequestKind.BlockProgram:
                {
                    var error = engine.BlockProgram(request.Text, request.Direction ?? IntExt.Core.NetControl.BlockDirection.Outbound, now);
                    if (error is not null) return IpcResponse.Failure(error);
                    // Le regole fermano le nuove connessioni: quelle TCP già aperte del programma si chiudono subito.
                    var path = IntExt.Core.NetControl.ProgramRules.Normalize(request.Text!);
                    var closed = FirewallManager.ResetTcpConnections(tracker.Current
                        .Where(c => c.Protocol == "TCP" && string.Equals(c.ProcessPath, path, StringComparison.OrdinalIgnoreCase)
                                    && IPAddress.TryParse(c.LocalAddress, out _) && IPAddress.TryParse(c.RemoteAddress, out _))
                        .Select(c => (new IPEndPoint(IPAddress.Parse(c.LocalAddress), c.LocalPort),
                                      new IPEndPoint(IPAddress.Parse(c.RemoteAddress), c.RemotePort))));
                    logger.LogInformation("Bloccato il programma {Path} ({Direction}): {Closed} connessioni chiuse", path, request.Direction, closed);
                    programWatch.Book.Decide(path, IntExt.Core.Programs.ProgramDecision.Blocked, now);
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };
                }

                case IpcRequestKind.UnblockProgram:
                    engine.UnblockProgram(request.Text);
                    if (!string.IsNullOrWhiteSpace(request.Text)) programWatch.Book.OnUnblocked(request.Text, now);
                    logger.LogInformation("Sbloccato il programma {Path}", request.Text);
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };

                case IpcRequestKind.SaveQuota:
                {
                    var error = engine.SaveQuota(request.Quota, now);
                    return error is null ? IpcResponse.Success() with { NetControl = engine.Read(now) } : IpcResponse.Failure(error);
                }

                case IpcRequestKind.DeleteQuota:
                    engine.DeleteQuota(request.Text);
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };

                case IpcRequestKind.GetHistoryReport:
                {
                    if (request.From is not { } from || request.To is not { } to || to <= from || to - from > TimeSpan.FromDays(100))
                        return IpcResponse.Failure(L.T("command-handler.report-period-not-valid"));
                    var report = engine.Report(from, to, request.ReportKind ?? IntExt.Core.NetControl.ReportKind.Day, request.Text, request.Pairs);
                    return report is null
                        ? IpcResponse.Failure(engine.HistoryProblem ?? L.T("command-handler.history-not-available"))
                        : IpcResponse.Success() with { HistoryReport = report };
                }

                case IpcRequestKind.SetHistoryRetention:
                    engine.SetRetention(request.Days ?? IntExt.Core.NetControl.HistoryRetention.Default, now);
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };

                case IpcRequestKind.ClearHistory:
                    engine.ClearHistory();
                    logger.LogInformation("Storico del traffico cancellato su richiesta");
                    return IpcResponse.Success() with { NetControl = engine.Read(now) };
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException
                                       or Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException)
        {
            logger.LogError(ex, "Rete avanzata: comando {Kind} non riuscito", request.Kind);
            return IpcResponse.Failure(L.T("command-handler.that-didnt-work", ex.Message));
        }
        return IpcResponse.Failure(L.T("command-handler.unknown-command", request.Kind));
    }
}
