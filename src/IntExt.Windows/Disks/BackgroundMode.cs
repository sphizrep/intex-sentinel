using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntExt.Windows.Disks;

/// <summary>
/// "Modalità in background" di Windows per il thread corrente: priorità di I/O molto bassa, priorità di CPU e di memoria
/// basse. Le letture del thread passano dopo quelle di tutti gli altri programmi, quindi un lavoro lungo sul disco
/// (analisi dello spazio) non blocca il PC. Va attivata e disattivata dallo stesso thread.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class BackgroundMode
{
    private const int ThreadModeBackgroundBegin = 0x00010000;
    private const int ThreadModeBackgroundEnd = 0x00020000;

    /// <summary>Attiva la modalità per il thread corrente. False se Windows l'ha rifiutata (il lavoro continua comunque).</summary>
    public static bool Enter() => SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundBegin);

    /// <summary>Torna alla priorità normale del thread corrente.</summary>
    public static void Leave() => SetThreadPriority(GetCurrentThread(), ThreadModeBackgroundEnd);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadPriority(IntPtr thread, int priority);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentThread();
}
