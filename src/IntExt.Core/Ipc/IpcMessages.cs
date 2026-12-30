namespace IntExt.Core.Ipc;

/// <summary>Richieste dall'app utente al servizio. Una richiesta e una risposta per riga JSON.</summary>
public enum IpcRequestKind
{
    /// <summary>Stato attuale: connessioni, traffico per programma, alert, liste.</summary>
    GetSnapshot,

    /// <summary>Blocca una destinazione (crea la regola firewall) e la segna come Vagliata.</summary>
    Block,

    /// <summary>Consenti una destinazione (rimuove l'eventuale regola) e la segna come Vagliata.</summary>
    Allow,

    /// <summary>"Esci" dal menu dell'icona: il servizio si ferma.</summary>
    Shutdown,

    /// <summary>Tentativi verso una destinazione bloccata (Address), per la finestra Dettagli.</summary>
    GetBlockedAttempts,

    /// <summary>Voci delle blacklist che corrispondono alla ricerca (Text) e indirizzi aggiunti a mano.</summary>
    GetBlacklistEntries,

    /// <summary>Aggiunge un IP o prefisso (Address) alla blacklist manuale, con una nota facoltativa (Text).</summary>
    AddManualEntry,

    /// <summary>Toglie un IP o prefisso (Address) dalla blacklist manuale.</summary>
    RemoveManualEntry,

    /// <summary>Regole del Firewall di Windows create dall'app (gruppo IntExtMonitor), per la pagina Gestione rete.</summary>
    GetFirewallRules,

    /// <summary>Temperature, ventole e carichi letti dai sensori dell'hardware (pagina Sensori).</summary>
    GetSensors,

    /// <summary>Elenco dei processi con CPU, memoria, disco e rete (pagina Sistema · Processi).</summary>
    GetProcesses,

    /// <summary>Chiude un processo (ProcessId + ProcessStart); con Tree anche tutti i suoi discendenti.</summary>
    KillProcess,

    /// <summary>Cambia la priorità (Priority) di un processo (ProcessId + ProcessStart).</summary>
    SetProcessPriority,

    /// <summary>Programmi all'avvio: chiavi Run, cartelle Esecuzione automatica, attività all'accesso (pagina Avvio e servizi).</summary>
    GetStartupEntries,

    /// <summary>Attiva o disattiva (Enabled) la voce di avvio con identificativo Text.</summary>
    SetStartupEnabled,

    /// <summary>Servizi di Windows con stato e tipo di avvio.</summary>
    GetServices,

    /// <summary>Avvia, arresta o riavvia (ServiceAction) il servizio di nome Text.</summary>
    ControlService,

    /// <summary>Cambia il tipo di avvio (StartMode) del servizio di nome Text.</summary>
    SetServiceStartMode,

    /// <summary>Rete avanzata: programmi bloccati, quote con il loro stato, avvisi delle quote, impostazioni dello storico.</summary>
    GetNetControl,

    /// <summary>Blocca nel firewall il programma Text (percorso completo) nelle direzioni Direction.</summary>
    BlockProgram,

    /// <summary>Toglie le regole firewall dell'app per il programma Text.</summary>
    UnblockProgram,

    /// <summary>Crea o modifica una quota (Quota).</summary>
    SaveQuota,

    /// <summary>Elimina la quota con identificativo Text (e l'eventuale blocco che aveva creato).</summary>
    DeleteQuota,

    /// <summary>Report dello storico tra From e To (ReportKind), facoltativamente di un solo programma (Text).</summary>
    GetHistoryReport,

    /// <summary>Cambia i giorni di storico conservati (Days).</summary>
    SetHistoryRetention,

    /// <summary>Cancella tutto lo storico del traffico.</summary>
    ClearHistory,

    /// <summary>Dischi e salute: volumi con lo spazio e dischi fisici con i dati SMART.</summary>
    GetDisks,

    /// <summary>Avvia l'analisi dello spazio del volume Text (es. "C:\"); ne parte una sola alla volta.</summary>
    StartDiskScan,

