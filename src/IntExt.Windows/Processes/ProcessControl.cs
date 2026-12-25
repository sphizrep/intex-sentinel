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
    public const string Gone = "Il processo non esiste più.";
    private const uint ProcessSetInformation = 0x0200;

    /// <summary>Null se riuscito, altrimenti il motivo.</summary>
    public static string? Kill(int pid)
    {
        var handle = OpenProcess(ProcessTerminate, false, (uint)pid);
        if (handle == IntPtr.Zero) return Describe(Marshal.GetLastPInvokeError(), "aprire il processo");
        try
        {
            // Codice d'uscita 1, come "Termina attività" del Task Manager.
            return TerminateProcess(handle, 1) ? null : Describe(Marshal.GetLastPInvokeError(), "chiudere il processo");
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public static string? SetPriority(int pid, ProcessPriority priority)
    {
        var handle = OpenProcess(ProcessSetInformation, false, (uint)pid);
        if (handle == IntPtr.Zero) return Describe(Marshal.GetLastPInvokeError(), "aprire il processo");
        try
        {
            return SetPriorityClass(handle, ClassOf(priority)) ? null : Describe(Marshal.GetLastPInvokeError(), "cambiare la priorità");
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
        _ => throw new ArgumentOutOfRangeException(nameof(p), "Priorità non consentita."),
    };

    private static string Describe(int error, string action) => error switch
    {
        5 => $"Accesso negato: Windows non permette di {action} (processo protetto).",
        87 => Gone,
        _ => $"Impossibile {action}: {new Win32Exception(error).Message}",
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
