using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using IntExt.Core.Security;

namespace IntExt.Windows.Security;

/// <summary>
/// Legge la firma Authenticode di un file. Il certificato di InteX Sentinel è autofirmato e non installato tra le
/// radici di Windows, quindi WinVerifyTrust risponde "radice non attendibile": va bene, perché conferma comunque che
/// il contenuto del file corrisponde alla firma. Chi firma si controlla poi dall'impronta (vedi CodeSigning).
/// Nessun accesso a Internet: niente controllo di revoca.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class AuthenticodeVerifier
{
    /// <returns>DigestValid: il file non è stato toccato dopo la firma; Sha256: impronta SHA-256 del certificato di chi ha firmato (null se non firmato).</returns>
    public static (bool DigestValid, string? Sha256) Read(string path)
    {
        var result = WinVerifyTrustFile(path);
        if (result == CodeSigning.TrustENoSignature) return (false, null);
        var digestValid = CodeSigning.IsDigestValid(result);
        try
        {
#pragma warning disable SYSLIB0057 // serve proprio il certificato di chi ha firmato il file, non un file di certificato
            using var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return (digestValid, signer.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256));
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return (false, null);
        }
    }

    private static uint WinVerifyTrustFile(string path)
    {
        var fileInfo = new WintrustFileInfo
        {
            cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
            pcwszFilePath = Marshal.StringToCoTaskMemUni(path),
        };
        var filePtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustFileInfo>());
        var dataPtr = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, filePtr, false);
            var data = new WintrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pUnion = filePtr,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x1000 | 0x80, // WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE: niente rete
            };
            dataPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataPtr, false);
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            return (uint)WinVerifyTrust(new IntPtr(-1), ref action, dataPtr);
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(dataPtr);
            Marshal.FreeCoTaskMem(filePtr);
            Marshal.FreeCoTaskMem(fileInfo.pcwszFilePath);
        }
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
}
