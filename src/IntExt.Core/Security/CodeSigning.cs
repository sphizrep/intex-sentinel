namespace IntExt.Core.Security;

/// <summary>
/// Firma digitale personale di InteX Sentinel. Il certificato è autofirmato e NON va installato tra quelli
/// attendibili di Windows: l'app riconosce la propria firma dall'impronta (SHA-256 del certificato) scritta qui.
/// Così una chiave rubata non diventa attendibile per tutto il PC, ma solo per questa app, e solo insieme
/// agli altri controlli (cartella del programma protetta).
/// </summary>
public static class CodeSigning
{
    /// <summary>
    /// Impronta SHA-256 del certificato con cui la build firma eseguibile e installer. Vuota = firma non ancora configurata:
    /// in quel caso valgono solo gli altri controlli.
    /// </summary>
    public const string PinnedSha256 = "627CAE82B6D06B1DAFA9F6CD8DA05D0864193C3EBDF32747166D72FF517ECBB0";

    /// <summary>La stessa impronta in SHA-1, come la mostra Windows: la usa solo sign.ps1 per scegliere il certificato giusto.</summary>
    public const string PinnedThumbprint = "E5B1F2DB46FB822BD6E97C917E85FE67D68D81E4";

    /// <summary>
    /// Risultati di WinVerifyTrust per cui il contenuto del file corrisponde comunque alla firma: tutto a posto (0),
    /// radice non attendibile o catena incompleta (il certificato è autofirmato e non installato in Windows) e
    /// certificato scaduto (si firma senza timestamp). Chi ha firmato lo garantisce l'impronta, non Windows.
    /// "Non firmato", "contenuto modificato" (TRUST_E_BAD_DIGEST) e ogni altro errore non lo sono.
    /// </summary>
    public static bool IsDigestValid(uint winVerifyTrustResult) => winVerifyTrustResult is
        0 or CertEUntrustedRoot or CertEChaining or CertEExpired;

    public const uint TrustENoSignature = 0x800B0100;
    public const uint TrustEBadDigest = 0x80096010;
    public const uint CertEExpired = 0x800B0101;
    public const uint CertEUntrustedRoot = 0x800B0109;
    public const uint CertEChaining = 0x800B010A;

    public static bool IsConfigured(string pinned = PinnedSha256) => Normalize(pinned).Length > 0;

    /// <summary>
    /// Null se il file è firmato con il certificato atteso (o se la firma non è configurata), altrimenti il motivo.
    /// </summary>
    /// <param name="digestValid">Windows conferma che il file non è stato modificato dopo la firma.</param>
    /// <param name="signerThumbprint">Impronta del certificato che ha firmato il file (null se non firmato).</param>
    /// <param name="what">Il file, per il messaggio ("l'installer scaricato", "IntExtMonitor.exe").</param>
    public static string? Check(bool digestValid, string? signerThumbprint, string what, string pinned = PinnedSha256)
    {
        if (!IsConfigured(pinned)) return null;
        if (signerThumbprint is null) return L.T("code-signing.isnt-signed", what);
        if (!digestValid) return L.T("code-signing.was-modified-after-it-was-signed", what);
        if (!string.Equals(Normalize(signerThumbprint), Normalize(pinned), StringComparison.OrdinalIgnoreCase))
            return L.T("code-signing.is-signed-with-different-certificate", what, Normalize(signerThumbprint));
        return null;
    }

    public static string Normalize(string thumbprint) =>
        new(thumbprint.Where(Uri.IsHexDigit).Select(char.ToUpperInvariant).ToArray());
}
