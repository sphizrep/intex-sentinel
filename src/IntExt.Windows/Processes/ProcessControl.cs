using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using IntExt.Core.Processes;

namespace IntExt.Windows.Processes;

/// <summary>Chiude un processo o ne cambia la priorità. Le verifiche (processi protetti, PID riusati) le fa chi chiama.</summary>
[SupportedOSPlatform("windows")]
public static partial class ProcessControl
{
    private const uint ProcessTerminate = 0x0001;

    /// <summary>Messaggio quando il processo è già uscito (per l'albero non è un errore).</summary>
    public static string Gone => L.T("process-control.process-no-longer-exists");
    private const uint ProcessSetInformation = 0x0200;

    /// <summary>Null se riuscito, altrimenti il motivo.</summary>
    public static string? Kill(int pid)
    {
        var handle = OpenProcess(ProcessTerminate, false, (uint)pid);
        if (handle == IntPtr.Zero) return Describe(Marshal.GetLastPInvokeError(), L.T("process-control.open-process"));
        try
        {
            // Codice d'uscita 1, come "Termina attività" del Task Manager.
            return TerminateProcess(handle, 1) ? null : Describe(Marshal.GetLastPInvokeError(), L.T("process-control.close-process"));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static string? SetPriority(int pid, ProcessPriority priority)
    {
        var handle = OpenProcess(ProcessSetInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return Describe(Marshal.GetLastPInvokeError(), L.T("process-control.open-process"));
        try
        {
            return SetPriorityClass(handle, ClassOf(priority)) ? null : Describe(Marshal.GetLastPInvokeError(), L.T("process-control.change-priority"));
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static uint ClassOf(ProcessPriority p) => p switch
    {
        ProcessPriority.Idle => 0x40,
        ProcessPriority.BelowNormal => 0x4000,
        ProcessPriority.Normal => 0x20,
        ProcessPriority.AboveNormal => 0x8000,
        ProcessPriority.High => 0x80,
        _ => throw new ArgumentOutOfRangeException(nameof(p), L.T("process-control.priority-not-allowed")),
    };

    private static string Describe(int error, string action) => error switch
    {
        5 => L.T("process-control.access-denied-windows-doesnt-let-app", action),
        87 => Gone,
        _ => L.T("process-control.couldnt", action, new Win32Exception(error).Message),
    };

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(IntPtr process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetPriorityClass(IntPtr process, uint priorityClass);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
