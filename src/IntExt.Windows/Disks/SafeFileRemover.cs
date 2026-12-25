using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Disks;
using Microsoft.Win32.SafeHandles;

namespace IntExt.Windows.Disks;

/// <summary>
/// Cancellazione sicura dentro una cartella da pulire, pensata per il servizio (SYSTEM) che pulisce cartelle in cui
/// anche un utente normale può scrivere (es. C:\Windows\Temp).
/// <para>
/// Il pericolo classico: tra l'anteprima e la cancellazione qualcuno sostituisce una sottocartella con una junction
/// verso C:\Windows\System32, e un programma con privilegi elevati cancellerebbe file di sistema. Per evitarlo ogni
/// cartella si apre <b>relativamente all'handle della cartella madre</b>, un componente alla volta, con
/// FILE_OPEN_REPARSE_POINT (si apre il collegamento stesso, senza seguirlo) e OBJ_DONT_REPARSE: se un componente è un
/// collegamento lo si riconosce dagli attributi dell'handle aperto e ci si ferma. Il file si cancella sull'handle
/// aperto (FileDispositionInfoEx), dopo aver controllato che sia proprio quello dell'anteprima: stessa dimensione,
/// stessa data, un solo nome (niente collegamenti fisici) e nessun attributo di collegamento.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class SafeFileRemover : IFileRemover
{
    private const uint Delete = 0x00010000, Synchronize = 0x00100000, FileReadAttributes = 0x80, FileListDirectory = 0x1, FileTraverse = 0x20;
    private const uint ShareAll = 7, FileOpen = 1;
    private const uint FileDirectoryFile = 0x1, FileNonDirectoryFile = 0x40, FileSynchronousIoNonAlert = 0x20,
        FileOpenReparsePoint = 0x00200000, FileOpenForBackupIntent = 0x4000;
    private const uint ObjCaseInsensitive = 0x40, ObjDontReparse = 0x1000;
    private const uint FileAttributeReparsePoint = 0x400, FileAttributeDirectory = 0x10;

    private const uint StatusSharingViolation = 0xC0000043, StatusAccessDenied = 0xC0000022, StatusNotFound = 0xC0000034,
        StatusPathNotFound = 0xC000003A, StatusReparseEncountered = 0xC000050B, StatusDeletePending = 0xC0000056, StatusFileIsADirectory = 0xC00000BA,
        StatusNotADirectory = 0xC0000103;

    public RemoveOutcome DeleteFile(string root, string relativePath, long expectedSize, DateTime expectedLastWriteUtc)
    {
        var parts = Split(relativePath);
        if (parts is null) return RemoveOutcome.Link;
        using var parent = OpenParent(root, parts, out var outcome);
        if (parent is null) return outcome;

        var status = OpenRelative(parent, parts[^1], Delete | FileReadAttributes | Synchronize,
            FileNonDirectoryFile | FileSynchronousIoNonAlert | FileOpenReparsePoint | FileOpenForBackupIntent, out var file);
        using (file)
        {
            if (status != 0) return Map(status);
            if (!Basic(file!, out var basic) || !Standard(file!, out var standard)) return RemoveOutcome.Failed;
            if ((basic.FileAttributes & FileAttributeReparsePoint) != 0 || standard.NumberOfLinks > 1) return RemoveOutcome.Link;
            if (standard.EndOfFile != expectedSize || DateTime.FromFileTimeUtc(basic.LastWriteTime) != expectedLastWriteUtc) return RemoveOutcome.Changed;
            return MarkForDeletion(file!) ? RemoveOutcome.Deleted : MapLastError();
        }
    }

    public bool DeleteEmptyDirectory(string root, string relativePath)
    {
        var parts = Split(relativePath);
        if (parts is null) return false;
        using var parent = OpenParent(root, parts, out _);
        if (parent is null) return false;
        var status = OpenRelative(parent, parts[^1], Delete | FileReadAttributes | Synchronize,
            FileDirectoryFile | FileSynchronousIoNonAlert | FileOpenReparsePoint | FileOpenForBackupIntent, out var dir);
        using (dir)
        {
            if (status != 0 || !Basic(dir!, out var basic)) return false;
            if ((basic.FileAttributes & FileAttributeReparsePoint) != 0 || (basic.FileAttributes & FileAttributeDirectory) == 0) return false;
            // Su una cartella non vuota Windows rifiuta la cancellazione: è il controllo "vuota" senza intervalli di tempo.
            return MarkForDeletion(dir!);
        }
    }

    /// <summary>Componenti del percorso relativo; null se contiene "..", ":" o è assoluto.</summary>
    private static string[]? Split(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath) || Path.IsPathRooted(relativePath)) return null;
        var parts = relativePath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.Contains(':'))) return null;
        return parts;
    }

    /// <summary>Apre la cartella madre dell'ultimo componente, partendo da root e senza mai attraversare collegamenti.</summary>
    private static SafeFileHandle? OpenParent(string root, string[] parts, out RemoveOutcome outcome)
    {
        outcome = RemoveOutcome.Failed;
        // La radice della categoria è una cartella fissa (es. C:\Windows\Temp): si apre senza seguirla se fosse un collegamento.
        var current = CreateFileW(root, FileListDirectory | FileTraverse | FileReadAttributes | Synchronize, ShareAll, IntPtr.Zero, 3,
            0x02000000 /* BACKUP_SEMANTICS */ | 0x00200000 /* OPEN_REPARSE_POINT */, IntPtr.Zero);
        if (current.IsInvalid) { current.Dispose(); outcome = RemoveOutcome.Missing; return null; }
        if (!Basic(current, out var rootInfo) || (rootInfo.FileAttributes & FileAttributeReparsePoint) != 0)
        {
            current.Dispose();
            outcome = RemoveOutcome.Link;
            return null;
        }

        for (var i = 0; i < parts.Length - 1; i++)
        {
            var status = OpenRelative(current, parts[i], FileListDirectory | FileTraverse | FileReadAttributes | Synchronize,
                FileDirectoryFile | FileSynchronousIoNonAlert | FileOpenReparsePoint | FileOpenForBackupIntent, out var next);
            current.Dispose();
            if (status != 0) { next?.Dispose(); outcome = Map(status); return null; }
            if (!Basic(next!, out var info) || (info.FileAttributes & FileAttributeReparsePoint) != 0)
            {
                next!.Dispose();
                outcome = RemoveOutcome.Link;
                return null;
            }
            current = next!;
        }
        return current;
    }

    private static RemoveOutcome Map(uint status) => status switch
    {
        StatusSharingViolation or StatusAccessDenied or StatusDeletePending => RemoveOutcome.InUse,
        StatusNotFound or StatusPathNotFound => RemoveOutcome.Missing,
        StatusReparseEncountered => RemoveOutcome.Link,
        StatusFileIsADirectory or StatusNotADirectory => RemoveOutcome.Changed,
        _ => RemoveOutcome.Failed,
    };

    private static RemoveOutcome MapLastError() => Marshal.GetLastPInvokeError() switch
    {
        5 or 32 or 33 => RemoveOutcome.InUse, // accesso negato, file in uso, file bloccato
        _ => RemoveOutcome.Failed,
    };

    // ---------------- API native ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length, MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor, SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        public IntPtr Status, Information;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInfo
    {
        public long CreationTime, LastAccessTime, LastWriteTime, ChangeTime;
        public uint FileAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    private static unsafe uint OpenRelative(SafeFileHandle parent, string name, uint access, uint options, out SafeFileHandle? handle)
    {
        handle = null;
        fixed (char* chars = name)
        {
            var unicode = new UnicodeString { Length = (ushort)(name.Length * 2), MaximumLength = (ushort)(name.Length * 2), Buffer = (IntPtr)chars };
            var added = false;
            parent.DangerousAddRef(ref added);
            try
            {
                var attributes = new ObjectAttributes
                {
                    Length = sizeof(ObjectAttributes),
                    RootDirectory = parent.DangerousGetHandle(),
                    ObjectName = (IntPtr)(&unicode),
                    Attributes = ObjCaseInsensitive | ObjDontReparse,
                };
                var status = NtCreateFile(out var raw, access, &attributes, out _, IntPtr.Zero, 0, ShareAll, FileOpen, options, IntPtr.Zero, 0);
                if (status != 0) return status;
                handle = new SafeFileHandle(raw, ownsHandle: true);
                return 0;
            }
            finally
            {
                if (added) parent.DangerousRelease();
            }
        }
    }

    private static unsafe bool Basic(SafeFileHandle handle, out FileBasicInfo info)
    {
        FileBasicInfo local;
        var ok = GetFileInformationByHandleEx(handle, 0, &local, (uint)sizeof(FileBasicInfo));
        info = local;
        return ok;
    }

    private static unsafe bool Standard(SafeFileHandle handle, out FileStandardInfo info)
    {
        FileStandardInfo local;
        var ok = GetFileInformationByHandleEx(handle, 1, &local, (uint)sizeof(FileStandardInfo));
        info = local;
        return ok;
    }

    /// <summary>
    /// Cancella sull'handle aperto. Prima FileDispositionInfoEx (semantica POSIX, ignora la sola lettura),
    /// poi FileDispositionInfo per i file system che non la supportano.
    /// </summary>
    private static unsafe bool MarkForDeletion(SafeFileHandle handle)
    {
        uint flags = 0x1 | 0x2 | 0x10; // DELETE | POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE
        if (SetFileInformationByHandle(handle, 21, &flags, sizeof(uint))) return true;
        var error = Marshal.GetLastPInvokeError();
        if (error is 5 or 32 or 33 or 145) return false; // in uso o cartella non vuota: inutile riprovare
        byte delete = 1;
        return SetFileInformationByHandle(handle, 4, &delete, 1);
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial uint NtCreateFile(out IntPtr handle, uint access, ObjectAttributes* attributes, out IoStatusBlock status,
        IntPtr allocationSize, uint fileAttributes, uint share, uint disposition, uint options, IntPtr eaBuffer, uint eaLength);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass, void* info, uint size);
}
