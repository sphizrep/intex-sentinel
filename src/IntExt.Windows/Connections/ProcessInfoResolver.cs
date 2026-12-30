using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Connections;

namespace IntExt.Windows.Connections;

public readonly record struct ProcessIdentity(string Name, string? Path);

/// <summary>
/// Traduce un PID in nome e percorso del programma, con cache che dimentica i PID non più visti (Windows li riusa).
/// Come servizio (SYSTEM) il percorso si legge per quasi tutti i processi; da utente normale solo per i propri.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ProcessInfoResolver
{
    private readonly Dictionary<int, ProcessIdentity> _cache = new();
    private readonly Lock _lock = new();

    public ProcessIdentity Resolve(int pid)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(pid, out var known)) return known;
            var info = pid switch
            {
                // PID 0 nelle tabelle di rete: connessione già chiusa (TIME_WAIT) o byte gestiti dal kernel senza programma.
                0 => new ProcessIdentity(UnattributedTraffic.Name, null),
                4 => new ProcessIdentity("System", null),
                _ => Query(pid),
            };
            _cache[pid] = info;
            return info;
        }
    }

    public void Prune(IReadOnlySet<int> alivePids)
    {
        lock (_lock)
        {
            foreach (var pid in _cache.Keys.Where(p => !alivePids.Contains(p)).ToList())
                _cache.Remove(pid);
        }
    }

    private static ProcessIdentity Query(int pid)
    {
        var path = TryGetPath(pid);
        if (path is not null) return new ProcessIdentity(System.IO.Path.GetFileName(path), path);
        try
        {
            using var p = Process.GetProcessById(pid);
            return new ProcessIdentity(p.ProcessName + ".exe", null);
        }
        catch (ArgumentException)
        {
            return new ProcessIdentity(L.T("process-info-resolver.ended", pid), null);
        }
        catch (InvalidOperationException)
        {
            return new ProcessIdentity(L.T("process-info-resolver.unknown", pid), null);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static string? TryGetPath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new char[32768];
            var size = (uint)buffer.Length;
            return QueryFullProcessImageNameW(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] buffer, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
