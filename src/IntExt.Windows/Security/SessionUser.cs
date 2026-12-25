using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace IntExt.Windows.Security;

/// <summary>
/// L'utente a cui appartiene la sessione di Windows in cui gira questo processo. Durante l'installazione è chi usa il PC, anche
/// se la password di amministratore è di un altro account. Lo dice Windows direttamente, senza passare da file che altri
/// programmi potrebbero modificare.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class SessionUser
{
    private const int CurrentSession = -1, UserName = 5, DomainName = 7;

    /// <summary>SID dell'utente della sessione; null se non c'è (servizi, collegamenti da remoto senza desktop).</summary>
    public static SecurityIdentifier? Sid()
    {
        var user = Query(UserName);
        if (string.IsNullOrEmpty(user)) return null;
        var domain = Query(DomainName);
        try
        {
            var account = string.IsNullOrEmpty(domain) ? new NTAccount(user) : new NTAccount(domain, user);
            return (SecurityIdentifier)account.Translate(typeof(SecurityIdentifier));
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return FromLogon();
        }
    }

    /// <summary>Per gli account che Windows non traduce dal nome (es. aziendali senza rete): il SID scritto da Windows all'accesso, in una chiave di sola lettura per gli utenti.</summary>
    private static SecurityIdentifier? FromLogon()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\SessionData\{me.SessionId}");
        try
        {
            return key?.GetValue("LoggedOnUserSID") is string sid ? new SecurityIdentifier(sid) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? Query(int info)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, CurrentSession, info, out var buffer, out _)) return null;
        try { return Marshal.PtrToStringUni(buffer); }
        finally { WTSFreeMemory(buffer); }
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(IntPtr memory);
}
