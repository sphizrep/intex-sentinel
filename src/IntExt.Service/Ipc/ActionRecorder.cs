using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Ipc;

/// <summary>
/// Scrive nel registro delle azioni (%ProgramData%\IntExtMonitor\actions.log, leggibile solo dagli amministratori) ogni
/// comando delicato arrivato al servizio, riuscito o rifiutato, le conferme rifiutate, il PIN registrato e i blocchi decisi dallo Scudo o da una quota.
/// </summary>
public sealed class ActionRecorder(DataPaths paths, IReadOnlyList<BlacklistSource> sources, ILogger<ActionRecorder> logger)
{
    public const string FileName = "actions.log";

    private readonly ActionLog _log = new(Path.Combine(paths.Root, FileName),
        ex => logger.LogError(ex, "Registro delle azioni non aggiornato"));

    public IReadOnlyList<ActionEntry> Read() => _log.Read(DateTimeOffset.Now);

    /// <summary>Nome del processo a cui si riferisce il comando, da leggere prima di eseguirlo.</summary>
    public static string? ProcessNameOf(IpcRequest request)
    {
        if (request.ProcessId is not { } pid || !ActionDescriber.IsLogged(request.Kind)) return null;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null; // già chiuso
        }
    }

    public void Record(IpcRequest request, IpcResponse response, string? processName)
    {
        var error = response.Ok ? null : response.Error ?? L.T("action-recorder.failed");
        if (ActionDescriber.Describe(request, error, DateTimeOffset.Now, processName, ListName) is { } entry) _log.Add(entry);
    }

    /// <summary>Un fatto che riguarda la conferma con il PIN di Windows, e non un comando: una chiave registrata, una conferma rifiutata.</summary>
    public void RecordConfirmation(string action, string? error) =>
        _log.Add(new ActionEntry(DateTimeOffset.Now, ActionOrigin.User, action, L.T("action-recorder.confirmation-sensitive-actions"), error));

    /// <summary>Quando un fatto della conferma è riuscito l'ultima volta; null se non è nel registro.</summary>
    public DateTimeOffset? LastConfirmation(string actionText) =>
        _log.Read(DateTimeOffset.Now, ActionLog.MaxEntries).FirstOrDefault(e => L.IsText(e.Action, actionText) && e.Error is null)?.Time;

    /// <summary>Una decisione presa dal servizio, senza un comando dell'utente.</summary>
    public void RecordAutomatic(ActionOrigin origin, string action, string target) =>
        _log.Add(new ActionEntry(DateTimeOffset.Now, origin, action, ActionDescriber.Clean(target)));

    private string ListName(string id) =>
        id == ManualBlacklist.Id ? ManualBlacklist.Label : sources.FirstOrDefault(s => s.Id == id)?.DisplayName ?? id;
}
