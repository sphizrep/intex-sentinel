namespace IntExt.Core.Disks;

/// <summary>
/// Somma letture e scritture fisiche per disco e processo. Le scritture che Windows rimanda dalla cache partono da un
/// thread di sistema (PID 4): si attribuiscono al processo che ha scritto per ultimo lo stesso file (FileObject),
/// come fa Monitoraggio risorse; se non si sa, restano a "Sistema".
/// Thread-safe.
/// </summary>
public sealed class DiskActivityCounters
{
    /// <summary>Oltre questo numero di file ricordati si ricomincia (memoria limitata).</summary>
    public const int MaxFiles = 200_000;

    /// <summary>Chiave della riga «Sistema»: la scritta cambia con la lingua, la chiave no.</summary>
    public const string SystemKey = ":system";

    private readonly Lock _lock = new();
    private readonly Dictionary<ulong, int> _fileOwners = new();
    private readonly Dictionary<(int Disk, int Pid), (long Read, long Write)> _bytes = new();
    private long _diskEvents, _viaFile;

    public long DiskEvents { get { lock (_lock) return _diskEvents; } }
    public long ViaFile { get { lock (_lock) return _viaFile; } }

    /// <summary>Thread di sistema (PID 4) o processo ignoto (≤ 0): può essere una scrittura rimandata dalla cache.</summary>
    private static bool NotAnApp(int pid) => pid is <= 0 or 4;

    /// <summary>Un'operazione su file di un processo (lettura o scrittura, anche dalla cache).</summary>
    public void RecordFile(ulong fileObject, int pid)
    {
        if (fileObject == 0 || pid <= 4) return;
        lock (_lock)
        {
            if (_fileOwners.Count >= MaxFiles) _fileOwners.Clear();
            _fileOwners[fileObject] = pid;
        }
    }

    /// <summary>Un trasferimento fisico sul disco. <paramref name="pid"/>: processo del thread che l'ha chiesto (≤ 0 se ignoto).</summary>
    public void RecordDisk(int disk, bool write, long bytes, int pid, ulong fileObject)
    {
        if (bytes <= 0 || disk < 0) return;
        lock (_lock)
        {
            _diskEvents++;
            if (NotAnApp(pid) && fileObject != 0 && _fileOwners.TryGetValue(fileObject, out var owner))
            {
                pid = owner;
                _viaFile++;
            }
            else if (pid < 0) pid = 0;
            var key = (disk, pid);
            var (r, w) = _bytes.GetValueOrDefault(key);
            _bytes[key] = write ? (r, w + bytes) : (r + bytes, w);
        }
    }

    public IReadOnlyList<(int Disk, int Pid, long Read, long Write)> Snapshot()
    {
        lock (_lock) return _bytes.Select(kv => (kv.Key.Disk, kv.Key.Pid, kv.Value.Read, kv.Value.Write)).ToList();
    }

    public void Reset()
    {
        lock (_lock)
        {
            _fileOwners.Clear();
            _bytes.Clear();
            _diskEvents = _viaFile = 0;
        }
    }

    /// <summary>
    /// Raggruppa per disco e per app (stesso eseguibile = stessa app). <paramref name="identify"/> dà nome e percorso di un PID
    /// (null se non più noto). Le prime <paramref name="top"/> app per disco, ordinate per byte totali.
    /// </summary>
    public static IReadOnlyList<DiskActivityDiskDto> Group(IEnumerable<(int Disk, int Pid, long Read, long Write)> rows,
        Func<int, (string Name, string? Path)?> identify, int top = 15)
    {
        return rows
            .GroupBy(r => r.Disk)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var apps = g
                    .Select(r =>
                    {
                        var who = r.Pid == 4 ? (L.T("disk-activity.system-windows-and-file-cache"), null)
                            : r.Pid == 0 ? (L.T("disk-activity.unattributed"), (string?)null)
                            : identify(r.Pid) ?? (L.T("disk-activity.process-ended", r.Pid), null);
                        var key = r.Pid == 4 ? SystemKey : (who.Item2 ?? who.Item1).ToLowerInvariant();
                        return (Key: key, Name: who.Item1, Path: who.Item2, r.Read, r.Write);
                    })
                    .GroupBy(a => a.Key)
                    .Select(a => new DiskActivityAppDto(a.Key, a.First().Name, a.First().Path, a.Sum(x => x.Read), a.Sum(x => x.Write)))
                    .OrderByDescending(a => a.Total)
                    .ThenBy(a => a.Key, StringComparer.Ordinal)
                    .ToList();
                return new DiskActivityDiskDto(g.Key, g.Sum(r => r.Read), g.Sum(r => r.Write), apps.Take(top).ToList());
            })
            .ToList();
    }
}
