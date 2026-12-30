using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntExt.Windows.Disks;

/// <summary>Cestino dell'utente corrente, con le API della Shell (le stesse di Esplora file). Gira nell'app, senza privilegi.</summary>
[SupportedOSPlatform("windows")]
public static partial class RecycleBin
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    /// <summary>Elementi e byte nel Cestino di tutte le unità; null se la Shell non risponde.</summary>
    public static (long Items, long Bytes)? Query()
    {
        var info = new ShQueryRbInfo { Size = Marshal.SizeOf<ShQueryRbInfo>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? (info.Items, info.Bytes) : null;
    }

    /// <summary>Svuota il Cestino senza finestre di conferma (la conferma la chiede l'app). Null se riuscito.</summary>
    public static string? Empty()
    {
        const uint noConfirmation = 1, noProgressUi = 2, noSound = 4;
        var hr = SHEmptyRecycleBinW(IntPtr.Zero, null, noConfirmation | noProgressUi | noSound);
        // E_UNEXPECTED arriva anche quando il Cestino è già vuoto.
        return hr is 0 or unchecked((int)0x8000FFFF) ? null : L.T("recycle-bin.recycle-bin-wasnt-emptied-code-0x", hr);
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHQueryRecycleBinW(string? rootPath, ref ShQueryRbInfo info);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHEmptyRecycleBinW(IntPtr window, string? rootPath, uint flags);
}