    /// <summary>Stato dell'analisi in corso o finita, con il contenuto della cartella Text (relativa alla radice).</summary>
    GetDiskScan,

    /// <summary>Ferma l'analisi in corso.</summary>
    CancelDiskScan,

    /// <summary>Anteprima della pulizia delle categorie Categories eseguite dal servizio. Non cancella nulla.</summary>
    GetCleanupPreview,

    /// <summary>Esegue la pulizia dell'anteprima Text, solo per le categorie Categories confermate dall'utente.</summary>
    RunCleanup,

    /// <summary>Storico di sistema e delle app tra From e To a intervalli di BucketSeconds; Text = chiave di un'app per i suoi punti.</summary>
    GetResourceHistory,

    /// <summary>Cambia i giorni di storico di sistema conservati (Days).</summary>
    SetResourceRetention,

    /// <summary>Cancella tutto lo storico di sistema e delle app.</summary>
    ClearResourceHistory,

    /// <summary>
    /// App che leggono e scrivono su ogni disco (Dischi · Salute). Enabled = true avvia o tiene acceso l'ascolto ETW e dà i totali;
    /// false lo ferma subito (scheda chiusa). Senza richieste per 60 secondi si ferma da solo.
    /// </summary>
    GetDiskActivity,

    /// <summary>Stato dello storico delle scritture temporanee e permanenti (acceso, in funzione, problema).</summary>
    GetWriteSplit,

    /// <summary>
    /// Accende (Enabled = true) o spegne lo storico delle scritture temporanee e permanenti: ascolto ETW continuo e leggero
    /// del disco, anche con l'app chiusa. La scelta resta salvata nel servizio.
    /// </summary>
    SetWriteSplit,

    /// <summary>Scudo: cambia il comportamento (Mode) della lista Text e il suo blocco preventivo (Enabled).</summary>
    SetListPolicy,

    /// <summary>Importa nella blacklist manuale le righe Lines (IP, prefissi o domini, nota dopo "#").</summary>
    ImportManualEntries,

    /// <summary>
    /// Scarica adesso la lista Text (null = tutte quelle accese). Dalla 0.20.0 è l'unico modo di aggiornare le blacklist:
    /// nessun download automatico. La risposta arriva subito; l'avanzamento si legge nella fotografia (BlacklistStatusDto.Updating).
    /// </summary>
    UpdateBlacklists,

    /// <summary>Programmi nuovi in rete (1.1.0): elenco dei programmi conosciuti, con firma e decisione, e avvisi.</summary>
    GetProgramWatch,

    /// <summary>«Va bene» (Decision = Known) su un programma (Text = percorso). Il blocco passa da BlockProgram.</summary>
    DecideProgram,

    /// <summary>Accende (Enabled = true) o spegne gli avvisi dei programmi nuovi in rete. La prima accensione riempie l'elenco dallo storico.</summary>
    SetProgramWatch,

    /// <summary>
    /// Copia l'installer già scaricato e verificato (Text = percorso, Sha256 = impronta) nella cartella protetta del programma,
    /// ricontrolla hash e firma e risponde con il percorso da avviare (StagedInstaller). Non lo avvia.
    /// </summary>
    StageUpdate,

    /// <summary>Registro delle azioni delicate (blocchi, sblocchi, servizi, processi…), la più recente per prima. Si può solo leggere.</summary>
    GetActionLog,

    /// <summary>
    /// L'app sta per mandare i comandi Planned: la risposta (Confirmation) dice se serve la conferma con il PIN di Windows e dà
    /// il numero casuale da firmare. Non esegue nulla.
    /// </summary>
    PrepareConfirmation,

    /// <summary>Conferma i comandi preparati: Text = numero casuale, Signature = firma fatta da Windows (null se ha approvato un amministratore).</summary>
    ConfirmAction,
}

public sealed record IpcRequest(IpcRequestKind Kind, string? Address = null, string? Text = null)
{
    /// <summary>Processo a cui si riferisce il comando.</summary>
    public int? ProcessId { get; init; }

