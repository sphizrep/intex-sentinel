using IntExt.Core.Ipc;
using IntExt.Core.Security;
using IntExt.Service.Blacklists;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Ipc;

/// <summary>La parte della conferma che sta su disco, nella cartella dati: la possono scrivere solo SYSTEM e gli amministratori.</summary>
public static class ConfirmationFiles
{
    private static string KeyPath(DataPaths paths) => Path.Combine(paths.Root, "confirm-key.txt");
    private static string ApprovalFolder(DataPaths paths) => Path.Combine(paths.Root, "confirm");
    private static string ApprovalPath(DataPaths paths, string nonce) => Path.Combine(ApprovalFolder(paths), nonce + ".ok");

    public static byte[]? ReadKey(DataPaths paths)
    {
        try
        {
            var path = KeyPath(paths);
            if (!File.Exists(path)) return null;
            var key = Convert.FromBase64String(File.ReadAllText(path).Trim());
            return ConfirmationGate.KeyProblem(key) is null ? key : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Eseguito dall'app riavviata come amministratore, dopo il consenso di Windows: approva un nonce e, se indicata, gli
    /// affida la chiave del PIN. La chiave la registra il servizio, solo quando la conferma di una richiesta in corso arriva
    /// davvero (<see cref="TakeApproval"/>). Solleva un'eccezione se non può scrivere l'approvazione.
    /// </summary>
    public static void Approve(DataPaths paths, string nonce, byte[]? key)
    {
        if (!ConfirmationGate.IsNonce(nonce)) throw new ArgumentException(L.T("confirmation-service.confirmation-not-recognised"));
        Directory.CreateDirectory(ApprovalFolder(paths));
        File.WriteAllText(ApprovalPath(paths, nonce), key is null || ConfirmationGate.KeyProblem(key) is not null ? "" : Convert.ToBase64String(key));
    }

    /// <summary>
    /// Un amministratore ha approvato il nonce? L'approvazione si cancella qui: vale una volta sola. <paramref name="key"/> è
    /// la chiave del PIN da registrare, se ce n'è una.
    /// </summary>
    public static bool TakeApproval(DataPaths paths, string nonce, out byte[]? key)
    {
        key = null;
        try
        {
            var path = ApprovalPath(paths, nonce);
            if (!File.Exists(path)) return false;
            var text = File.ReadAllText(path).Trim();
            File.Delete(path);
            if (text.Length > 0) key = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            return true; // l'approvazione vale, la chiave no
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Registra la chiave del PIN al posto di quella che c'è. Falso se non è adatta o non si può scrivere.</summary>
    public static bool TryWriteKey(DataPaths paths, byte[] key)
    {
        if (ConfirmationGate.KeyProblem(key) is not null) return false;
        try
        {
            var tmp = KeyPath(paths) + ".tmp";
            File.WriteAllText(tmp, Convert.ToBase64String(key));
            File.Move(tmp, KeyPath(paths), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Toglie le approvazioni mai usate. Si chiama all'avvio del servizio, quando nessuna richiesta può essere in corso: i
    /// nonce stanno solo in memoria.
    /// </summary>
    public static void ClearApprovals(DataPaths paths)
    {
        try
        {
            if (!Directory.Exists(ApprovalFolder(paths))) return;
            foreach (var file in Directory.EnumerateFiles(ApprovalFolder(paths), "*.ok")) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Restano file che non valgono più niente: ci si riprova al prossimo avvio.
        }
    }
}

/// <summary>Collega la conferma (<see cref="ConfirmationGate"/>) ai dati del servizio.</summary>
public sealed class ConfirmationService(DataPaths paths, ShieldStore shield, ActionRecorder actions, ILogger<ConfirmationService> logger)
{
    public static string Missing => L.T("confirmation-service.confirmation-with-windows-pin-is-needed");

    public static string KeyRegistered => L.T("confirmation-service.windows-pin-registered-for-confirmations");
    public static string KeyChanged => L.T("confirmation-service.windows-pin-for-confirmations-changed");

    /// <summary>Il nome del testo: nel registro può essere stato scritto in un'altra lingua.</summary>
    private const string KeyChangedText = "confirmation-service.windows-pin-for-confirmations-changed";

    private ConfirmationGate? _gate;
    private ConfirmationGate Gate => LazyInitializer.EnsureInitialized(ref _gate, () => new ConfirmationGate(
        r => SensitiveActions.NeedConfirmation(r, shield.Settings.For),
        () => ConfirmationFiles.ReadKey(paths),
        TakeApproval));

    /// <summary>Ultima sostituzione della chiave, che l'app notifica: anche se è successa ad app chiusa o prima di un riavvio.</summary>
    public DateTimeOffset? KeyChangedAt { get; private set; }

    /// <summary>All'avvio del servizio: le approvazioni rimaste da prima non servono più.</summary>
    public void Start()
    {
        ConfirmationFiles.ClearApprovals(paths);
        KeyChangedAt = actions.LastConfirmation(KeyChangedText);
    }

    /// <summary>Consenso di amministratore per una richiesta in corso; con lui può arrivare la chiave del PIN di questo PC.</summary>
    private bool TakeApproval(string nonce)
    {
        if (!ConfirmationFiles.TakeApproval(paths, nonce, out var key)) return false;
        var before = ConfirmationFiles.ReadKey(paths);
        if (key is null || before is not null && before.AsSpan().SequenceEqual(key)) return true;
        // Se la chiave non si può scrivere l'approvazione vale lo stesso: alla prossima conferma si riprova.
        var error = ConfirmationFiles.TryWriteKey(paths, key) ? null : L.T("confirmation-service.key-not-registered");
        actions.RecordConfirmation(before is null ? KeyRegistered : KeyChanged, error);
        if (before is not null && error is null) KeyChangedAt = actions.LastConfirmation(KeyChangedText);
        return true;
    }

    public IpcResponse Prepare(IpcRequest request) => IpcResponse.Success() with { Confirmation = Gate.Prepare(request.Planned, DateTimeOffset.Now) };

    public IpcResponse Confirm(IpcRequest request)
    {
        if (Gate.Confirm(request.Text, request.Signature, DateTimeOffset.Now) is not { } error) return IpcResponse.Success();
        logger.LogWarning("Conferma di un'azione delicata rifiutata.");
        actions.RecordConfirmation(L.T("confirmation-service.confirmation-refused"), error);
        return IpcResponse.Failure(error) with { SignatureRefused = request.Signature is not null && error == ConfirmationGate.Invalid ? true : null };
    }

    public bool TryUse(IpcRequest request) => Gate.TryUse(request, DateTimeOffset.Now);
}
