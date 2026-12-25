using System.Runtime.Versioning;

namespace IntExt.Windows;

[SupportedOSPlatform("windows")]
public static class PlatformInfo
{
    /// <summary>True se il processo corrente gira con privilegi di amministratore.</summary>
    public static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        var principal = new System.Security.Principal.WindowsPrincipal(identity);
        return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }
}