    /// <summary>Istante di avvio del processo (CreateTime): evita di colpire un altro processo che ha riusato il PID.</summary>
    public long? ProcessStart { get; init; }

    /// <summary>KillProcess: chiude anche i processi figli.</summary>
    public bool Tree { get; init; }

    public IntExt.Core.Processes.ProcessPriority? Priority { get; init; }

    /// <summary>SetStartupEnabled: attiva (true) o disattiva la voce.</summary>
    public bool Enabled { get; init; }

    public IntExt.Core.SystemServices.ServiceAction? ServiceAction { get; init; }
    public IntExt.Core.SystemServices.ServiceStartMode? StartMode { get; init; }

    public IntExt.Core.NetControl.BlockDirection? Direction { get; init; }
    public IntExt.Core.NetControl.QuotaDto? Quota { get; init; }
    public DateTimeOffset? From { get; init; }
    public DateTimeOffset? To { get; init; }
    public IntExt.Core.NetControl.ReportKind? ReportKind { get; init; }

    /// <summary>GetHistoryReport: chiede anche i totali per destinazione e programma (mappa delle connessioni).</summary>
    public bool Pairs { get; init; }
    public int? Days { get; init; }

    /// <summary>GetCleanupPreview / RunCleanup: identificativi delle categorie di pulizia (vedi CleanupCatalog).</summary>
    public IReadOnlyList<string>? Categories { get; init; }

    /// <summary>GetResourceHistory: secondi di ogni punto del grafico.</summary>
    public int? BucketSeconds { get; init; }

    /// <summary>SetListPolicy: comportamento scelto per la lista.</summary>
    public IntExt.Core.Blacklists.ListMode? Mode { get; init; }

    /// <summary>ImportManualEntries: righe del file da importare.</summary>
    public IReadOnlyList<string>? Lines { get; init; }

    /// <summary>DecideProgram: decisione sul programma.</summary>
    public IntExt.Core.Programs.ProgramDecision? Decision { get; init; }

    /// <summary>PrepareConfirmation: i comandi da confermare, identici a come verranno mandati.</summary>
    public IReadOnlyList<IpcRequest>? Planned { get; init; }

    /// <summary>ConfirmAction: firma del numero casuale fatta con la chiave protetta dal PIN di Windows.</summary>
    public byte[]? Signature { get; init; }

    /// <summary>GetSnapshot: lingua dell'app ("it", "en"). Il servizio scrive in questa lingua gli avvisi e gli errori che l'app mostra.</summary>
    public string? Language { get; init; }

    /// <summary>StageUpdate: impronta dell'installer verificato dall'app.</summary>
    public string? Sha256 { get; init; }
}

public sealed record IpcResponse(bool Ok, string? Error = null, Snapshot? Snapshot = null)
{
    public IReadOnlyList<BlockedAttemptDto>? Attempts { get; init; }
    public BlacklistBrowseResult? Browse { get; init; }
    public IReadOnlyList<ManualEntryDto>? ManualEntries { get; init; }
    public IReadOnlyList<FirewallRuleDto>? FirewallRules { get; init; }
    public SensorsDto? Sensors { get; init; }
    public ProcessesDto? Processes { get; init; }
    public StartupDto? Startup { get; init; }
    public ServicesDto? Services { get; init; }
    public IntExt.Core.NetControl.NetControlDto? NetControl { get; init; }
    public IntExt.Core.NetControl.HistoryReportDto? HistoryReport { get; init; }
    public IntExt.Core.Disks.DisksDto? Disks { get; init; }
    public IntExt.Core.Disks.DiskScanDto? DiskScan { get; init; }
    public IntExt.Core.Disks.CleanupPlanDto? CleanupPlan { get; init; }
    public IReadOnlyList<IntExt.Core.Disks.CleanupResultDto>? CleanupResults { get; init; }
    public IntExt.Core.Resources.ResourceHistoryDto? ResourceHistory { get; init; }
    public IntExt.Core.Disks.DiskActivityDto? DiskActivity { get; init; }
    public IntExt.Core.Resources.WriteSplitStatusDto? WriteSplit { get; init; }
    public ManualImportDto? Import { get; init; }
    public IntExt.Core.Programs.ProgramWatchDto? ProgramWatch { get; init; }

