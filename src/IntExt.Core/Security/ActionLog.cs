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
        var process = $"{processName ?? L.T("action-log.process")} (PID {r.ProcessId})";
        (string action, string? target) = r.Kind switch
        {
            IpcRequestKind.Block => (L.T("action-log.address-blocked"), r.Address),
            IpcRequestKind.Allow => (L.T("action-log.address-allowed-or-unblocked"), r.Address),
            IpcRequestKind.Shutdown => (L.T("action-log.intex-closed-with-exit"), L.T("action-log.intex-sentinel-service")),
            IpcRequestKind.AddManualEntry => (L.T("action-log.entry-added-to-blacklist"), r.Address),
            IpcRequestKind.RemoveManualEntry => (L.T("action-log.entry-removed-from-blacklist"), r.Address),
            IpcRequestKind.ImportManualEntries => (L.T("action-log.blacklist-imported"), L.N("action-log.line", r.Lines?.Count ?? 0)),
            IpcRequestKind.SetListPolicy => (L.T("action-log.list-behaviour-changed"),
                L.T("action-log.preventive-blocking", r.Text is { } id ? listName?.Invoke(id) ?? id : "?", ModeLabel(r.Mode), r.Enabled ? L.T("action-log.on") : L.T("action-log.off"))),
            IpcRequestKind.KillProcess => (r.Tree ? L.T("action-log.process-and-its-children-closed") : L.T("action-log.process-closed"), process),
            IpcRequestKind.SetProcessPriority => (L.T("action-log.process-priority-changed"),
                $"{process}: {(r.Priority is { } p ? ProcessPriorities.Label(p) : "?")}"),
            IpcRequestKind.SetStartupEnabled => (r.Enabled ? L.T("action-log.automatic-start-turned-on") : L.T("action-log.automatic-start-turned-off"), r.Text),
            IpcRequestKind.ControlService => (r.ServiceAction switch
            {
                ServiceAction.Start => L.T("action-log.service-started"),
                ServiceAction.Stop => L.T("action-log.service-stopped"),
                ServiceAction.Restart => L.T("action-log.service-restarted"),
                _ => L.T("action-log.service-command"),
            }, r.Text),
            IpcRequestKind.SetServiceStartMode => (L.T("action-log.service-startup-type-changed"),
                $"{r.Text}: {(r.StartMode is { } m ? ServiceLabels.Label(m) : "?")}"),
            IpcRequestKind.BlockProgram => (L.T("action-log.program-blocked-on-network"), r.Text),
            IpcRequestKind.UnblockProgram => (L.T("action-log.program-unblocked"), r.Text),
            IpcRequestKind.SaveQuota => (L.T("action-log.data-limit-saved"), r.Quota is { } q ? $"{q.Target}: {ByteFormat.Format(q.LimitBytes)}" : null),
            IpcRequestKind.DeleteQuota => (L.T("action-log.data-limit-deleted"), r.Text),
            IpcRequestKind.SetHistoryRetention => (L.T("action-log.traffic-history-length-changed"), L.T("action-log.days", r.Days)),
            IpcRequestKind.ClearHistory => (L.T("action-log.traffic-history-cleared"), L.T("action-log.whole-history")),
            IpcRequestKind.SetResourceRetention => (L.T("action-log.system-history-length-changed"), L.T("action-log.days", r.Days)),
            IpcRequestKind.ClearResourceHistory => (L.T("action-log.system-history-cleared"), L.T("action-log.whole-history")),
            IpcRequestKind.RunCleanup => (L.T("action-log.file-clean-up-run"),
                string.Join(", ", (r.Categories ?? []).Select(c => CleanupCatalog.All.FirstOrDefault(x => x.Id == c)?.Name ?? c))),
            IpcRequestKind.DecideProgram => (L.T("action-log.program-marked-as-fine"), r.Text),
            IpcRequestKind.SetProgramWatch => (r.Enabled ? L.T("action-log.new-program-alerts-turned-on") : L.T("action-log.new-program-alerts-turned-off"), L.T("action-log.new-programs-on-network")),
            IpcRequestKind.StageUpdate => (L.T("action-log.update-installer-prepared"), r.Text is { } path ? LocalPath.FileName(path) : null),
            _ => (r.Kind.ToString(), r.Address ?? r.Text),
        };
        return new ActionEntry(now, ActionOrigin.User, action, Clean(target), error is null ? null : Clean(error));
    }

    private static string ModeLabel(Blacklists.ListMode? mode) => mode switch
    {
        Blacklists.ListMode.Off => L.T("action-log.off-2"),
        Blacklists.ListMode.Note => L.T("action-log.note-only"),
        Blacklists.ListMode.Alert => L.T("action-log.alert"),
        Blacklists.ListMode.AutoBlock => L.T("action-log.automatic-blocking"),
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
