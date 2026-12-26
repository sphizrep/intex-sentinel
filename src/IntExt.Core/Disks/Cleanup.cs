namespace IntExt.Core.Disks;

/// <summary>Chi esegue la pulizia di una categoria: l'app come utente normale, il servizio (amministratore) o la Shell (Cestino).</summary>
public enum CleanupRunner { App, Service, RecycleBin }

/// <summary>Una categoria di pulizia. È l'unico elenco di ciò che l'app può cancellare: niente percorsi arbitrari.</summary>
public sealed record CleanupCategory(string Id, string Name, string Description, CleanupRunner Runner, bool OnlyOldFiles);

/// <summary>Cartelle di sistema e dell'utente da cui si ricavano le cartelle delle categorie.</summary>
public sealed record CleanupPaths(string? WindowsDir, string? ProgramData, string? UserTemp, string? LocalAppData);

public static class CleanupCatalog
{
    /// <summary>Si cancellano solo file più vecchi di così (nelle categorie con OnlyOldFiles), per non disturbare installazioni in corso.</summary>
    public static readonly TimeSpan MinimumAge = TimeSpan.FromHours(24);

    public static readonly IReadOnlyList<CleanupCategory> All =
    [
        new("user-temp", "File temporanei dell'utente",
            "Cartella Temp del tuo utente (%TEMP%): file lasciati da installazioni e programmi. Solo file più vecchi di 24 ore.",
            CleanupRunner.App, OnlyOldFiles: true),
        new("crash-dumps", "Dump di arresto dei programmi",
            "Copie della memoria salvate quando un programma si blocca (%LOCALAPPDATA%\\CrashDumps). Servono solo per analizzare il blocco.",
            CleanupRunner.App, OnlyOldFiles: false),
        new("recycle-bin", "Cestino",
            "Svuota il Cestino del tuo utente su tutte le unità. I file nel Cestino non si possono più recuperare.",
            CleanupRunner.RecycleBin, OnlyOldFiles: false),
        new("windows-temp", "File temporanei di Windows",
            "C:\\Windows\\Temp: file temporanei di servizi e installazioni di sistema. Solo file più vecchi di 24 ore. Serve l'amministratore.",
            CleanupRunner.Service, OnlyOldFiles: true),
        new("update-cache", "Download di Windows Update",
            "C:\\Windows\\SoftwareDistribution\\Download: pacchetti di aggiornamento già scaricati. Se servono ancora, Windows li riscarica. " +
            "Solo file più vecchi di 24 ore. Serve l'amministratore.",
            CleanupRunner.Service, OnlyOldFiles: true),
        new("delivery-optimization", "Cache di Ottimizzazione recapito",
            "File di aggiornamento tenuti per condividerli con altri PC. Windows li ricrea se servono. Solo file più vecchi di 24 ore. Serve l'amministratore.",
            CleanupRunner.Service, OnlyOldFiles: true),
        new("error-reports", "Rapporti errori di Windows",
            "C:\\ProgramData\\Microsoft\\Windows\\WER: rapporti di errore archiviati e in coda. Solo file più vecchi di 24 ore. Serve l'amministratore.",
            CleanupRunner.Service, OnlyOldFiles: true),
    ];