    /// <summary>PrepareConfirmation: serve una conferma?</summary>
    public IntExt.Core.Security.ConfirmationChallenge? Confirmation { get; init; }

    /// <summary>ConfirmAction: la firma non corrisponde alla chiave registrata (per esempio il PIN di Windows è stato reimpostato).</summary>
    public bool? SignatureRefused { get; init; }

    /// <summary>GetActionLog: le azioni registrate dal servizio.</summary>
    public IReadOnlyList<IntExt.Core.Security.ActionEntry>? Actions { get; init; }

    /// <summary>StageUpdate: copia protetta dell'installer, da avviare.</summary>
    public string? StagedInstaller { get; init; }

    public static IpcResponse Success(Snapshot? snapshot = null) => new(true, null, snapshot);
    public static IpcResponse Failure(string error) => new(false, error);
}

public sealed record Snapshot(
    DateTimeOffset Time,
    bool Elevated,
    bool TrafficCountersAvailable,
    IReadOnlyList<ConnectionDto> Connections,
    IReadOnlyList<ProgramTrafficDto> Programs,
    IReadOnlyList<AlertDto> Alerts,
    IReadOnlyList<VettedDto> Vetted,
    IReadOnlyList<BlacklistStatusDto> Blacklists)
{
    /// <summary>
    /// Quando è partito il servizio: sempre lo stesso valore finché non si riavvia. Null se la fotografia non viene dal servizio.
    /// </summary>
    public DateTimeOffset? ServiceStartedAt { get; init; }

    /// <summary>Eventi di rete ETW ricevuti dall'avvio del servizio (diagnostica).</summary>
    public long EtwEventCount { get; init; }

    /// <summary>Di cui UDP, e la fonte ETW in uso (diagnostica).</summary>
    public long EtwUdpEventCount { get; init; }
    public string? EtwSource { get; init; }
    public long EtwRawEventCount { get; init; }
    public string? EtwDiagnostics { get; init; }

    /// <summary>Tentativi verso destinazioni bloccate: in totale e nelle ultime 24 ore.</summary>
    public long BlockedAttemptsTotal { get; init; }
    public long BlockedAttemptsLastDay { get; init; }

    /// <summary>Null se il conteggio dei tentativi bloccati funziona, altrimenti il motivo.</summary>
    public string? BlockCounterProblem { get; init; }

    /// <summary>
    /// Null se i blocchi funzionano; altrimenti perché le destinazioni Bloccate possono ancora essere raggiunte
    /// (firewall di un altro prodotto al posto di quello di Windows, firewall spento, connessione passata nonostante la regola).
    /// </summary>
    public string? ShieldWarning { get; init; }

    /// <summary>Vero se nessun blocco è in vigore (Firewall di Windows sostituito o spento e blocco diretto dell'app non attivo).</summary>
    public bool BlockingIneffective { get; init; }

    /// <summary>Informazione: un altro firewall ha sostituito quello di Windows e i blocchi li applica l'app con i suoi filtri.</summary>
    public string? FirewallNote { get; init; }

    /// <summary>Ultimi avvisi delle quote di traffico (il più nuovo per primo), per le notifiche dell'app.</summary>
    public IReadOnlyList<IntExt.Core.NetControl.QuotaEventDto> QuotaEvents { get; init; } = [];

    /// <summary>Ultimi avvisi «Programmi nuovi in rete» (il più nuovo per primo), per notifiche e centro avvisi.</summary>
    public IReadOnlyList<IntExt.Core.Programs.ProgramAlertDto> ProgramAlerts { get; init; } = [];

    /// <summary>Avvisi dei programmi nuovi in rete accesi (Impostazioni › Avvisi e soglie). Null = servizio precedente alla 1.1.0.</summary>
    public bool? ProgramWatchEnabled { get; init; }

    /// <summary>Ultima volta che la chiave del PIN di Windows per le conferme è stata sostituita con un'altra; null se mai.</summary>
    public DateTimeOffset? ConfirmationKeyChangedAt { get; init; }
}

