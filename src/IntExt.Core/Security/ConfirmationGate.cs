using System.Security.Cryptography;
using System.Text;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Security;

/// <summary>Risposta a PrepareConfirmation. Nonce null = nessuno dei comandi indicati chiede una conferma.</summary>
/// <param name="HasKey">Il PIN di Windows è già registrato: basta firmare <see cref="ConfirmationGate.Payload"/>.</param>
public sealed record ConfirmationChallenge(string? Nonce, bool HasKey);

/// <summary>Le azioni che chiedono la conferma dell'utente con il PIN di Windows (1.2.8).</summary>
public static class SensitiveActions
{
    /// <param name="policyOf">Comportamento attuale di una lista: si conferma solo una scelta che protegge meno.</param>
    public static bool NeedConfirmation(IpcRequest r, Func<string, ListPolicy> policyOf) => r.Kind switch
    {
        IpcRequestKind.Shutdown => true,
        // Anche un indirizzo che nessuna lista segnala ancora: una volta consentito non darebbe più avvisi né blocchi automatici.
        IpcRequestKind.Allow => r.Address is not null,
        IpcRequestKind.SetListPolicy => r.Text is { } list && r.Mode is { } mode && policyOf(list).IsLoweredBy(mode, r.Enabled),
        IpcRequestKind.ControlService => r.ServiceAction is not ServiceAction.Start,
        IpcRequestKind.SetServiceStartMode => r.StartMode is ServiceStartMode.Disabled,
        _ => false,
    };
}

/// <summary>
/// Conferma delle azioni delicate, decisa dal servizio e non dall'app: un programma che pilota la finestra dell'app, o che
/// riesce a parlare con il servizio, non può saltarla. Funziona così:
/// 1. l'app elenca i comandi che sta per dare e riceve un numero casuale (nonce) legato proprio a quelli;
/// 2. Windows chiede il PIN e firma il nonce con una chiave che senza PIN, impronta o volto non si può usare;
/// 3. il servizio controlla la firma con la chiave pubblica registrata e lascia passare quei comandi, una volta sola.
/// La chiave la può registrare solo un amministratore (cartella dati del servizio). Senza Windows Hello, al posto della firma
/// vale il consenso di amministratore di Windows. Thread-safe.
/// </summary>
/// <param name="publicKey">Chiave pubblica registrata (SubjectPublicKeyInfo), o null.</param>
/// <param name="approvedByAdministrator">Un amministratore ha approvato questo nonce; la risposta vale una volta sola.</param>
public sealed class ConfirmationGate(Func<IpcRequest, bool> isSensitive, Func<byte[]?> publicKey, Func<string, bool> approvedByAdministrator)
{
    /// <summary>Tempo per scrivere il PIN o rispondere a Windows.</summary>
    public static readonly TimeSpan AnswerWithin = TimeSpan.FromMinutes(3);

    /// <summary>Tempo per eseguire i comandi confermati: fermare molti servizi insieme può durare qualche minuto.</summary>
    public static readonly TimeSpan UseWithin = TimeSpan.FromMinutes(10);

    public static string Expired => L.T("confirmation-gate.confirmation-expired-try-again");
    public static string Invalid => L.T("confirmation-gate.confirmation-not-valid-nothing-was-done");

    public const int MaxPlanned = 1_000;
    private const int MaxPending = 20;

    private sealed record Pending(IReadOnlyList<string> Digests, DateTimeOffset Until);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Pending> _pending = new();
    private readonly List<(string Digest, DateTimeOffset Until)> _granted = [];

    /// <summary>Che cosa firma Windows: il testo fisso impedisce di usare la firma per un altro scopo.</summary>
    public static byte[] Payload(string nonce) => Encoding.UTF8.GetBytes("InteX Sentinel: conferma di un'azione\n" + nonce);

    /// <summary>Un nonce ha sempre questa forma: diventa anche il nome di un file, quindi niente altro è accettato.</summary>
    public static bool IsNonce(string? nonce) => nonce is { Length: 64 } && nonce.All(char.IsAsciiHexDigitLower);

    public ConfirmationChallenge Prepare(IReadOnlyList<IpcRequest>? planned, DateTimeOffset now)
    {
        if (planned is not { Count: > 0 and <= MaxPlanned }) throw new ArgumentException(L.T("confirmation-gate.command-list-missing-or-too-long"));
        var needed = planned.Where(isSensitive).Select(Digest).ToList();
        lock (_lock)
        {
            Prune(now);
            foreach (var g in _granted) needed.Remove(g.Digest); // già confermati e non ancora usati
            var hasKey = publicKey() is not null;
            if (needed.Count == 0) return new ConfirmationChallenge(null, hasKey);
            if (_pending.Count >= MaxPending) _pending.Remove(_pending.MinBy(p => p.Value.Until).Key);
            var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            _pending[nonce] = new Pending(needed, now + AnswerWithin);
            return new ConfirmationChallenge(nonce, hasKey);
        }
    }

    /// <summary>
    /// Null se la conferma è valida, altrimenti il motivo. Un nonce vale per un solo tentativo, riuscito o no.
    /// </summary>
    /// <param name="signature">Firma di <see cref="Payload"/>; null se ha confermato un amministratore.</param>
    public string? Confirm(string? nonce, byte[]? signature, DateTimeOffset now)
    {
        lock (_lock)
        {
            Prune(now);
            if (!IsNonce(nonce) || !_pending.Remove(nonce!, out var pending)) return Expired;
            var valid = signature is null ? approvedByAdministrator(nonce!) : publicKey() is { } key && Verify(key, nonce!, signature);
            if (!valid) return Invalid;
            _granted.AddRange(pending.Digests.Select(d => (d, now + UseWithin)));
            return null;
        }
    }

    /// <summary>Il comando si può eseguire: non chiede conferma, oppure è stato confermato (la conferma si consuma qui).</summary>
    public bool TryUse(IpcRequest request, DateTimeOffset now)
    {
        if (!isSensitive(request)) return true;
        var digest = Digest(request);
        lock (_lock)
        {
            Prune(now);
            var i = _granted.FindIndex(g => g.Digest == digest);
            if (i < 0) return false;
            _granted.RemoveAt(i);
            return true;
        }
    }

    /// <summary>Null se è una chiave pubblica RSA utilizzabile, altrimenti il problema.</summary>
    public static string? KeyProblem(byte[]? key)
    {
        try
        {
            if (key is null) return L.T("confirmation-gate.key-missing");
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(key, out var read);
            return read != key.Length || rsa.KeySize < 2048 ? L.T("confirmation-gate.unsuitable-key") : null;
        }
        catch (CryptographicException)
        {
            return L.T("confirmation-gate.key-cant-be-read");
        }
    }

    private static bool Verify(byte[] key, string nonce, byte[] signature)
    {
        if (KeyProblem(key) is not null) return false;
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(key, out _);
        // Le chiavi di Windows Hello firmano sempre così: RSA, PKCS#1 v1.5, SHA-256.
        return rsa.VerifyData(Payload(nonce), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }

    private static string Digest(IpcRequest r) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(IpcProtocol.Serialize(r))));

    private void Prune(DateTimeOffset now)
    {
        foreach (var nonce in _pending.Where(p => p.Value.Until <= now).Select(p => p.Key).ToList()) _pending.Remove(nonce);
        _granted.RemoveAll(g => g.Until <= now);
    }
}
