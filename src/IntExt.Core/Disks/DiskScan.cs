namespace IntExt.Core.Disks;

public enum DiskScanState { Running, Done, Cancelled, Failed }

/// <summary>Una cartella (o la voce "file in questa cartella") nell'analisi dello spazio.</summary>
public sealed record FolderEntryDto(string Name, long Bytes, long Files, bool IsFilesHere = false, bool HasChildren = false)
{
    /// <summary>Nome fisso della voce con i file sciolti di una cartella (<see cref="IsFilesHere"/>): non cambia con la lingua.</summary>
    public const string FilesHere = "(file in questa cartella)";

    /// <summary>Il nome da mostrare.</summary>
    public string Label => Name == FilesHere ? L.T("disk-scan.files-in-this-folder") : Name;
}

public sealed record ExtensionDto(string Extension, long Bytes, long Files)
{
    /// <summary>Nome fisso dei file senza estensione: non cambia con la lingua.</summary>
    public const string None = "(senza estensione)";

    public string Label => Extension == None ? L.T("disk-scan.no-extension") : Extension;
}

public sealed record LargeFileDto(string Path, long Bytes, DateTime LastWriteUtc);

/// <summary>
/// Stato dell'analisi di un volume. Path è la cartella mostrata, relativa alla radice ("" = radice); Children sono le sue
/// sottocartelle dalla più grande, più una voce per i file che stanno direttamente lì. Extensions e Largest valgono per
/// tutto il volume.
/// </summary>
public sealed record DiskScanDto(
    string Root,
    DiskScanState State,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    long Files,
    long Folders,
    long Bytes,
    long Inaccessible,
    long LinksSkipped,
    string Path,
    long PathBytes,
    IReadOnlyList<FolderEntryDto> Children,
    IReadOnlyList<ExtensionDto> Extensions,
    IReadOnlyList<LargeFileDto> Largest)
{
    public string? Error { get; init; }

    /// <summary>Quante sottocartelle ha la cartella mostrata, anche oltre quelle elencate in Children.</summary>
    public int PathFolders { get; init; }
}

/// <summary>
/// Analisi dello spazio di un volume: scorre le cartelle (senza seguire collegamenti e junction, che porterebbero a contare
/// due volte o a girare in tondo), somma le dimensioni per cartella e per estensione e tiene i file più grandi.
/// Legge solo nomi e dimensioni, non apre i file. Si può leggere mentre è in corso.
/// </summary>
public sealed class DiskScanner
{
    public const int MaxChildren = 200, MaxExtensions = 30, MaxLargest = 100;

    private sealed class Node(string name, Node? parent)
    {
        public readonly string Name = name;
        public readonly Node? Parent = parent;
        public long Bytes, Files, OwnBytes, OwnFiles;
        public List<Node>? Children;
    }

    private readonly Lock _lock = new();
    private readonly Node _root;
    private readonly Dictionary<string, (long Bytes, long Files)> _extensions = new(StringComparer.OrdinalIgnoreCase);
    private readonly PriorityQueue<LargeFileDto, long> _largest = new();
    private long _files, _folders, _inaccessible, _links;
    private DiskScanState _state = DiskScanState.Running;
    private DateTimeOffset? _finished;
    private string? _error;

    public DiskScanner(string root, DateTimeOffset startedAt)
    {
        Root = root;
        StartedAt = startedAt;
        _root = new Node("", null);
    }

    public string Root { get; }
    public DateTimeOffset StartedAt { get; }
    public DiskScanState State { get { lock (_lock) return _state; } }

