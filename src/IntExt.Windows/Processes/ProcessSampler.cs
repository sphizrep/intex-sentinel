using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using IntExt.Core.Processes;

namespace IntExt.Windows.Processes;

/// <summary>
/// Legge tutti i processi con una sola chiamata a NtQuerySystemInformation (come il Task Manager) e ne ricava
/// percorso e utente, tenuti in cache finché il processo esiste. Come servizio (SYSTEM) vede anche i processi
/// di sistema; i processi protetti (antivirus, ecc.) restano senza percorso e utente.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class ProcessSampler
{
    private const int SystemProcessInformation = 5;
    private const uint StatusInfoLengthMismatch = 0xC0000004;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;

    private readonly Lock _lock = new();
    private readonly Dictionary<ProcessKey, (string? Path, string? User)> _details = new();
    private readonly Dictionary<ProcessKey, bool> _protected = new();
    private readonly Dictionary<string, string?> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private int _bufferSize = 512 * 1024;

    public IReadOnlyList<ProcessSample> Read()
    {
        lock (_lock)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                var buffer = Marshal.AllocHGlobal(_bufferSize);
                try
                {
                    var status = NtQuerySystemInformation(SystemProcessInformation, buffer, (uint)_bufferSize, out var needed);
                    if (status == StatusInfoLengthMismatch)
                    {
                        // Tra una chiamata e l'altra possono nascere processi: un po' di margine.
                        _bufferSize = Math.Max(_bufferSize * 2, (int)needed + 64 * 1024);
                        continue;
                    }
                    if (status != 0) throw new Win32Exception($"NtQuerySystemInformation: 0x{status:X8}");
                    unsafe
                    {
                        var span = new ReadOnlySpan<byte>((void*)buffer, (int)Math.Min(needed == 0 ? (uint)_bufferSize : needed, (uint)_bufferSize));
                        return SystemProcessInfoParser.Parse(span, buffer.ToInt64());
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            throw new Win32Exception("Elenco dei processi non leggibile: buffer insufficiente.");
        }
    }

    /// <summary>Percorso del programma e utente che lo esegue (in cache per PID + avvio).</summary>
    public (string? Path, string? User) Details(ProcessSample sample)
    {
        lock (_lock)
        {
            if (_details.TryGetValue(sample.Key, out var known)) return known;
            var info = sample.ProcessId is 0 or 4 ? (null, "SYSTEM") : Query(sample.ProcessId);
            _details[sample.Key] = info;
            return info;
        }
    }

    /// <summary>
    /// True se Windows protegge il processo (Protected Process / PPL, come antivirus e componenti di sicurezza),
    /// o se nemmeno il servizio riesce ad aprirlo per leggerne le informazioni.
    /// </summary>
    public bool IsProtectedByWindows(ProcessSample sample)
    {
        lock (_lock)
        {
            if (_protected.TryGetValue(sample.Key, out var known)) return known;
            var value = sample.ProcessId is not (0 or 4) && QueryProtection(sample.ProcessId);
            _protected[sample.Key] = value;
            return value;
        }
    }

    private const int ProcessProtectionInformation = 61;

    private static bool QueryProtection(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return Marshal.GetLastPInvokeError() == 5; // accesso negato anche a SYSTEM
        try
        {
            // PS_PROTECTION: un byte, 0 = processo normale.
            return NtQueryInformationProcess(handle, ProcessProtectionInformation, out var level, 1, out _) == 0 && level != 0;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>Dimentica i processi che non ci sono più.</summary>
    public void Prune(IEnumerable<ProcessSample> alive)
    {
        lock (_lock)
        {
            var keys = alive.Select(s => s.Key).ToHashSet();
            foreach (var gone in _details.Keys.Where(k => !keys.Contains(k)).ToList())
                _details.Remove(gone);
            foreach (var gone in _protected.Keys.Where(k => !keys.Contains(k)).ToList())
                _protected.Remove(gone);
        }
    }

    private (string? Path, string? User) Query(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return (null, null);
        try
        {
            return (ReadPath(handle), ReadUser(handle));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string? ReadPath(IntPtr process)
    {
        var buffer = new char[32768];
        var size = (uint)buffer.Length;
        return QueryFullProcessImageNameW(process, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
    }

    private string? ReadUser(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token)) return null;
        try
        {
            using var identity = new WindowsIdentity(token);
            var sid = identity.User;
            if (sid is null) return null;
            if (_accounts.TryGetValue(sid.Value, out var name)) return name;
            try
            {
                var account = ((NTAccount)sid.Translate(typeof(NTAccount))).Value;
                // "NT AUTHORITY\SYSTEM" → "SYSTEM", "PC\Mario" → "Mario", come il Task Manager.
                name = account[(account.LastIndexOf('\\') + 1)..];
            }
            catch (IdentityNotMappedException)
            {
                name = sid.Value;
            }
            _accounts[sid.Value] = name;
            return name;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [LibraryImport("ntdll.dll")]
    private static partial uint NtQuerySystemInformation(int infoClass, IntPtr buffer, uint length, out uint returnLength);

    [LibraryImport("ntdll.dll")]
    private static partial uint NtQueryInformationProcess(IntPtr process, int infoClass, out byte info, uint length, out uint returnLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] buffer, ref uint size);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
