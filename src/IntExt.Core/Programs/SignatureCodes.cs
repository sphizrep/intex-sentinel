namespace IntExt.Core.Programs;

/// <summary>Traduzione dei risultati di WinVerifyTrust nello stato della firma mostrato all'utente.</summary>
public static class SignatureCodes
{
    public const uint TrustENoSignature = 0x800B0100;
    public const uint TrustESubjectFormUnknown = 0x800B0003;
    public const uint TrustEProviderUnknown = 0x800B0001;
    public const uint TrustEBadDigest = 0x80096010;
    public const uint TrustECertSignature = 0x80096004;
    public const uint TrustEExplicitDistrust = 0x800B0111;
    public const uint CertEExpired = 0x800B0101;
    public const uint CertEUntrustedRoot = 0x800B0109;
    public const uint CertEChaining = 0x800B010A;
    public const uint CertERevoked = 0x800B010C;
    public const uint CertEUntrustedTestRoot = 0x800B010D;
    public const uint CryptENoRevocationCheck = 0x80092012;
    public const uint CryptERevocationOffline = 0x80092013;

    /// <summary>Il file non contiene una firma (va cercato nei cataloghi di Windows prima di dirlo «non firmato»).</summary>
    public static bool IsNoSignature(uint result) => result is TrustENoSignature or TrustESubjectFormUnknown or TrustEProviderUnknown;

    public static string RevocationNotChecked =>
        L.T("signature-codes.revocation-cant-be-checked-windows-has");

    /// <summary>Stato e precisazione per un risultato di WinVerifyTrust su un file firmato.</summary>
    public static (SignatureState State, string? Note) Map(uint result) => result switch
    {
        0 => (SignatureState.Signed, null),
        CryptENoRevocationCheck or CryptERevocationOffline => (SignatureState.Signed, RevocationNotChecked),
        CertERevoked => (SignatureState.Revoked, L.T("signature-codes.certificate-revoked-according-to-windows-cache")),
        TrustEBadDigest => (SignatureState.Invalid, L.T("signature-codes.files-contents-dont-match-its-signature")),
        CertEExpired => (SignatureState.Untrusted, L.T("signature-codes.certificate-expired")),
        CertEUntrustedRoot or CertEChaining or CertEUntrustedTestRoot => (SignatureState.Untrusted, L.T("signature-codes.certificate-not-recognised-by-windows-self")),
        TrustEExplicitDistrust => (SignatureState.Untrusted, L.T("signature-codes.certificate-marked-as-untrusted-in-windows")),
        TrustECertSignature => (SignatureState.Untrusted, L.T("signature-codes.certificates-signature-isnt-valid")),
        // Errori di Windows (file in uso, accesso negato...): la firma non si è potuta leggere, nessun avviso.
        _ when (result & 0xFFFF0000) == 0x80070000 => (SignatureState.Unknown, L.T("signature-codes.couldnt-be-read-code-0x", result)),
        _ => (SignatureState.Untrusted, L.T("signature-codes.windows-doesnt-accept-signature-code-0x", result)),
    };
}
