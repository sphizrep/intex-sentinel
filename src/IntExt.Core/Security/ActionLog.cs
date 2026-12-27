using IntExt.Core.Disks;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using IntExt.Core.Processes;
using IntExt.Core.Programs;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Security;

/// <summary>Chi ha deciso l'azione: l'utente dall'app, lo scudo (blocco automatico o preventivo) o una quota con blocco.</summary>
public enum ActionOrigin { User, Shield, Quota }

/// <summary>Una riga del registro delle azioni. Error = null se è riuscita, altrimenti il motivo del rifiuto o dell'errore.</summary>
public sealed record ActionEntry(DateTimeOffset Time, ActionOrigin Origin, string Action, string Target, string? Error = null);

/// <summary>Che cosa scrivere nel registro per un comando arrivato al servizio.</summary>
public static class ActionDescriber
{
    private const int MaxTarget = 400;

    /// <summary>
    /// Comandi che non leggono soltanto ma non cambiano nulla di delicato: avviano una lettura, scaricano una lista
    /// scelta dall'utente o accendono uno storico. Tutti gli altri finiscono nel registro.
    /// </summary>
    public static bool IsLogged(IpcRequestKind kind) => !PipeClientPolicy.IsReadOnly(kind) && kind is not
        (IpcRequestKind.StartDiskScan or IpcRequestKind.CancelDiskScan or IpcRequestKind.UpdateBlacklists or IpcRequestKind.SetWriteSplit
            // La conferma da sola non cambia nulla: nel registro va il comando confermato, o rifiutato perché manca la conferma.
            // Le conferme rifiutate e il PIN registrato li scrive il servizio (ActionRecorder.RecordConfirmation).
            or IpcRequestKind.PrepareConfirmation or IpcRequestKind.ConfirmAction);

    /// <summary>La riga del registro, o null se il comando non va registrato.</summary>
    /// <param name="processName">Nome del processo indicato dal comando, letto prima di eseguirlo (dopo potrebbe non esserci più).</param>
    public static ActionEntry? Describe(IpcRequest r, string? error, DateTimeOffset now, string? processName = null, Func<string, string>? listName = null)
    {
        if (!IsLogged(r.Kind)) return null;
        var process = $"{processName ?? "processo"} (PID {r.ProcessId})";
        (string action, string? target) = r.Kind switch
        {
            IpcRequestKind.Block => ("Indirizzo bloccato", r.Address),
            IpcRequestKind.Allow => ("Indirizzo consentito o sbloccato", r.Address),
            IpcRequestKind.Shutdown => ("InteX chiuso con «Esci»", "Servizio di InteX Sentinel"),
            IpcRequestKind.AddManualEntry => ("Voce aggiunta alla blacklist", r.Address),
            IpcRequestKind.RemoveManualEntry => ("Voce tolta dalla blacklist", r.Address),
            IpcRequestKind.ImportManualEntries => ("Blacklist importata", Counted.Of(r.Lines?.Count ?? 0, "riga", "righe")),
            IpcRequestKind.SetListPolicy => ("Comportamento di una lista cambiato",
                $"{(r.Text is { } id ? listName?.Invoke(id) ?? id : "?")}: {ModeLabel(r.Mode)}, blocco preventivo {(r.Enabled ? "acceso" : "spento")}"),
            IpcRequestKind.KillProcess => (r.Tree ? "Processo chiuso con i suoi figli" : "Processo chiuso", process),
            IpcRequestKind.SetProcessPriority => ("Priorità di un processo cambiata",
                $"{process}: {(r.Priority is { } p ? ProcessPriorities.Label(p) : "?")}"),
            IpcRequestKind.SetStartupEnabled => (r.Enabled ? "Avvio automatico attivato" : "Avvio automatico disattivato", r.Text),
            IpcRequestKind.ControlService => (r.ServiceAction switch
            {
                ServiceAction.Start => "Servizio avviato",
                ServiceAction.Stop => "Servizio fermato",
                ServiceAction.Restart => "Servizio riavviato",
                _ => "Comando a un servizio",
            }, r.Text),
            IpcRequestKind.SetServiceStartMode => ("Tipo di avvio di un servizio cambiato",
                $"{r.Text}: {(r.StartMode is { } m ? ServiceLabels.Label(m) : "?")}"),
            IpcRequestKind.BlockProgram => ("Programma bloccato in rete", r.Text),
            IpcRequestKind.UnblockProgram => ("Programma sbloccato", r.Text),
            IpcRequestKind.SaveQuota => ("Quota di traffico salvata", r.Quota is { } q ? $"{q.Target}: {ByteFormat.Format(q.LimitBytes)}" : null),
            IpcRequestKind.DeleteQuota => ("Quota di traffico eliminata", r.Text),
            IpcRequestKind.SetHistoryRetention => ("Durata dello storico del traffico cambiata", $"{r.Days} giorni"),
            IpcRequestKind.ClearHistory => ("Storico del traffico cancellato", "Tutto lo storico"),
            IpcRequestKind.SetResourceRetention => ("Durata dello storico di sistema cambiata", $"{r.Days} giorni"),
            IpcRequestKind.ClearResourceHistory => ("Storico di sistema cancellato", "Tutto lo storico"),
            IpcRequestKind.RunCleanup => ("Pulizia dei file eseguita",
                string.Join(", ", (r.Categories ?? []).Select(c => CleanupCatalog.All.FirstOrDefault(x => x.Id == c)?.Name ?? c))),
            IpcRequestKind.DecideProgram => ("Programma segnato «Va bene»", r.Text),
            IpcRequestKind.SetProgramWatch => (r.Enabled ? "Avvisi dei programmi nuovi accesi" : "Avvisi dei programmi nuovi spenti", "Programmi nuovi in rete"),
            IpcRequestKind.StageUpdate => ("Installer di un aggiornamento preparato", r.Text is { } path ? LocalPath.FileName(path) : null),
            _ => (r.Kind.ToString(), r.Address ?? r.Text),
        };
        return new ActionEntry(now, ActionOrigin.User, action, Clean(target), error is null ? null : Clean(error));
    }