public sealed record ConnectionDto(
    string Protocol,
    string LocalAddress,
    int LocalPort,
    string RemoteAddress,
    int RemotePort,
    string State,
    int ProcessId,
    string ProcessName,
    string? ProcessPath,
    string? Host,
    long BytesSent,
    long BytesReceived,
    IReadOnlyList<string> Blacklists);

public sealed record ProgramTrafficDto(string ProcessName, string? ProcessPath, long BytesSent, long BytesReceived, int Connections)
{
    /// <summary>Per un gruppo di programmi con lo stesso nome (lo crea l'app, vedi ProgramGroups): quante voci e quali percorsi.</summary>
    public string? GroupNote { get; init; }
}

public enum VettedStatus { Pending, Blocked, Allowed }

/// <summary>Come è nato un alert.</summary>
public enum AlertKind
{
    /// <summary>Connessione verso una destinazione in blacklist: l'utente sceglie Blocca o Consenti.</summary>
    Connection,

    /// <summary>Blocco automatico: la lista ha "Blocco automatico", il servizio ha già bloccato.</summary>
    AutoBlocked,

    /// <summary>Blocco preventivo di un dominio: il DNS ha risposto per un dominio in lista e l'IP è stato bloccato prima della connessione.</summary>
    PreventiveBlocked,

    /// <summary>Controllo retroattivo: una destinazione contattata in passato è entrata in una lista aggiornata.</summary>
    Retroactive,
}

public sealed record AlertDto(
    long Id,
    DateTimeOffset Time,
    string ProcessName,
    string? ProcessPath,
    string RemoteAddress,
    int RemotePort,
    string? Host,
    IReadOnlyList<string> Blacklists,
    VettedStatus Status)
{
    public AlertKind Kind { get; init; } = AlertKind.Connection;

    /// <summary>Dominio della lista che ha fatto scattare l'alert (liste di domini), altrimenti null.</summary>
    public string? Domain { get; init; }

    /// <summary>Alert retroattivo: ultima volta che il PC ha contattato la destinazione.</summary>
    public DateTimeOffset? LastContact { get; init; }

    /// <summary>Lista in blocco automatico o preventivo, ma lo scudo ha scelto di avvisare soltanto: il motivo.</summary>
    public IntExt.Core.Blacklists.NotBlockedReason? NotBlocked { get; init; }

    /// <summary>Quando scade il blocco automatico se l'utente non lo conferma; null se non scade.</summary>
    public DateTimeOffset? BlockedUntil { get; init; }

    /// <summary>Il blocco automatico è scaduto: la destinazione non è più bloccata.</summary>
    public bool Expired { get; init; }
}

public sealed record VettedDto(
    string Address,
    VettedStatus Status,
    DateTimeOffset DecidedAt,
    string? Host,
    string? LastProcessName,
    IReadOnlyList<string> Blacklists)
{
    /// <summary>Tentativi di comunicare con questa destinazione mentre era bloccata.</summary>
    public long BlockedAttempts { get; init; }
    public DateTimeOffset? LastBlockedAttempt { get; init; }

    /// <summary>
    /// True se la destinazione è stata sbloccata dopo un blocco: resta nelle Vagliate come Consentita,
    /// ma alla prossima connessione torna l'alert (il nascondimento vale solo finché è bloccata).
    /// Consenti premuto su un alert lo rimette a false.
    /// </summary>
    public bool AlertAgain { get; init; }

    /// <summary>Blocco automatico nato da un dominio segnalato: quando scade se l'utente non lo conferma. Null = non scade.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Il dominio della lista da cui è nato il blocco automatico.</summary>
    public string? Domain { get; init; }
}