    public static CleanupCategory? Find(string? id) => All.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Cartelle da pulire per la categoria. Vuoto se la categoria non ha cartelle (Cestino) o i percorsi non sono noti.</summary>
    public static IReadOnlyList<string> Roots(CleanupCategory category, CleanupPaths paths)
    {
        string[] roots = category.Id switch
        {
            "user-temp" => paths.UserTemp is { } t ? [t] : [],
            "crash-dumps" => paths.LocalAppData is { } l ? [Path.Combine(l, "CrashDumps")] : [],
            "windows-temp" => paths.WindowsDir is { } w ? [Path.Combine(w, "Temp")] : [],
            "update-cache" => paths.WindowsDir is { } w ? [Path.Combine(w, "SoftwareDistribution", "Download")] : [],
            "delivery-optimization" => paths.WindowsDir is { } w
                ? [Path.Combine(w, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")]
                : [],
            "error-reports" => paths.ProgramData is { } p
                ? [Path.Combine(p, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(p, "Microsoft", "Windows", "WER", "ReportQueue")]
                : [],
            _ => [],
        };
        return roots.Where(r => IsSafeRoot(r, paths)).Select(r => Path.TrimEndingDirectorySeparator(Path.GetFullPath(r))).ToList();
    }

    /// <summary>
    /// Ultima difesa contro una variabile TEMP sbagliata: mai la radice di un'unità, la cartella di Windows,
    /// System32, Program Files, ProgramData o la cartella dell'utente intera.
    /// </summary>
    public static bool IsSafeRoot(string root, CleanupPaths paths)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var pathRoot = Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? "");
        if (string.Equals(full, pathRoot, StringComparison.OrdinalIgnoreCase) || full.Length <= 3) return false;
        // Almeno due livelli sotto la radice (es. C:\Windows\Temp, non C:\Windows).
        var depth = full[pathRoot.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Length;
        if (depth < 2) return false;

        var forbidden = new List<string?>
        {
            paths.WindowsDir, paths.ProgramData, paths.LocalAppData,
            paths.WindowsDir is { } w ? Path.Combine(w, "System32") : null,
            paths.WindowsDir is { } w2 ? Path.Combine(w2, "SysWOW64") : null,
            paths.LocalAppData is { } l ? Path.GetDirectoryName(l) : null,                       // AppData
            paths.LocalAppData is { } l2 ? Path.GetDirectoryName(Path.GetDirectoryName(l2)) : null, // profilo utente
        };
        return !forbidden.Any(f => f is not null &&
            string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)), full, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Un file previsto nella pulizia, con dimensione e data viste nell'anteprima.</summary>
public sealed record PlannedFile(string RelativePath, long Size, DateTime LastWriteUtc);

/// <summary>Quello che si cancellerà in una cartella: file e sottocartelle (dalla più profonda) da togliere se restano vuote.</summary>
public sealed record RootPlan(string Root, IReadOnlyList<PlannedFile> Files, IReadOnlyList<string> Directories)
{
    public long Bytes => Files.Sum(f => f.Size);
}

public sealed record CategoryPlan(CleanupCategory Category, IReadOnlyList<RootPlan> Roots)
{
    public long SkippedRecentFiles { get; init; }
    public long SkippedRecentBytes { get; init; }
    public long LinksSkipped { get; init; }
    public long Inaccessible { get; init; }
    public bool Truncated { get; init; }
    public long Files => Roots.Sum(r => (long)r.Files.Count);
    public long Bytes => Roots.Sum(r => r.Bytes);
}

/// <summary>Anteprima di una categoria, per la conferma. Largest: i file più grandi (percorso completo).</summary>
public sealed record CleanupPreviewDto(
    string CategoryId,
    string Name,
    string Description,
    CleanupRunner Runner,
    long Files,
    long Bytes,
    long SkippedRecentFiles,
    long SkippedRecentBytes,
    long LinksSkipped,
    long Inaccessible,
    IReadOnlyList<LargeFileDto> Largest,
    IReadOnlyList<string> Roots)
{
    public string? Problem { get; init; }
    public bool Truncated { get; init; }

    public static CleanupPreviewDto From(CategoryPlan plan, int largest = 30) => new(
        plan.Category.Id, plan.Category.Name, plan.Category.Description, plan.Category.Runner, plan.Files, plan.Bytes,
        plan.SkippedRecentFiles, plan.SkippedRecentBytes, plan.LinksSkipped, plan.Inaccessible,
        plan.Roots.SelectMany(r => r.Files.Select(f => new LargeFileDto(Path.Combine(r.Root, f.RelativePath), f.Size, f.LastWriteUtc)))
            .OrderByDescending(f => f.Bytes).Take(largest).ToList(),
        plan.Roots.Select(r => r.Root).ToList()) { Truncated = plan.Truncated };
}

/// <summary>Anteprima di più categorie: PlanId va rimandato con RunCleanup (vale qualche minuto).</summary>
public sealed record CleanupPlanDto(string PlanId, DateTimeOffset Created, IReadOnlyList<CleanupPreviewDto> Categories);

public sealed record CleanupResultDto(string CategoryId, string Name, long Deleted, long DeletedBytes, long InUse, long Changed, long Failed, long FoldersRemoved)
{
    public string? Problem { get; init; }
}

public enum RemoveOutcome { Deleted, Missing, Changed, InUse, Link, Failed }

/// <summary>
/// Cancella un file dentro una cartella da pulire. Deve rifiutare ogni collegamento (junction, collegamento simbolico)
/// lungo il percorso e il file stesso se è un collegamento, e non cancellare se dimensione o data non sono quelle dell'anteprima.
/// </summary>
public interface IFileRemover
{
    RemoveOutcome DeleteFile(string root, string relativePath, long expectedSize, DateTime expectedLastWriteUtc);

    /// <summary>Toglie una sottocartella solo se è vuota e non è un collegamento.</summary>
    bool DeleteEmptyDirectory(string root, string relativePath);
}

public static class CleanupPlanner
{
    /// <summary>Oltre questo numero di file l'anteprima si ferma (si può ripetere la pulizia dopo).</summary>
    public const int MaxFilesPerCategory = 200_000;

    /// <summary>Elenca cosa verrebbe cancellato, senza cancellare nulla. Non entra mai nei collegamenti.</summary>
    public static CategoryPlan Plan(CleanupCategory category, IReadOnlyList<string> roots, IDirectoryLister lister, DateTime nowUtc,
        int maxFiles = MaxFilesPerCategory, CancellationToken ct = default)
    {
        var cutoff = nowUtc - CleanupCatalog.MinimumAge;
        long recentFiles = 0, recentBytes = 0, links = 0, inaccessible = 0, total = 0;
        var truncated = false;
        var rootPlans = new List<RootPlan>();

        foreach (var root in roots)
        {
            var files = new List<PlannedFile>();
            var dirs = new List<(string Rel, int Depth)>();
            var stack = new Stack<(string Rel, int Depth)>();
            stack.Push(("", 0));
            while (stack.Count > 0 && !truncated)
            {
                ct.ThrowIfCancellationRequested();
                var (rel, depth) = stack.Pop();
                List<FsEntry> entries;
                try
                {
                    entries = lister.List(rel.Length == 0 ? root : Path.Combine(root, rel)).ToList();
                }
                catch (DirectoryNotFoundException) when (rel.Length == 0)
                {
                    continue; // la cartella della categoria non esiste su questo PC
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    inaccessible++;
                    continue;
                }

                foreach (var e in entries)
                {
                    var childRel = rel.Length == 0 ? e.Name : Path.Combine(rel, e.Name);
                    if (e.IsLink) { links++; continue; }
                    var recent = category.OnlyOldFiles && e.NewestUtc > cutoff;
                    if (e.IsDirectory)
                    {
                        stack.Push((childRel, depth + 1));
                        if (!recent) dirs.Add((childRel, depth + 1));
                        continue;
                    }
                    if (recent)
                    {
                        recentFiles++;
                        recentBytes += e.Size;
                        continue;
                    }
                    if (total >= maxFiles) { truncated = true; break; }
                    files.Add(new PlannedFile(childRel, e.Size, e.LastWriteUtc));
                    total++;
                }
            }
            rootPlans.Add(new RootPlan(root, files, dirs.OrderByDescending(d => d.Depth).Select(d => d.Rel).ToList()));
        }

        return new CategoryPlan(category, rootPlans)
        {
            SkippedRecentFiles = recentFiles,
            SkippedRecentBytes = recentBytes,
            LinksSkipped = links,
            Inaccessible = inaccessible,
            Truncated = truncated,
        };
    }

    /// <summary>Cancella i file dell'anteprima (solo quelli, e solo se non sono cambiati), poi le cartelle rimaste vuote.</summary>
    public static CleanupResultDto Execute(CategoryPlan plan, IFileRemover remover, CancellationToken ct = default)
    {
        long deleted = 0, deletedBytes = 0, inUse = 0, changed = 0, failed = 0, folders = 0;
        foreach (var root in plan.Roots)
        {
            foreach (var file in root.Files)
            {
                ct.ThrowIfCancellationRequested();
                switch (remover.DeleteFile(root.Root, file.RelativePath, file.Size, file.LastWriteUtc))
                {
                    case RemoveOutcome.Deleted: deleted++; deletedBytes += file.Size; break;
                    case RemoveOutcome.Missing: break;
                    case RemoveOutcome.InUse: inUse++; break;
                    case RemoveOutcome.Changed or RemoveOutcome.Link: changed++; break;
                    default: failed++; break;
                }
            }
            foreach (var dir in root.Directories)
            {
                ct.ThrowIfCancellationRequested();
                if (remover.DeleteEmptyDirectory(root.Root, dir)) folders++;
            }
        }
        return new CleanupResultDto(plan.Category.Id, plan.Category.Name, deleted, deletedBytes, inUse, changed, failed, folders);
    }
}

/// <summary>
/// Tiene l'ultima anteprima finché l'utente conferma: la pulizia si fa solo su un'anteprima recente e una volta sola.
/// </summary>
public sealed class CleanupSession
{
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(15);
    private readonly Lock _lock = new();
    private (string Id, DateTimeOffset Created, IReadOnlyList<CategoryPlan> Plans)? _current;

    public CleanupPlanDto Store(IReadOnlyList<CategoryPlan> plans, DateTimeOffset now, IEnumerable<CleanupPreviewDto>? extra = null)
    {
        var id = Guid.NewGuid().ToString("N");
        lock (_lock) _current = (id, now, plans);
        return new CleanupPlanDto(id, now, plans.Select(p => CleanupPreviewDto.From(p)).Concat(extra ?? []).ToList());
    }

    /// <summary>Le categorie confermate dell'anteprima indicata; un messaggio d'errore se l'anteprima non vale più.</summary>
    public (IReadOnlyList<CategoryPlan> Plans, string? Error) Take(string? planId, IReadOnlyCollection<string> categoryIds, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (_current is not { } current || current.Id != planId)
                return ([], "L'anteprima non è più valida: rifai l'anteprima e conferma di nuovo.");
            if (now - current.Created > Validity)
            {
                _current = null;
                return ([], "L'anteprima è scaduta (più di 15 minuti): rifai l'anteprima e conferma di nuovo.");
            }
            _current = null; // ogni anteprima si usa una volta sola
            var chosen = current.Plans.Where(p => categoryIds.Contains(p.Category.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            return chosen.Count == 0 ? ([], "Nessuna categoria scelta.") : (chosen, null);
        }
    }
}

/// <summary>
/// Cancellazione con le API .NET, controllando che nessun elemento del percorso sia un collegamento. Usata nei test e
/// fuori da Windows; su Windows il servizio usa SafeFileRemover, che fa gli stessi controlli senza intervalli di tempo
/// tra controllo e cancellazione.
/// </summary>
public sealed class ManagedFileRemover : IFileRemover
{
    public RemoveOutcome DeleteFile(string root, string relativePath, long expectedSize, DateTime expectedLastWriteUtc)
    {
        try
        {
            if (!Inside(root, relativePath, out var path)) return RemoveOutcome.Link;
            var info = new FileInfo(path);
            if (!info.Exists) return RemoveOutcome.Missing;
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null) return RemoveOutcome.Link;
            if (info.Length != expectedSize || info.LastWriteTimeUtc != expectedLastWriteUtc) return RemoveOutcome.Changed;
            if (info.IsReadOnly) info.IsReadOnly = false;
            info.Delete();
            return RemoveOutcome.Deleted;
        }
        catch (IOException) { return RemoveOutcome.InUse; }
        catch (UnauthorizedAccessException) { return RemoveOutcome.Failed; }
    }

    public bool DeleteEmptyDirectory(string root, string relativePath)
    {
        try
        {
            if (!Inside(root, relativePath, out var path)) return false;
            var info = new DirectoryInfo(path);
            if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.EnumerateFileSystemInfos().Any()) return false;
            info.Delete(recursive: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Il percorso resta dentro root e nessuna cartella intermedia (né root stessa) è un collegamento.</summary>
    private static bool Inside(string root, string relativePath, out string path)
    {
        path = Path.GetFullPath(Path.Combine(root, relativePath));
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (Path.IsPathRooted(relativePath) || !path.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;
        for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Length >= fullRoot.Length; dir = Path.GetDirectoryName(dir))
        {
            var d = new DirectoryInfo(dir);
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint) || d.LinkTarget is not null) return false;
            if (dir.Length == fullRoot.Length) break;
        }
        return true;
    }
}