    private static string ModeLabel(Blacklists.ListMode? mode) => mode switch
    {
        Blacklists.ListMode.Off => "spenta",
        Blacklists.ListMode.Note => "solo nota",
        Blacklists.ListMode.Alert => "avviso",
        Blacklists.ListMode.AutoBlock => "blocco automatico",
        _ => "?",
    };

    /// <summary>Una riga sola e di lunghezza limitata: i testi arrivano dall'app e non devono poter imitare altre righe.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "—";
        var line = string.Concat(text.Trim().Select(c => char.IsControl(c) ? ' ' : c));
        return line.Length <= MaxTarget ? line : line[..MaxTarget] + "…";
    }
}

/// <summary>
/// Registro delle azioni delicate: un file con una riga JSON per azione, a cui il servizio aggiunge soltanto. Sta nella
/// cartella dati del servizio, che solo gli amministratori possono aprire; l'app lo legge attraverso il servizio e non ha un
/// comando per cancellarlo. Le righe più vecchie di <see cref="KeepFor"/> e oltre <see cref="MaxEntries"/> si tolgono da sole.
/// Thread-safe. Un disco pieno o un file rovinato non fermano mai l'azione: il problema va a <paramref name="onError"/>.
/// </summary>
public sealed class ActionLog(string path, Action<Exception>? onError = null)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(365);
    public const int MaxEntries = 20_000;

    /// <summary>Quante righe si mandano al massimo all'app.</summary>
    public const int ReadLimit = 5_000;

    /// <summary>Quante righe oltre il limite si lasciano accumulare prima di riscrivere il file.</summary>
    private const int Slack = 1_000;

    private readonly Lock _lock = new();
    private List<ActionEntry>? _entries;

    public void Add(ActionEntry entry)
    {
        lock (_lock)
        {
            var entries = Entries(entry.Time);
            entries.Add(entry);
            try
            {
                if (entries.Count > MaxEntries + Slack)
                {
                    entries.RemoveRange(0, entries.Count - MaxEntries);
                    Rewrite(entries);
                }
                else File.AppendAllText(path, IpcProtocol.Serialize(entry) + "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onError?.Invoke(ex);
            }
        }
    }

    /// <summary>Le azioni, la più recente per prima.</summary>
    public IReadOnlyList<ActionEntry> Read(DateTimeOffset now, int limit = ReadLimit)
    {
        lock (_lock) return Entries(now).AsEnumerable().Reverse().Take(limit).ToList();
    }

    private List<ActionEntry> Entries(DateTimeOffset now)
    {
        if (_entries is not null) return _entries;
        var entries = new List<ActionEntry>();
        try
        {
            var total = 0;
            var complete = true;
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                // Un'interruzione a metà scrittura lascia l'ultima riga senza a capo: la prossima non deve attaccarsi a lei.
                complete = text.Length == 0 || text[^1] == '\n';
                foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    total++;
                    if (Parse(line) is { } e && now - e.Time <= KeepFor) entries.Add(e);
                }
            }
            if (entries.Count > MaxEntries) entries.RemoveRange(0, entries.Count - MaxEntries);
            if (entries.Count != total || !complete) Rewrite(entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            onError?.Invoke(ex);
        }
        return _entries = entries;
    }

    private static ActionEntry? Parse(string line)
    {
        try
        {
            var e = IpcProtocol.Deserialize<ActionEntry>(line);
            return e.Action is null || e.Target is null ? null : e;
        }
        catch (System.Text.Json.JsonException)
        {
            return null; // riga rovinata: le altre restano
        }
    }

    private void Rewrite(List<ActionEntry> entries)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, string.Concat(entries.Select(e => IpcProtocol.Serialize(e) + "\n")));
        File.Move(tmp, path, overwrite: true);
    }
}