public sealed record BlacklistStatusDto(string Name, int Ranges, DateTimeOffset? LastUpdate)
{
    /// <summary>Identificativo della lista (per SetListPolicy); null nelle versioni del servizio precedenti alla fase 3.</summary>
    public string? Id { get; init; }
    public IntExt.Core.Blacklists.BlacklistKind Kind { get; init; }
    public string? Category { get; init; }
    public string? Reliability { get; init; }
    public string? Description { get; init; }
    public IntExt.Core.Blacklists.ListMode Mode { get; init; } = IntExt.Core.Blacklists.ListMode.Alert;
    public bool Preventive { get; init; }

    /// <summary>Regole del firewall del blocco preventivo attive per questa lista (uscita + entrata).</summary>
    public int PreventiveRules { get; init; }

    /// <summary>Null se il blocco preventivo è applicato, altrimenti il motivo per cui non lo è.</summary>
    public string? PreventiveProblem { get; init; }

    /// <summary>Download chiesto con "Aggiorna" in corso o in coda.</summary>
    public bool Updating { get; init; }

    /// <summary>Errore dell'ultimo "Aggiorna" (la copia precedente resta valida); null se è andato bene.</summary>
    public string? UpdateError { get; init; }
}

/// <summary>Esito di un'importazione nella blacklist manuale.</summary>
public sealed record ManualImportDto(int Added, int Duplicates, int Rejected, IReadOnlyList<string> Errors);

/// <summary>Un tentativo di comunicare con una destinazione bloccata, fermato dal firewall.</summary>
public sealed record BlockedAttemptDto(
    DateTimeOffset Time,
    string Address,
    int RemotePort,
    int LocalPort,
    string? Program);

public sealed record BlacklistEntryDto(string ListId, string ListName, string Range);

public sealed record BlacklistBrowseResult(IReadOnlyList<BlacklistEntryDto> Entries, int Total);

public sealed record ManualEntryDto(string Range, string? Note, DateTimeOffset AddedAt);

/// <summary>Una regola del Firewall di Windows creata dall'app.</summary>
public sealed record FirewallRuleDto(string Name, bool Outbound, string RemoteAddresses, bool Enabled, bool Blocks)
{
    /// <summary>Programma a cui si applica la regola (regole per programma), altrimenti null.</summary>
    public string? Program { get; init; }
}

/// <summary>Un sensore: Kind è "Temperatura" (°C), "Ventola" (RPM) o "Controllo ventola" (%).</summary>
public sealed record SensorDto(string Hardware, string HardwareType, string Name, string Kind, float? Value, float? Min, float? Max);

/// <summary>Letture dei sensori; DriverInstalled dice se il driver PawnIO (CPU, scheda madre, ventole) è presente.</summary>
public sealed record SensorsDto(DateTimeOffset Time, bool DriverInstalled, IReadOnlyList<SensorDto> Sensors, string? Error)
{
    /// <summary>"Consumo stimato" in watt (somma di CPU e scheda video, vedi PowerEstimate); null se nessun sensore di potenza.</summary>
    public double? PowerWatts { get; init; }
}

/// <summary>
/// Un processo per la pagina Processi. CreateTime è l'istante di avvio in unità Windows (FILETIME):
/// va rimandato con i comandi, per essere sicuri di colpire lo stesso processo.
/// CPU in % di tutto il processore; disco e rete in byte al secondo.
/// </summary>
public sealed record ProcessDto(
    int ProcessId,
    int ParentProcessId,
    string Name,
    string? Path,
    string? User,
    long CreateTime,
    double CpuPercent,
    long WorkingSet,
    long PrivateBytes,
    double DiskReadPerSecond,
    double DiskWritePerSecond,
    double NetSentPerSecond,
    double NetReceivedPerSecond,
    int Connections,
    IntExt.Core.Processes.ProcessPriority Priority,
    int Threads,
    int Handles)
{
    /// <summary>Null se il processo si può chiudere o modificare, altrimenti il motivo.</summary>
    public string? ProtectedReason { get; init; }
}

/// <summary>Risposta a GetProcesses. NetworkAvailable è falso se i byte per connessione non sono misurabili.</summary>
public sealed record ProcessesDto(DateTimeOffset Time, int LogicalProcessors, bool NetworkAvailable, IReadOnlyList<ProcessDto> Processes);
