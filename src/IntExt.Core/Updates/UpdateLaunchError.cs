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

    private static string Manual => L.T("update-launch-error.installer-has-already-been-downloaded-and");

    /// <summary>
    /// Smart App Control attivo: Windows blocca l'installer (firmato con il certificato personale) e risponde con un
    /// codice qualsiasi, anche 1223. Il messaggio lo dice al posto del codice.
    /// </summary>
    public static string SmartAppControlBlocked =>
        L.T("update-launch-error.windows-blocked-installer-because-smart-app");

    public static string Describe(int code, string message, bool smartAppControlOn = false)
    {
        if (smartAppControlOn) return SmartAppControlBlocked;
        var reason = code switch
        {
            Cancelled => L.T("update-launch-error.installation-cancelled-windows-request-for-administrator"),
            VirusInfected or VirusDeleted => L.T("update-launch-error.your-antivirus-blocked-installer"),
            BlockedByPolicy or AppControlBlocked => L.T("update-launch-error.windows-policy-smart-app-control-for"),
            AccessDenied => L.T("update-launch-error.windows-refused-to-start-installer-access"),
            SharingViolation => L.T("update-launch-error.another-program-is-using-installer-often"),
            _ => L.T("update-launch-error.windows-didnt-start-installer"),
        };
        var detail = code == Cancelled ? "" : L.T("update-launch-error.code", code, message.Trim().TrimEnd('.'));
        return reason + detail + (code == Cancelled ? "" : Manual);
    }
}
