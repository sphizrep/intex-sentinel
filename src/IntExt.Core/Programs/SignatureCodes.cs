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

    public const string RevocationNotChecked =
        "revoca non verificabile: la cache di Windows non ha i dati (l'app non li chiede in rete)";

    /// <summary>Stato e precisazione per un risultato di WinVerifyTrust su un file firmato.</summary>
    public static (SignatureState State, string? Note) Map(uint result) => result switch
    {
        0 => (SignatureState.Signed, null),
        CryptENoRevocationCheck or CryptERevocationOffline => (SignatureState.Signed, RevocationNotChecked),
        CertERevoked => (SignatureState.Revoked, "certificato revocato secondo la cache di Windows"),
        TrustEBadDigest => (SignatureState.Invalid, "il contenuto del file non corrisponde alla firma"),
        CertEExpired => (SignatureState.Untrusted, "certificato scaduto"),
        CertEUntrustedRoot or CertEChaining or CertEUntrustedTestRoot => (SignatureState.Untrusted, "certificato non riconosciuto da Windows (per esempio autofirmato)"),
        TrustEExplicitDistrust => (SignatureState.Untrusted, "certificato segnato come non attendibile in Windows"),
        TrustECertSignature => (SignatureState.Untrusted, "firma del certificato non valida"),
        // Errori di Windows (file in uso, accesso negato...): la firma non si è potuta leggere, nessun avviso.
        _ when (result & 0xFFFF0000) == 0x80070000 => (SignatureState.Unknown, $"lettura non riuscita (codice 0x{result:X8})"),
        _ => (SignatureState.Untrusted, $"Windows non accetta la firma (codice 0x{result:X8})"),
    };
}
