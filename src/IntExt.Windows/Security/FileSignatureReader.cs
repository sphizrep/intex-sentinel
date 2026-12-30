using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using IntExt.Core.Programs;

namespace IntExt.Windows.Security;

/// <summary>
/// Firma digitale di un programma qualsiasi (Programmi nuovi in rete, 1.1.0). Tutto sul PC, con WinVerifyTrust:
///  - prima la firma dentro il file; se non c'è, i cataloghi di Windows (così sono firmati molti programmi di sistema,
///    per esempio svchost.exe, che altrimenti sembrerebbero «non firmati»);
///  - revoca controllata solo con i dati già nella cache di Windows (WTD_CACHE_ONLY_URL_RETRIEVAL): nessuna richiesta in rete;
///  - chi ha firmato: il nome (CN) del certificato del firmatario.
/// I file senza firma valida ricevono anche lo SHA-256, per accorgersi quando cambiano.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class FileSignatureReader
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdChoiceFile = 1;
    private const uint WtdChoiceCatalog = 2;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;
    private const uint WtdRevocationCheckChainExcludeRoot = 0x80;
    private const uint WtdCacheOnlyUrlRetrieval = 0x1000;

    public static SignatureInfo Read(string path, DateTimeOffset now)
    {
        FileInfo file;
        try
        {
            file = new FileInfo(path);
            if (!file.Exists) return new SignatureInfo(SignatureState.Unknown, null, now) { Note = L.T("file-signature-reader.file-not-found") };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new SignatureInfo(SignatureState.Unknown, null, now) { Note = ex.Message };
        }

        var size = file.Length;
        var time = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
        SignatureInfo info;
        try
        {
            var (result, signer, thumbprint) = VerifyEmbedded(path);
            if (SignatureCodes.IsNoSignature(result) && VerifyCatalog(path) is { } catalog)
                (result, signer, thumbprint) = catalog;
            if (SignatureCodes.IsNoSignature(result))
                info = new SignatureInfo(SignatureState.Unsigned, null, now);
            else
            {
                var (state, note) = SignatureCodes.Map(result);
                info = new SignatureInfo(state, signer, now) { Thumbprint = thumbprint, Note = note };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                       or System.Security.Cryptography.CryptographicException or ExternalException)
        {
            info = new SignatureInfo(SignatureState.Unknown, null, now) { Note = ex.Message };
        }

        info = info with { FileSize = size, FileTime = time };
        if (info.State is SignatureState.Unsigned or SignatureState.Invalid or SignatureState.Revoked)
            info = info with { Sha256 = FileHash.Sha256(path) };
        return info;
    }

    private static (uint Result, string? Signer, string? Thumbprint) VerifyEmbedded(string path)
    {
        var fileInfo = new WintrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(path),
        };
        var filePtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(fileInfo, filePtr, false);
            return Verify(WtdChoiceFile, filePtr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(filePtr);
            Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
        }
    }

    /// <summary>Firma dal catalogo di Windows che contiene l'impronta del file; null se nessun catalogo lo contiene.</summary>
    private static unsafe (uint Result, string? Signer, string? Thumbprint)? VerifyCatalog(string path)
    {
        // Windows 10 e 11 usano cataloghi SHA-256; i più vecchi SHA-1 (algoritmo null = predefinito).
        foreach (var algorithm in new[] { "SHA256", null })
        {
            if (CryptCATAdminAcquireContext2(out var admin, IntPtr.Zero, algorithm, IntPtr.Zero, 0) == 0) continue;
            var catInfo = IntPtr.Zero;
            try
            {
                byte[] hash;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    uint size = 0;
                    CryptCATAdminCalcHashFromFileHandle2(admin, stream.SafeFileHandle, ref size, null, 0);
                    if (size == 0 || size > 256) continue;
                    hash = new byte[size];
                    fixed (byte* p = hash)
                        if (CryptCATAdminCalcHashFromFileHandle2(admin, stream.SafeFileHandle, ref size, p, 0) == 0) continue;
                }
                fixed (byte* p = hash)
                    catInfo = CryptCATAdminEnumCatalogFromHash(admin, p, (uint)hash.Length, 0, IntPtr.Zero);
                if (catInfo == IntPtr.Zero) continue;

                const int maxPath = 260;
                var catalogInfo = Marshal.AllocCoTaskMem(4 + maxPath * 2);
                var memberTag = IntPtr.Zero;
                var memberPath = IntPtr.Zero;
                var catalogPath = IntPtr.Zero;
                var hashPtr = Marshal.AllocCoTaskMem(hash.Length);
                var wci = IntPtr.Zero;
                try
                {
                    new Span<byte>((void*)catalogInfo, 4 + maxPath * 2).Clear();
                    Marshal.WriteInt32(catalogInfo, 4 + maxPath * 2);
                    if (CryptCATCatalogInfoFromContext(catInfo, catalogInfo, 0) == 0) continue;
                    catalogPath = Marshal.StringToCoTaskMemUni(Marshal.PtrToStringUni(catalogInfo + 4) ?? "");
                    memberTag = Marshal.StringToCoTaskMemUni(Convert.ToHexString(hash));
                    memberPath = Marshal.StringToCoTaskMemUni(path);
                    Marshal.Copy(hash, 0, hashPtr, hash.Length);
                    var info = new WintrustCatalogInfo
                    {
                        cbStruct = (uint)Marshal.SizeOf<WintrustCatalogInfo>(),
                        pcwszCatalogFilePath = catalogPath,
                        pcwszMemberTag = memberTag,
                        pcwszMemberFilePath = memberPath,
                        pbCalculatedFileHash = hashPtr,
                        cbCalculatedFileHash = (uint)hash.Length,
                        hCatAdmin = admin,
                    };
                    wci = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustCatalogInfo>());
                    Marshal.StructureToPtr(info, wci, false);
                    return Verify(WtdChoiceCatalog, wci);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(catalogInfo);
                    Marshal.FreeCoTaskMem(hashPtr);
                    if (wci != IntPtr.Zero) Marshal.FreeCoTaskMem(wci);
                    if (catalogPath != IntPtr.Zero) Marshal.FreeCoTaskMem(catalogPath);
                    if (memberTag != IntPtr.Zero) Marshal.FreeCoTaskMem(memberTag);
                    if (memberPath != IntPtr.Zero) Marshal.FreeCoTaskMem(memberPath);
                }
            }
            finally
            {
                if (catInfo != IntPtr.Zero) _ = CryptCATAdminReleaseCatalogContext(admin, catInfo, 0);
                _ = CryptCATAdminReleaseContext(admin, 0);
            }
        }
        return null;
    }

    /// <summary>WinVerifyTrust con lo stato tenuto aperto il tempo di leggere il certificato del firmatario.</summary>
    private static (uint Result, string? Signer, string? Thumbprint) Verify(uint unionChoice, IntPtr union)
    {
        var data = new WintrustData
        {
            cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
            dwUIChoice = WtdUiNone,
            fdwRevocationChecks = WtdRevokeWholeChain,
            dwUnionChoice = unionChoice,
            pUnion = union,
            dwStateAction = WtdStateActionVerify,
            // Revoca solo dalla cache di Windows: nessuna richiesta in rete.
            dwProvFlags = WtdRevocationCheckChainExcludeRoot | WtdCacheOnlyUrlRetrieval,
        };
        var dataPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustData>());
        try
        {
            Marshal.StructureToPtr(data, dataPtr, false);
            var action = GenericVerifyV2;
            var result = (uint)WinVerifyTrust(new IntPtr(-1), ref action, dataPtr);
            var state = Marshal.PtrToStructure<WintrustData>(dataPtr);
            string? signer = null, thumbprint = null;
            try
            {
                if (state.hWVTStateData != IntPtr.Zero && !SignatureCodes.IsNoSignature(result))
                    (signer, thumbprint) = SignerOf(state.hWVTStateData);
            }
            finally
            {
                state.dwStateAction = WtdStateActionClose;
                Marshal.StructureToPtr(state, dataPtr, false);
                action = GenericVerifyV2;
                WinVerifyTrust(new IntPtr(-1), ref action, dataPtr);
            }
            return (result, signer, thumbprint);
        }
        finally
        {
            Marshal.FreeCoTaskMem(dataPtr);
        }
    }

    private static (string? Signer, string? Thumbprint) SignerOf(IntPtr stateData)
    {
        var provider = WTHelperProvDataFromStateData(stateData);
        if (provider == IntPtr.Zero) return (null, null);
        var signer = WTHelperGetProvSignerFromChain(provider, 0, 0, 0);
        if (signer == IntPtr.Zero) return (null, null);
        var providerCert = WTHelperGetProvCertFromChain(signer, 0);
        if (providerCert == IntPtr.Zero) return (null, null);
        // CRYPT_PROVIDER_CERT: DWORD cbStruct, poi PCCERT_CONTEXT pCert (allineato alla dimensione di un puntatore).
        var certContext = Marshal.ReadIntPtr(providerCert, IntPtr.Size);
        if (certContext == IntPtr.Zero) return (null, null);
#pragma warning disable SYSLIB0057 // il certificato è già in memoria (contesto di WinVerifyTrust), non un file da caricare
        using var cert = new X509Certificate2(certContext);
#pragma warning restore SYSLIB0057
        var name = cert.GetNameInfo(X509NameType.SimpleName, false);
        return (string.IsNullOrWhiteSpace(name) ? cert.Subject : name, cert.Thumbprint);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustCatalogInfo
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public IntPtr pcwszCatalogFilePath;
        public IntPtr pcwszMemberTag;
        public IntPtr pcwszMemberFilePath;
        public IntPtr hMemberFile;
        public IntPtr pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public IntPtr pcCatalogContext;
        public IntPtr hCatAdmin;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pUnion;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);

    [LibraryImport("wintrust.dll")]
    private static partial IntPtr WTHelperProvDataFromStateData(IntPtr stateData);

    [LibraryImport("wintrust.dll")]
    private static partial IntPtr WTHelperGetProvSignerFromChain(IntPtr providerData, uint signerIndex, int counterSigner, uint counterSignerIndex);

    [LibraryImport("wintrust.dll")]
    private static partial IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint certIndex);

    [LibraryImport("wintrust.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CryptCATAdminAcquireContext2(out IntPtr catAdmin, IntPtr subsystem, string? hashAlgorithm, IntPtr strongHashPolicy, uint flags);

    [LibraryImport("wintrust.dll")]
    private static unsafe partial int CryptCATAdminCalcHashFromFileHandle2(IntPtr catAdmin, Microsoft.Win32.SafeHandles.SafeFileHandle file, ref uint hashSize, byte* hash, uint flags);

    [LibraryImport("wintrust.dll")]
    private static unsafe partial IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr catAdmin, byte* hash, uint hashSize, uint flags, IntPtr previousCatalog);

    [LibraryImport("wintrust.dll")]
    private static partial int CryptCATCatalogInfoFromContext(IntPtr catInfo, IntPtr catalogInfo, uint flags);

    [LibraryImport("wintrust.dll")]
    private static partial int CryptCATAdminReleaseCatalogContext(IntPtr catAdmin, IntPtr catInfo, uint flags);

    [LibraryImport("wintrust.dll")]
    private static partial int CryptCATAdminReleaseContext(IntPtr catAdmin, uint flags);
}
