namespace IntExt.Core.Startup;

/// <summary>Da dove parte un programma all'accesso.</summary>
public enum StartupLocation
{
    /// <summary>Chiave Run dell'utente (HKCU\Software\Microsoft\Windows\CurrentVersion\Run).</summary>
    RunUser,

    /// <summary>Chiave Run di sistema, per tutti gli utenti (HKLM).</summary>
    RunMachine,

    /// <summary>Chiave Run di sistema per i programmi a 32 bit (HKLM\Software\WOW6432Node).</summary>
    RunMachine32,

    /// <summary>Cartella Esecuzione automatica dell'utente.</summary>
    FolderUser,

    /// <summary>Cartella Esecuzione automatica comune a tutti gli utenti.</summary>
    FolderCommon,

    /// <summary>Attività pianificata con trigger all'accesso o all'avvio del PC.</summary>
    Task,

    /// <summary>
    /// App di Microsoft Store o pacchetto (es. Teams, Spotify dallo Store): il Task Manager le elenca, lo stato è il
    /// valore State in HKCU\Software\Classes\Local Settings\...\AppModel\SystemAppData\&lt;pacchetto&gt;\&lt;attività&gt;.
    /// </summary>
    Packaged,
}

public static class StartupLocations
{
    public static string Label(StartupLocation l) => l switch
    {
        StartupLocation.RunUser => L.T("startup-models.registry-user"),
        StartupLocation.RunMachine => L.T("startup-models.registry-all-users"),
        StartupLocation.RunMachine32 => L.T("startup-models.registry-all-users-32-bit"),
        StartupLocation.FolderUser => L.T("startup-models.startup-folder"),
        StartupLocation.FolderCommon => L.T("startup-models.startup-folder-all-users"),
        StartupLocation.Packaged => L.T("startup-models.store-app"),
        _ => L.T("startup-models.scheduled-task"),
    };

    /// <summary>Vero se cambiarla richiede i permessi di amministratore (la esegue comunque il servizio).</summary>
    public static bool IsMachineWide(StartupLocation l) => l is not (StartupLocation.RunUser or StartupLocation.FolderUser or StartupLocation.Packaged);

    /// <summary>Nome da mostrare: per le attività senza cartella, per le app dello Store il nome del pacchetto.</summary>
    public static string DisplayName(StartupLocation l, string name) => l switch
    {
        StartupLocation.Task => name[(name.LastIndexOf('\\') + 1)..],
        StartupLocation.Packaged => PackagedStartup.DisplayName(name),
        _ => name,
    };

    /// <summary>
    /// Sottochiave di ...\Explorer\StartupApproved in cui Windows (e il Task Manager) segna le voci disattivate,
    /// e se sta in HKLM (true) o nel ramo dell'utente (false). Null per le attività pianificate.
    /// </summary>
    public static (string SubKey, bool Machine)? ApprovedKey(StartupLocation l) => l switch
    {
        StartupLocation.RunUser => ("Run", false),
        StartupLocation.RunMachine => ("Run", true),
        StartupLocation.RunMachine32 => ("Run32", true),
        StartupLocation.FolderUser => ("StartupFolder", false),
        StartupLocation.FolderCommon => ("StartupFolder", true),
        _ => null,
    };

    /// <summary>Identificativo stabile di una voce, rimandato dall'app con i comandi.</summary>
    public static string MakeId(StartupLocation location, string name) => $"{location}|{name}";

    public static bool TryParseId(string? id, out StartupLocation location, out string name)
    {
        location = default;
        name = "";
        if (string.IsNullOrEmpty(id)) return false;
        var bar = id.IndexOf('|');
        if (bar <= 0 || bar == id.Length - 1) return false;
        if (!Enum.TryParse(id[..bar], out location) || !Enum.IsDefined(location)) return false;
        name = id[(bar + 1)..];
        return true;
    }
}

/// <summary>
/// Il valore binario che Windows scrive in StartupApproved: 4 byte di stato (pari = attiva, dispari = disattivata)
/// seguiti dall'istante della disattivazione (FILETIME). Disattivare scrive questo segno, non cancella la voce.
/// </summary>
public static class StartupApproved
{
    /// <summary>Senza valore la voce è attiva.</summary>
    public static bool IsEnabled(byte[]? value) => value is not { Length: > 0 } || (value[0] & 1) == 0;

    /// <summary>Quando la voce è stata disattivata, se il valore lo dice.</summary>
    public static DateTimeOffset? DisabledSince(byte[]? value)
    {
        if (IsEnabled(value) || value!.Length < 12) return null;
        var fileTime = BitConverter.ToInt64(value, 4);
        if (fileTime <= 0) return null;
        try
        {
            return DateTimeOffset.FromFileTime(fileTime);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Lo stesso valore che scrive il Task Manager.</summary>
    public static byte[] Make(bool enabled, DateTimeOffset now)
    {
        var value = new byte[12];
        value[0] = enabled ? (byte)2 : (byte)3;
        if (!enabled) BitConverter.GetBytes(now.ToFileTime()).CopyTo(value, 4);
        return value;
    }
}

/// <summary>
/// Stato delle attività di avvio delle app dello Store (StartupTaskState): 0 disattivata, 1 disattivata dall'utente,
/// 2 attiva, 3 disattivata da criteri, 4 attivata da criteri. Il Task Manager scrive 1 e 2.
/// </summary>
public static class PackagedStartup
{
    public const int DisabledByUser = 1, Enabled = 2;

    public static bool IsEnabled(int state) => state is 2 or 4;

    public static bool IsPolicy(int state) => state is 3 or 4;

    public static int ValueFor(bool enabled) => enabled ? Enabled : DisabledByUser;

    /// <summary>"SpotifyAB.SpotifyMusic_zpdnekdrzrea0\\SpotifyStartupTask" → "SpotifyAB.SpotifyMusic".</summary>
    public static string DisplayName(string name)
    {
        var package = name.Split('\\')[0];
        var underscore = package.LastIndexOf('_');
        return underscore > 0 ? package[..underscore] : package;
    }
}
