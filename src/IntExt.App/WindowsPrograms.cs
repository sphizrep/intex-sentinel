using System.IO;

namespace IntExt.App;

/// <summary>
/// Programmi di Windows che l'app apre, con il percorso completo: con il solo nome Windows li cercherebbe anche in altre cartelle.
/// </summary>
internal static class WindowsPrograms
{
    /// <summary>Esplora file.</summary>
    public static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>Connessione Desktop remoto.</summary>
    public static readonly string RemoteDesktop = Path.Combine(Environment.SystemDirectory, "mstsc.exe");

    /// <summary>La console che apre gli strumenti di gestione di Windows.</summary>
    public static readonly string ManagementConsole = Path.Combine(Environment.SystemDirectory, "mmc.exe");

    /// <summary>Gestione disco («Crea e formatta le partizioni del disco rigido»), da aprire con <see cref="ManagementConsole"/>.</summary>
    public static readonly string DiskManagement = Path.Combine(Environment.SystemDirectory, "diskmgmt.msc");
}
