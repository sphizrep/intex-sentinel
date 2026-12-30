using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace IntExt.Windows.Security;

/// <summary>
/// Identifica il programma all'altro capo della named pipe e controlla che la cartella di installazione
/// sia modificabile solo dagli amministratori.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class PipeClientVerifier
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>PID e percorso dell'eseguibile del client collegato alla pipe (percorso null se non leggibile).</summary>
    public static (int ProcessId, string? Path) Client(SafePipeHandle pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe, out var pid)) return (0, null);
        return ((int)pid, ImagePath(pid));
    }

    /// <summary>
    /// Nome del computer da cui arriva il client, null se il collegamento è locale. Windows lo indica solo per i collegamenti
    /// che passano dalla condivisione file; per quelli locali la funzione risponde con un errore (ERROR_PIPE_LOCAL).
    /// </summary>
    public static string? RemoteComputer(SafePipeHandle pipe)
    {
        var buffer = new char[256];
        if (!GetNamedPipeClientComputerNameW(pipe, buffer, (uint)(buffer.Length * sizeof(char)))) return null;
        var name = new string(buffer).TrimEnd('\0');
        return name.Length == 0 ? "?" : name;
    }

    /// <summary>
    /// Sessione di Windows del processo che ha creato la pipe (0 = servizi), null se non si riesce a leggerla.
    /// Si legge dall'elenco dei processi di Windows, che non richiede permessi sul processo del servizio.
    /// </summary>
    public static int? ServerSession(SafePipeHandle pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe, out var pid)) return null;
        try
        {
            return new Processes.ProcessSampler().Read().FirstOrDefault(p => p.ProcessId == (int)pid)?.SessionId;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Vero se il servizio di Windows con questo nome è installato (la chiave è leggibile da tutti gli utenti).</summary>
    public static bool ServiceRegistered(string serviceName)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            return key is not null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Chiave non leggibile: esiste, quindi il servizio è installato.
            return true;
        }
    }

    /// <summary>Percorso dell'eseguibile da cui gira questo processo, come lo vede Windows adesso.</summary>
    public static string? OwnPath() => ImagePath((uint)Environment.ProcessId);

    public static string? ImagePath(uint pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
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

    // SYSTEM, Administrators, TrustedInstaller, CREATOR OWNER: gli unici che possono scrivere in Program Files.
    private static readonly HashSet<string> TrustedSids = new(StringComparer.OrdinalIgnoreCase)
    {
        "S-1-5-18",
        "S-1-5-32-544",
        "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464",
        "S-1-3-0",
    };

    private const FileSystemRights WriteRights =
        FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes;

    /// <summary>
    /// Null se l'eseguibile e la sua cartella sono modificabili solo dagli amministratori, altrimenti il problema.
    /// Se un utente normale potesse scriverci, potrebbe mettere un altro programma al posto di IntExtMonitor.exe.
    /// </summary>
    public static string? InstallProblem(string? exePath)
    {
        if (exePath is null) return L.T("pipe-client-verifier.programs-path-cant-be-read");
        try
        {
            var directory = Path.GetDirectoryName(exePath)!;
            return Check(new DirectoryInfo(directory).GetAccessControl(), L.T("pipe-client-verifier.folder", directory))
                   ?? Check(new FileInfo(exePath).GetAccessControl(), L.T("pipe-client-verifier.file", exePath));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            return L.T("pipe-client-verifier.installations-permissions-cant-be-read", ex.Message);
        }
    }

    private static string? Check(FileSystemSecurity security, string what)
    {
        var owner = security.GetOwner(typeof(SecurityIdentifier))?.Value;
        if (owner is not null && !TrustedSids.Contains(owner))
            return L.T("pipe-client-verifier.belongs-to-standard-user", what, Name(owner));
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            if (rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)) continue;
            if ((rule.FileSystemRights & WriteRights) == 0) continue;
            var sid = rule.IdentityReference.Value;
            if (TrustedSids.Contains(sid)) continue;
            return L.T("pipe-client-verifier.can-be-changed-by", what, Name(sid));
        }
        return null;
    }

    private static string Name(string sid)
    {
        try
        {
            return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return sid;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientComputerNameW(SafePipeHandle pipe, [Out] char[] name, uint nameBytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(IntPtr process, uint flags, [Out] char[] buffer, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
