namespace IntExt.Core.Disks;

/// <summary>Dove finisce una scrittura sul disco.</summary>
public enum WriteKind
{
    /// <summary>File destinati a sparire o a essere ricreati: cartelle temporanee, cache, file di paging e di ibernazione.</summary>
    Temporary,

    /// <summary>Tutto il resto: documenti, programmi, impostazioni, database, registro di Windows…</summary>
    Permanent,

    /// <summary>File di cui Windows non ha dato il nome (aperti prima dell'ascolto, o dati interni del file system).</summary>
    Unknown,
}

/// <summary>
/// Classifica una scrittura dal percorso del file. Windows non distingue scritture "temporanee" e "permanenti":
/// la distinzione è dell'app e dipende solo da dove finisce il file. I percorsi arrivano da ETW in forma
/// "\Device\HarddiskVolume3\Users\…": si confrontano solo i pezzi del percorso, senza lettera di unità.
/// </summary>
public static class WritePaths
{
    // Pezzi di percorso (minuscolo, con le barre) che indicano una cartella temporanea.
    private static readonly string[] TempFolders =
    [
        @"\temp\", @"\tmp\", @"\_temp\",              // %TEMP%, C:\Windows\Temp, cartelle temp di programmi
        @"\appdata\local\temp\",
        @"\inetcache\", @"\temporary internet files\",
        @"\softwaredistribution\download\",          // download di Windows Update (cancellati dopo l'installazione)
        @"\windows\prefetch\",                        // ricalcolati da Windows a ogni avvio dei programmi
        @"\crashdumps\", @"\windows\minidump\", @"\windows\livekernelreports\",
        @"\$recycle.bin\",
        @"\service worker\cachestorage\", @"\service worker\scriptcache\",
    ];

    // Nomi di file di sistema che Windows riscrive di continuo e che non sopravvivono come dati.
    private static readonly string[] TempFiles = ["pagefile.sys", "swapfile.sys", "hiberfil.sys"];

    private static readonly string[] TempExtensions = [".tmp", ".temp", ".etl", ".dmp"];

    /// <summary>True se il percorso è temporaneo (vedi <see cref="WriteKind.Temporary"/>).</summary>
    public static bool IsTemporary(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var p = path.Replace('/', '\\').ToLowerInvariant();
        foreach (var folder in TempFolders)
            if (p.Contains(folder, StringComparison.Ordinal)) return true;

        var slash = p.LastIndexOf('\\');
        var file = slash >= 0 ? p[(slash + 1)..] : p;
        if (TempFiles.Contains(file)) return true;
        if (file.StartsWith("~$", StringComparison.Ordinal)) return true; // file di appoggio di Office
        foreach (var ext in TempExtensions)
            if (file.EndsWith(ext, StringComparison.Ordinal)) return true;

        // Cache di browser e app: qualunque cartella il cui nome contiene "cache" (Cache, Code Cache, GPUCache, ShaderCache,
        // DXCache, cache2, INetCache, NVIDIA\DXCache, D3DSCache…).
        var dirs = slash >= 0 ? p[..slash] : "";
        foreach (var segment in dirs.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            if (segment.Contains("cache", StringComparison.Ordinal)) return true;
        return false;
    }

    public static WriteKind Classify(string? path) =>
        string.IsNullOrEmpty(path) ? WriteKind.Unknown : IsTemporary(path) ? WriteKind.Temporary : WriteKind.Permanent;
}

/// <summary>Byte scritti sul disco in un intervallo, divisi per tipo.</summary>
public readonly record struct WriteSplitBytes(long Temporary, long Permanent, long Unknown)
{
    public long Total => Temporary + Permanent + Unknown;
}

/// <summary>
/// Somma le scritture fisiche sul disco per tipo (temporanee, permanenti, non classificate). Ricorda solo il tipo di ogni file
/// (non il nome): pochi byte per file, e nessun percorso conservato. Thread-safe.
/// </summary>
public sealed class WriteSplitCounters
{
    /// <summary>Oltre questo numero di file ricordati si ricomincia (memoria limitata).</summary>
    public const int MaxFiles = 300_000;

    private readonly Lock _lock = new();
    private readonly Dictionary<ulong, bool> _temporary = new();
    private long _tmp, _perm, _unknown;

    /// <summary>File ricordati (diagnostica e test).</summary>
    public int KnownFiles { get { lock (_lock) return _temporary.Count; } }

    /// <summary>Windows ha dato il nome di un file (alla creazione, alla prima scrittura o all'elenco dei file aperti).</summary>
    public void RecordName(ulong fileKey, string? path)
    {
        if (fileKey == 0 || string.IsNullOrEmpty(path)) return;
        var temporary = WritePaths.IsTemporary(path);
        lock (_lock)
        {
            if (_temporary.Count >= MaxFiles && !_temporary.ContainsKey(fileKey)) _temporary.Clear();
            _temporary[fileKey] = temporary;
        }
    }

    /// <summary>Una scrittura fisica sul disco (evento DiskIO) sul file <paramref name="fileKey"/> (0 = nessun file).</summary>
    public void RecordWrite(ulong fileKey, long bytes)
    {
        if (bytes <= 0) return;
        lock (_lock)
        {
            if (fileKey != 0 && _temporary.TryGetValue(fileKey, out var temporary))
            {
                if (temporary) _tmp += bytes;
                else _perm += bytes;
            }
            else _unknown += bytes;
        }
    }

    /// <summary>Byte scritti dall'ultima chiamata (e azzera i totali; i tipi dei file restano).</summary>
    public WriteSplitBytes Take()
    {
        lock (_lock)
        {
            var result = new WriteSplitBytes(_tmp, _perm, _unknown);
            _tmp = _perm = _unknown = 0;
            return result;
        }
    }

    /// <summary>Totali dall'ultima <see cref="Take"/>, senza azzerarli.</summary>
    public WriteSplitBytes Peek()
    {
        lock (_lock) return new WriteSplitBytes(_tmp, _perm, _unknown);
    }
}
