namespace IntExt.Core.Ipc;

/// <summary>
/// Chi può dare comandi al servizio sulla named pipe. La pipe è già limitata all'utente che ha installato l'app,
/// ma qualsiasi programma avviato da quell'utente potrebbe aprirla: per questo il servizio accetta solo
/// l'eseguibile ufficiale di InteX Sentinel, cioè lo stesso file da cui gira il servizio (app e servizio sono
/// lo stesso IntExtMonitor.exe), installato in una cartella che solo gli amministratori possono modificare.
/// </summary>
public static class PipeClientPolicy
{
    /// <summary>Comandi che leggono soltanto: consentiti anche se l'installazione non è protetta.</summary>
    public static bool IsReadOnly(IpcRequestKind kind) => kind is
        IpcRequestKind.GetSnapshot or IpcRequestKind.GetBlockedAttempts or IpcRequestKind.GetBlacklistEntries
        or IpcRequestKind.GetFirewallRules or IpcRequestKind.GetSensors or IpcRequestKind.GetProcesses
        or IpcRequestKind.GetStartupEntries or IpcRequestKind.GetServices
        or IpcRequestKind.GetNetControl or IpcRequestKind.GetHistoryReport
        // Dischi: dati SMART, stato dell'analisi e anteprima della pulizia leggono soltanto. Avviare un'analisi e pulire no.
        or IpcRequestKind.GetDisks or IpcRequestKind.GetDiskScan or IpcRequestKind.GetCleanupPreview
        // Storico di sistema e attività dei dischi per app: leggono soltanto (l'ascolto ETW dei dischi non cambia nulla sul PC).
        // Cambiare la conservazione e cancellare lo storico no.
        or IpcRequestKind.GetResourceHistory or IpcRequestKind.GetDiskActivity or IpcRequestKind.GetWriteSplit
        // Programmi nuovi in rete: l'elenco dei programmi conosciuti si legge soltanto. «Va bene» e accendere/spegnere no.
        or IpcRequestKind.GetProgramWatch
        // Registro delle azioni: non esiste un comando per cambiarlo o cancellarlo.
        or IpcRequestKind.GetActionLog;

    /// <summary>
    /// Null se il programma all'altro capo della pipe è InteX Sentinel, altrimenti il motivo del rifiuto.
    /// </summary>
    /// <param name="clientPath">Percorso dell'eseguibile del client (null se non leggibile).</param>
    /// <param name="servicePath">Percorso dell'eseguibile del servizio.</param>
    /// <remarks>
    /// Basta il percorso: se qualcuno rinominasse l'eseguibile per metterne un altro al suo posto, Windows riporterebbe
    /// per il servizio il nuovo nome del file originale e i due percorsi non coinciderebbero più.
    /// </remarks>
    public static string? CheckClient(string? clientPath, string? servicePath)
    {
        if (servicePath is null) return L.T("pipe-client-policy.services-path-cant-be-read");
        if (clientPath is null) return L.T("pipe-client-policy.programs-path-cant-be-read");
        if (!string.Equals(Normalize(clientPath), Normalize(servicePath), StringComparison.OrdinalIgnoreCase))
            return L.T("pipe-client-policy.program-not-authorised", clientPath);
        return null;
    }

    /// <summary>
    /// Null se il comando si può eseguire. Con un'installazione non protetta (cartella modificabile da utenti normali)
    /// chiunque potrebbe sostituire l'eseguibile: in quel caso solo i comandi di lettura.
    /// </summary>
    public static string? CheckCommand(IpcRequestKind kind, string? installProblem) =>
        // Shutdown ferma solo il servizio e chiede comunque la conferma: deve restare possibile anche qui, con i due comandi
        // che servono a confermare.
        installProblem is null || IsReadOnly(kind)
            || kind is IpcRequestKind.Shutdown or IpcRequestKind.PrepareConfirmation or IpcRequestKind.ConfirmAction
            ? null
            : L.T("pipe-client-policy.command-refused-for-security-reinstall-intex", installProblem);

    private static string Normalize(string path)
    {
        var p = path.Replace('/', '\\');
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
        return p.TrimEnd('\\');
    }
}

/// <summary>
/// Controllo opposto, fatto dall'app: all'altro capo della pipe deve esserci il vero servizio. Un programma avviato
/// dall'utente potrebbe fermare il servizio e creare una pipe con lo stesso nome per mostrare alla dashboard dati finti
/// (nessun alert, nessuna connessione sospetta). Il servizio vero gira nella sessione 0 di Windows, riservata ai
/// servizi: nessun programma avviato da un utente può starci.
/// </summary>
public static class PipeServerPolicy
{
    /// <summary>Null se il server della pipe è accettabile, altrimenti il motivo.</summary>
    /// <param name="serverSessionId">Sessione di Windows del processo che ha creato la pipe (null se non si riesce a leggerla).</param>
    /// <param name="serviceRegistered">Il servizio InteX Sentinel è installato su questo PC.</param>
    public static string? Check(int? serverSessionId, bool serviceRegistered)
    {
        // Senza servizio installato (prove da terminale con --service) non c'è nulla da impersonare.
        if (!serviceRegistered) return null;
        if (serverSessionId is null) return L.T("pipe-client-policy.services-process-cant-be-identified");
        return serverSessionId == 0 ? null : L.T("pipe-client-policy.pipe-doesnt-belong-to-windows-service", serverSessionId);
    }
}
