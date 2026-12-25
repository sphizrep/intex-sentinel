using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Windows.Security.Credentials.UI;

namespace IntExt.App;

/// <summary>
/// Conferma che davanti al PC c'è il titolare dell'account Windows, per reimpostare il PIN dimenticato:
/// prima Windows Hello (impronta, volto o PIN di Windows); se non è configurato, la password dell'account.
/// </summary>
public static class WindowsIdentityCheck
{
    public const string Reason = "Conferma la tua identità per reimpostare il PIN di InteX Sentinel.";

    public static async Task<bool> VerifyAsync(Window owner)
    {
        var hwnd = new WindowInteropHelper(owner).EnsureHandle();
        try
        {
            if (await UserConsentVerifier.CheckAvailabilityAsync() == UserConsentVerifierAvailability.Available)
            {
                var result = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(hwnd, Reason);
                return result == UserConsentVerificationResult.Verified;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
        {
        }
        return VerifyWithPassword(hwnd);
    }

    /// <summary>Finestra standard di Windows con l'utente corrente; la password viene verificata con LogonUser e poi scartata.</summary>
    private static bool VerifyWithPassword(IntPtr hwnd)
    {
        var info = new CredUiInfo
        {
            Size = Marshal.SizeOf<CredUiInfo>(),
            Parent = hwnd,
            MessageText = Reason,
            CaptionText = "InteX Sentinel",
        };
        uint authPackage = 0;
        var save = false;
        var rc = CredUIPromptForWindowsCredentialsW(ref info, 0, ref authPackage, IntPtr.Zero, 0,
            out var outBuffer, out var outSize, ref save, CreduiwinEnumerateCurrentUser);
        if (rc != 0) return false;

        var user = new StringBuilder(513);
        var domain = new StringBuilder(337);
        var password = new StringBuilder(257);
        int userLen = user.Capacity, domainLen = domain.Capacity, passwordLen = password.Capacity;
        try
        {
            if (!CredUnPackAuthenticationBufferW(0, outBuffer, outSize, user, ref userLen, domain, ref domainLen, password, ref passwordLen))
                return false;

            var fullUser = user.ToString();
            string? dom = domain.Length > 0 ? domain.ToString() : null;
            var slash = fullUser.IndexOf('\\');
            if (dom is null && slash > 0)
            {
                dom = fullUser[..slash];
                fullUser = fullUser[(slash + 1)..];
            }
            if (!LogonUserW(fullUser, dom, password.ToString(), LogonInteractive, LogonProviderDefault, out var token))
                return false;
            try
            {
                // Deve essere proprio l'utente che sta usando l'app, non un altro account del PC.
                using var verified = new System.Security.Principal.WindowsIdentity(token);
                using var current = System.Security.Principal.WindowsIdentity.GetCurrent();
                return verified.User is not null && current.User is not null && verified.User.Equals(current.User);
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            password.Clear();
            // Il buffer contiene le credenziali: azzerato prima di liberarlo.
            Marshal.Copy(new byte[outSize], 0, outBuffer, (int)outSize);
            Marshal.FreeCoTaskMem(outBuffer);
        }
    }

    private const uint CreduiwinEnumerateCurrentUser = 0x200;
    private const int LogonInteractive = 2;
    private const int LogonProviderDefault = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CredUiInfo
    {
        public int Size;
        public IntPtr Parent;
        public string MessageText;
        public string CaptionText;
        public IntPtr Banner;
    }

    [DllImport("credui.dll", CharSet = CharSet.Unicode)]
    private static extern int CredUIPromptForWindowsCredentialsW(ref CredUiInfo info, int authError, ref uint authPackage,
        IntPtr inBuffer, uint inSize, out IntPtr outBuffer, out uint outSize, ref bool save, uint flags);

    [DllImport("credui.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredUnPackAuthenticationBufferW(uint flags, IntPtr buffer, uint size,
        StringBuilder user, ref int userLen, StringBuilder domain, ref int domainLen, StringBuilder password, ref int passwordLen);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LogonUserW(string user, string? domain, string password, int logonType, int provider, out IntPtr token);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
