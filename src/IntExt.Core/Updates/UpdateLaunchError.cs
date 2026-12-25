namespace IntExt.Core.Updates;

/// <summary>
/// Spiega perché Windows non ha avviato l'installer scaricato (e già verificato). Solo il codice 1223 vuol dire che
/// l'utente ha risposto "No" (o chiuso) la richiesta di amministratore; gli altri codici sono blocchi di Windows,
/// dell'antivirus o del file, e vanno detti come tali.
/// </summary>
public static class UpdateLaunchError
{
    public const int Cancelled = 1223;        // ERROR_CANCELLED: "No" alla finestra di Controllo account utente
    public const int AccessDenied = 5;        // ERROR_ACCESS_DENIED
    public const int SharingViolation = 32;   // ERROR_SHARING_VIOLATION
    public const int VirusInfected = 225;     // ERROR_VIRUS_INFECTED
    public const int VirusDeleted = 226;      // ERROR_VIRUS_DELETED
    public const int BlockedByPolicy = 1260;  // ERROR_ACCESS_DISABLED_BY_POLICY
    public const int AppControlBlocked = 4551; // ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION (Smart App Control / WDAC)

    private const string Manual = " L'installer è già scaricato e verificato: con \"Mostra l'installer scaricato\" puoi avviarlo a mano " +
                                  "con un doppio clic.";

    /// <summary>
    /// Smart App Control attivo: Windows blocca l'installer (firmato con il certificato personale) e risponde con un
    /// codice qualsiasi, anche 1223. Il messaggio lo dice al posto del codice.
    /// </summary>
    public const string SmartAppControlBlocked =
        "Windows ha bloccato l'installer perché Smart App Control è attivo: accetta solo programmi firmati con un certificato " +
        "riconosciuto da Microsoft, e InteX Sentinel è firmato con un certificato personale. Non è un problema del file " +
        "(hash e firma sono verificati). L'aggiornamento parte solo con Smart App Control spento (Sicurezza di Windows › " +
        "Controllo app e browser), ma spegnerlo è una tua scelta: toglie una protezione di Windows contro i programmi " +
        "sconosciuti. Con gli aggiornamenti recenti di Windows 11 si può riaccendere dalle stesse impostazioni; su versioni " +
        "non aggiornate può servire reimpostare il PC.";

    public static string Describe(int code, string message, bool smartAppControlOn = false)
    {
        if (smartAppControlOn) return SmartAppControlBlocked;
        var reason = code switch
        {
            Cancelled => "Installazione annullata: alla richiesta di Windows per il permesso di amministratore è stato risposto " +
                         "\"No\" (o la finestra è stata chiusa). Puoi riprovare quando vuoi.",
            VirusInfected or VirusDeleted => "L'antivirus ha bloccato l'avvio dell'installer.",
            BlockedByPolicy or AppControlBlocked => "Un criterio di Windows (per esempio Smart App Control) ha bloccato l'avvio dell'installer.",
            AccessDenied => "Windows ha negato l'avvio dell'installer (accesso negato): spesso è l'antivirus.",
            SharingViolation => "L'installer è in uso da un altro programma (spesso l'antivirus che lo sta analizzando): riprova tra qualche secondo.",
            _ => "Windows non ha avviato l'installer.",
        };
        var detail = code == Cancelled ? "" : $" (codice {code}: {message.Trim().TrimEnd('.')}).";
        return reason + detail + (code == Cancelled ? "" : Manual);
    }
}
