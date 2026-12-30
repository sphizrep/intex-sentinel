using IntExt.Core.Ipc;

namespace IntExt.Core.Security;

/// <summary>Esito di un'operazione di Windows Hello.</summary>
public enum HelloStatus
{
    Done,

    /// <summary>L'utente ha chiuso la finestra del PIN.</summary>
    Cancelled,

    /// <summary>Su questo PC la chiave non c'è (più).</summary>
    NoKey,

    /// <summary>Non riuscita per un altro motivo: la chiave potrebbe essere ancora buona.</summary>
    Failed,
}

public sealed record HelloResult(HelloStatus Status, byte[]? Data = null);

/// <summary>Le operazioni che mostrano finestre di Windows o parlano con il servizio, separate per poter provare il percorso.</summary>
public interface IConfirmationSteps
{
    /// <summary>Null se il servizio non risponde.</summary>
    Task<IpcResponse?> SendAsync(IpcRequest request);

    Task<bool> HelloAvailableAsync();

    /// <summary>Chiede il PIN e firma il nonce con la chiave di questo PC.</summary>
    Task<HelloResult> SignAsync(string nonce);

    /// <summary>Chiede il PIN e crea la chiave, sostituendo quella che c'è: restituisce la chiave pubblica.</summary>
    Task<HelloResult> CreateKeyAsync();

    /// <summary>Chiave pubblica di questo PC, senza chiedere il PIN; null se non c'è.</summary>
    Task<byte[]?> CurrentKeyAsync();

    /// <summary>Consenso di amministratore: approva il nonce e, se indicata, registra la chiave. Falso se rifiutato.</summary>
    Task<bool> ApproveAsAdministratorAsync(string nonce, byte[]? key);
}

/// <summary>
/// Percorso della conferma nell'app: PIN di Windows se possibile, altrimenti consenso di amministratore. Da qualunque stato
/// deve restare una strada per confermare: le azioni che dipendono da qui comprendono «Esci».
/// </summary>
public static class ConfirmationFlow
{
    public static string Cancelled => L.T("confirmation-flow.cancelled-it-wasnt-confirmed-with-windows");

    /// <summary>
    /// Null se i comandi si possono mandare (confermati, o senza bisogno di conferma, o il servizio non risponde e lo dirà il
    /// comando stesso); altrimenti il messaggio per l'utente.
    /// </summary>
    public static async Task<string?> RunAsync(IConfirmationSteps steps, IReadOnlyList<IpcRequest> planned)
    {
        if (planned.Count == 0) return null;
        var prepared = await steps.SendAsync(Prepare(planned));
        if (prepared is not { Ok: true }) return prepared?.Error;
        if (prepared.Confirmation is not { Nonce: { } nonce } challenge) return null;
        if (!await steps.HelloAvailableAsync()) return await ByAdministratorAsync(steps, nonce, null);

        var signed = challenge.HasKey ? await steps.SignAsync(nonce) : new HelloResult(HelloStatus.NoKey);
        switch (signed.Status)
        {
            case HelloStatus.Cancelled:
                return Cancelled;
            case HelloStatus.Failed:
                // La chiave non si sostituisce per un errore forse passeggero.
                return await ByAdministratorAsync(steps, nonce, null);
            case HelloStatus.NoKey:
                // Prima volta su questo PC, oppure il PIN di Windows è stato reimpostato.
                var created = await steps.CreateKeyAsync();
                return created.Status == HelloStatus.Cancelled ? Cancelled : await ByAdministratorAsync(steps, nonce, created.Data);
        }

        var answer = await steps.SendAsync(new IpcRequest(IpcRequestKind.ConfirmAction, Text: nonce) { Signature = signed.Data });
        if (answer is not { SignatureRefused: true }) return answer is { Ok: false } ? answer.Error : null;

        // Il servizio conosce un'altra chiave: quella di questo PC è stata rifatta, ma il consenso per registrarla era stato
        // negato. Si registra ora, con un nonce nuovo (il primo è consumato) e senza chiedere di nuovo il PIN.
        prepared = await steps.SendAsync(Prepare(planned));
        if (prepared is not { Ok: true }) return prepared?.Error;
        return prepared.Confirmation is { Nonce: { } again } ? await ByAdministratorAsync(steps, again, await steps.CurrentKeyAsync()) : null;
    }

    private static IpcRequest Prepare(IReadOnlyList<IpcRequest> planned) => new(IpcRequestKind.PrepareConfirmation) { Planned = planned };

    private static async Task<string?> ByAdministratorAsync(IConfirmationSteps steps, string nonce, byte[]? key)
    {
        if (!await steps.ApproveAsAdministratorAsync(nonce, key)) return Cancelled;
        return await steps.SendAsync(new IpcRequest(IpcRequestKind.ConfirmAction, Text: nonce)) is { Ok: false } refused ? refused.Error : null;
    }
}
