using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using IntExt.Service.Alerts;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Ipc;

/// <summary>La parte della conferma che sta su disco, nella cartella dati: la possono scrivere solo SYSTEM e gli amministratori.</summary>
public static class ConfirmationFiles
{
    private static string KeyPath(DataPaths paths) => Path.Combine(paths.Root, "confirm-key.txt");
    private static string ApprovalPath(DataPaths paths, string nonce) => Path.Combine(paths.Root, "confirm", nonce + ".ok");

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
    /// Eseguito dall'app riavviata come amministratore, dopo il consenso di Windows: approva un nonce e, se indicata, registra
    /// la chiave del PIN. Falso se la chiave non è stata registrata: l'approvazione vale lo stesso. Solleva un'eccezione se non
    /// può scrivere l'approvazione.
    /// </summary>
    public static bool Approve(DataPaths paths, string nonce, byte[]? key)
    {
        if (!ConfirmationGate.IsNonce(nonce)) throw new ArgumentException("Conferma non riconosciuta.");
        var registered = key is null || TryWriteKey(paths, key);
        Directory.CreateDirectory(Path.GetDirectoryName(ApprovalPath(paths, nonce))!);
        File.WriteAllText(ApprovalPath(paths, nonce), "");
        return registered;
    }

    private static bool TryWriteKey(DataPaths paths, byte[] key)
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

    /// <summary>Un amministratore ha approvato il nonce? L'approvazione si cancella qui: vale una volta sola.</summary>
    public static bool TakeApproval(DataPaths paths, string nonce)
    {
        try
        {
            var path = ApprovalPath(paths, nonce);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>Collega la conferma (<see cref="ConfirmationGate"/>) ai dati del servizio.</summary>
public sealed class ConfirmationService(DataPaths paths, AlertStore alerts, BlacklistMatcher matcher, ILogger<ConfirmationService> logger)
{
    public const string Missing = "Serve la conferma con il PIN di Windows.";

    private ConfirmationGate? _gate;
    private ConfirmationGate Gate => LazyInitializer.EnsureInitialized(ref _gate, () => new ConfirmationGate(
        r => SensitiveActions.NeedConfirmation(r, IsFlagged),
        () => ConfirmationFiles.ReadKey(paths),
        nonce => ConfirmationFiles.TakeApproval(paths, nonce)));

    public IpcResponse Prepare(IpcRequest request) => IpcResponse.Success() with { Confirmation = Gate.Prepare(request.Planned, DateTimeOffset.Now) };

    public IpcResponse Confirm(IpcRequest request)
    {
        if (Gate.Confirm(request.Text, request.Signature, DateTimeOffset.Now) is not { } error) return IpcResponse.Success();
        logger.LogWarning("Conferma di un'azione delicata rifiutata.");
        return IpcResponse.Failure(error) with { SignatureRefused = request.Signature is not null && error == ConfirmationGate.Invalid ? true : null };
    }

    public bool TryUse(IpcRequest request) => Gate.TryUse(request, DateTimeOffset.Now);

    /// <summary>Segnalata da una lista adesso, quando è stata decisa o in un avviso ancora aperto.</summary>
    private bool IsFlagged(string text)
    {
        if (!IPAddress.TryParse(text, out var ip)) return false;
        var address = AlertBook.NormalizeAddress(text);
        return matcher.Hits(ip).Count > 0
               || alerts.Book.Vetted.Any(v => v.Address == address && v.Blacklists.Count > 0)
               || alerts.Book.Alerts.Any(a => a.Status == VettedStatus.Pending && a.RemoteAddress == address);
    }
}
