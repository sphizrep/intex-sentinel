using IntExt.Core.Disks;
using IntExt.Windows.Disks;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Disks;

/// <summary>
/// Pagina Sistema · Dischi, parte che gira nel servizio (amministratore): dati SMART, analisi dello spazio (sola lettura,
/// può contare anche le cartelle di sistema) e pulizia delle sole categorie di sistema del catalogo
/// (CleanupCatalog, Runner = Service). L'app non può indicare percorsi: solo un volume da analizzare tra quelli
/// locali e identificativi di categoria.
/// </summary>
public sealed class DisksModule(ILogger<DisksModule> logger)
{
    private static readonly TimeSpan DisksCache = TimeSpan.FromSeconds(20);

    private readonly Lock _lock = new();
    private readonly CleanupSession _cleanup = new();
    private DisksDto? _disks;
    private string _connected = "";
    private DiskScanner? _scan;
    private CancellationTokenSource? _scanCancel;
    private bool _cleaning;

    public DisksDto ReadDisks()
    {
        // Una chiavetta appena collegata o tolta si vede subito: la lettura di prima vale solo se i dischi sono gli stessi.
        var connected = DiskReader.Connected();
        lock (_lock)
        {
            if (_disks is { } cached && connected == _connected && DateTimeOffset.Now - cached.Time < DisksCache) return cached;
        }
        var fresh = DiskReader.Read();
        lock (_lock) (_disks, _connected) = (fresh, connected);
        return fresh;
    }

    // ---------------- Analisi dello spazio ----------------

    public string? StartScan(string? root)
    {
        if (string.IsNullOrEmpty(root) || !DiskReader.IsLocalVolumeRoot(root)) return L.T("disks-module.invalid-drive-only-local-volumes-can");
        lock (_lock)
        {
            if (_scan is { State: DiskScanState.Running } running) return L.T("disks-module.is-already-being-analysed", running.Root);
            _scanCancel?.Dispose();
            _scanCancel = new CancellationTokenSource();
            var scanner = new DiskScanner(root, DateTimeOffset.Now);
            _scan = scanner;
            var token = _scanCancel.Token;
            var thread = new Thread(() =>
            {
                // Modalità in background di Windows (I/O a priorità molto bassa) e pause regolari: le letture dell'analisi
                // passano dopo quelle degli altri programmi e il disco non resta occupato al 100% (su un SSD quasi pieno
                // l'analisi senza freni bloccava il PC).
                var background = BackgroundMode.Enter();
                var pacer = new ScanPacer();
                try
                {
                    scanner.Run(new ManagedDirectoryLister(), token, pacer: pacer);
                }
                finally
                {
                    if (background) BackgroundMode.Leave();
                }
                var s = scanner.Snapshot(null);
                logger.LogInformation("Analisi dello spazio di {Root}: {State}, {Files} file in {Folders} cartelle, {Bytes} byte, {Inaccessible} cartelle non leggibili, {Pauses} pause, modalità in background {Background}{Error}",
                    root, s.State, s.Files, s.Folders, s.Bytes, s.Inaccessible, pacer.Pauses, background ? "sì" : "no",
                    s.Error is null ? "" : " — errore: " + s.Error);
            })
            {
                IsBackground = true,
                Priority = ThreadPriority.Lowest, // non deve rallentare il PC
                Name = "Analisi spazio " + root,
            };
            thread.Start();
        }
        logger.LogInformation("Analisi dello spazio di {Root} avviata su richiesta dell'utente", root);
        return null;
    }

    public DiskScanDto? ScanSnapshot(string? path)
    {
        lock (_lock) return _scan?.Snapshot(path);
    }

    public void CancelScan()
    {
        lock (_lock) _scanCancel?.Cancel();
    }

    // ---------------- Pulizia ----------------

    private static CleanupPaths SystemPaths() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        UserTemp: null, LocalAppData: null);

    /// <summary>Anteprima delle categorie di sistema richieste. Non cancella nulla.</summary>
    public (CleanupPlanDto? Plan, string? Error) Preview(IReadOnlyList<string>? ids)
    {
        var categories = (ids ?? []).Select(CleanupCatalog.Find).OfType<CleanupCategory>()
            .Where(c => c.Runner == CleanupRunner.Service).Distinct().ToList();
        if (categories.Count == 0) return (null, L.T("disks-module.no-system-category-chosen"));
        var paths = SystemPaths();
        var lister = new ManagedDirectoryLister();
        var plans = categories.Select(c => CleanupPlanner.Plan(c, CleanupCatalog.Roots(c, paths), lister, DateTime.UtcNow, ct: CancellationToken.None)).ToList();
        return (_cleanup.Store(plans, DateTimeOffset.Now), null);
    }

    /// <summary>Cancella i file dell'anteprima PlanId per le categorie confermate.</summary>
    public (IReadOnlyList<CleanupResultDto> Results, string? Error) Run(string? planId, IReadOnlyList<string>? ids)
    {
        lock (_lock)
        {
            if (_cleaning) return ([], L.T("disks-module.clean-up-is-already-in-progress"));
            _cleaning = true;
        }
        try
        {
            var (plans, error) = _cleanup.Take(planId, ids ?? [], DateTimeOffset.Now);
            if (error is not null) return ([], error);
            var remover = new SafeFileRemover();
            var results = new List<CleanupResultDto>();
            foreach (var plan in plans)
            {
                // Le categorie arrivano solo dal catalogo, ma si ricontrolla che siano di sistema e con cartelle valide.
                if (plan.Category.Runner != CleanupRunner.Service) continue;
                var result = CleanupPlanner.Execute(plan, remover, CancellationToken.None);
                logger.LogInformation("Pulizia \"{Category}\" su richiesta dell'utente: {Deleted} file eliminati ({Bytes} byte), {InUse} in uso, {Changed} cambiati, {Failed} non riusciti, {Folders} cartelle vuote tolte",
                    plan.Category.Name, result.Deleted, result.DeletedBytes, result.InUse, result.Changed, result.Failed, result.FoldersRemoved);
                results.Add(result);
            }
            return (results, null);
        }
        finally
        {
            lock (_lock) _cleaning = false;
        }
    }
}
