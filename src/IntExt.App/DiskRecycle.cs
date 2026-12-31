using System.IO;
using System.Runtime.InteropServices;

namespace IntExt.App;

/// <summary>
/// Sposta un file o una cartella nel Cestino di Windows, come farebbe Esplora file. Gira nella dashboard, con i permessi di
/// chi usa il PC: il servizio (amministratore) non c'entra.
/// </summary>
public static class DiskRecycle
{
    /// <summary>L'esito: spostato, lasciato dov'è per scelta dell'utente (l'avviso di Windows), oppure l'errore.</summary>
    public enum Outcome { Moved, Kept, Failed }

    private const uint MoveIt = 1, Delete = 3;
    // Con il Cestino (ALLOWUNDO), senza la domanda di Windows (l'ha già fatta la mappa) ma con il suo avviso se l'elemento
    // non ci sta e verrebbe eliminato per sempre (WANTNUKEWARNING), e senza le finestre d'errore di Windows.
    private const ushort AllowUndo = 0x0040, NoConfirmation = 0x0010, NoErrorUi = 0x0400, WantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation
    {
        public IntPtr Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr Mappings;
        public string? Title;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int Run(ref Operation operation);

    /// <summary>
    /// Sposta un file o una cartella in una cartella di un altro volume, come Esplora file: Windows copia, controlla e poi
    /// toglie l'originale, con la sua finestra di avanzamento. Chi chiama ha già controllato che a destinazione non ci sia
    /// niente con quel nome.
    /// </summary>
    public static (Outcome Outcome, int Code) MoveTo(string path, string into, IntPtr window)
    {
        var from = path.TrimEnd('\\');
        var operation = new Operation { Window = window, Function = MoveIt, From = from + "\0\0", To = into.TrimEnd('\\') + "\\" + Path.GetFileName(from) + "\0\0", Flags = NoErrorUi };
        var code = Run(ref operation);
        if (code != 0) return (Outcome.Failed, code);
        if (operation.Aborted || File.Exists(from) || Directory.Exists(from)) return (Outcome.Kept, 0);
        return (Outcome.Moved, 0);
    }

    public static (Outcome Outcome, int Code) Send(string path, IntPtr window)
    {
        // L'elenco dei percorsi finisce con due zeri: qui il percorso è uno solo.
        var operation = new Operation { Window = window, Function = Delete, From = path.TrimEnd('\\') + "\0\0", Flags = AllowUndo | NoConfirmation | NoErrorUi | WantNukeWarning };
        var code = Run(ref operation);
        if (code != 0) return (Outcome.Failed, code);
        if (operation.Aborted || File.Exists(path) || Directory.Exists(path)) return (Outcome.Kept, 0);
        return (Outcome.Moved, 0);
    }
}