    /// <summary>
    /// Esegue l'analisi (bloccante). Da chiamare una sola volta, di solito in un thread a parte. <paramref name="pacer"/>,
    /// se c'è, viene chiamato dopo ogni cartella per lasciare respirare il disco.
    /// </summary>
    public void Run(IDirectoryLister lister, CancellationToken ct, Func<DateTimeOffset>? clock = null, ScanPacer? pacer = null)
    {
        clock ??= () => DateTimeOffset.Now;
        try
        {
            var stack = new Stack<(Node Node, string Path)>();
            stack.Push((_root, Root));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                pacer?.Step(ct);
                var (node, path) = stack.Pop();
                List<FsEntry> entries;
                try
                {
                    entries = lister.List(path).ToList();
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    Interlocked.Increment(ref _inaccessible);
                    continue;
                }

                var subdirs = new List<Node>();
                long ownBytes = 0, ownFiles = 0;
                foreach (var e in entries)
                {
                    if (e.IsLink) { Interlocked.Increment(ref _links); continue; }
                    if (e.IsDirectory)
                    {
                        var child = new Node(e.Name, node);
                        subdirs.Add(child);
                        stack.Push((child, System.IO.Path.Combine(path, e.Name)));
                        continue;
                    }
                    ownBytes += e.Size;
                    ownFiles++;
                    AddFile(System.IO.Path.Combine(path, e.Name), e);
                }

                lock (_lock)
                {
                    if (subdirs.Count > 0) node.Children = subdirs;
                    node.OwnBytes = ownBytes;
                    node.OwnFiles = ownFiles;
                    _folders += subdirs.Count;
                    _files += ownFiles;
                    for (var n = node; n is not null; n = n.Parent)
                    {
                        n.Bytes += ownBytes;
                        n.Files += ownFiles;
                    }
                }
            }
            Finish(DiskScanState.Done, null, clock());
        }
        catch (OperationCanceledException)
        {
            Finish(DiskScanState.Cancelled, null, clock());
        }
        catch (Exception ex)
        {
            Finish(DiskScanState.Failed, ex.Message, clock());
        }
    }

    private void AddFile(string path, FsEntry e)
    {
        var ext = System.IO.Path.GetExtension(e.Name);
        if (string.IsNullOrEmpty(ext) || ext.Length > 12) ext = ExtensionDto.None;
        lock (_lock)
        {
            var (bytes, files) = _extensions.GetValueOrDefault(ext);
            _extensions[ext] = (bytes + e.Size, files + 1);
            if (_largest.Count < MaxLargest) _largest.Enqueue(new LargeFileDto(path, e.Size, e.LastWriteUtc), e.Size);
            else if (_largest.TryPeek(out _, out var smallest) && e.Size > smallest)
                _largest.EnqueueDequeue(new LargeFileDto(path, e.Size, e.LastWriteUtc), e.Size);
        }
    }

    private void Finish(DiskScanState state, string? error, DateTimeOffset at)
    {
        lock (_lock)
        {
            _state = state;
            _error = error;
            _finished = at;
        }
    }

    /// <summary>Stato attuale, con il contenuto della cartella relPath ("" o null = radice; separatore \ o /).</summary>
    public DiskScanDto Snapshot(string? relPath)
    {
        lock (_lock)
        {
            var node = _root;
            var shown = new List<string>();
            foreach (var part in (relPath ?? "").Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
            {
                var next = node.Children?.FirstOrDefault(c => string.Equals(c.Name, part, StringComparison.OrdinalIgnoreCase));
                if (next is null) break; // cartella non (ancora) trovata: si resta all'ultima valida
                node = next;
                shown.Add(next.Name);
            }

            var children = (node.Children ?? [])
                .OrderByDescending(c => c.Bytes)
                .Take(MaxChildren)
                .Select(c => new FolderEntryDto(c.Name, c.Bytes, c.Files, HasChildren: c.Children is { Count: > 0 }))
                .ToList();
            if (node.OwnFiles > 0)
            {
                children.Add(new FolderEntryDto(FolderEntryDto.FilesHere, node.OwnBytes, node.OwnFiles, IsFilesHere: true));
                children.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            }

            var extensions = _extensions
                .OrderByDescending(kv => kv.Value.Bytes)
                .Take(MaxExtensions)
                .Select(kv => new ExtensionDto(kv.Key, kv.Value.Bytes, kv.Value.Files))
                .ToList();
            var largest = _largest.UnorderedItems.Select(i => i.Element).OrderByDescending(f => f.Bytes).ToList();

            return new DiskScanDto(Root, _state, StartedAt, _finished, _files, _folders, _root.Bytes, _inaccessible, _links,
                string.Join('\\', shown), node.Bytes, children, extensions, largest) { Error = _error, PathFolders = node.Children?.Count ?? 0 };
        }
    }
}
