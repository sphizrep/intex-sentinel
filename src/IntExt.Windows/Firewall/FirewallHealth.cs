using System.Management;
using System.Runtime.Versioning;
using IntExt.Core.Security;
using Microsoft.Win32;

namespace IntExt.Windows.Firewall;

/// <summary>
/// Controlla che le regole create dall'app vengano davvero applicate: il Firewall di Windows deve essere acceso sulla rete
/// in uso e non sostituito da un firewall di un altro prodotto (es. una suite antivirus con firewall proprio). In quei casi
/// le regole restano nell'elenco del Firewall di Windows ma non fermano nulla. Solo lettura: non cambia nessuna impostazione.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class FirewallManager
{
    private static readonly (int Bit, string Key, Func<string> Label)[] Profiles =
    [
        (1, "DomainProfile", () => L.T("firewall-health.domain")),
        (2, "StandardProfile", () => L.T("firewall-health.private")),
        (4, "PublicProfile", () => L.T("firewall-health.public")),
    ];

    /// <summary>
    /// Null se le regole del Firewall di Windows sono in vigore sulla rete attuale; altrimenti il motivo, in italiano semplice.
    /// </summary>
    public static string? EnforcementProblem()
    {
        var problems = new List<string>();
        var others = OtherFirewalls();
        if (others.Count > 0)
            problems.Add(FirewallNames.TakenOver(others));

        try
        {
            var policy = Policy();
            var current = (int)policy.CurrentProfileTypes;
            var off = Profiles.Where(p => (current & p.Bit) != 0 && !ProfileEnabled(p.Key)).Select(p => p.Label()).ToList();
            if (off.Count > 0) problems.Add(L.T("firewall-health.windows-firewall-is-off-on-network", string.Join(L.T("firewall-health.and"), off)));
            if ((int)policy.LocalPolicyModifyState == 1)
                problems.Add(L.T("firewall-health.group-policy-makes-windows-firewall-ignore"));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidCastException
                                       or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // Stato non leggibile: si guarda solo il prodotto registrato.
        }
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>Acceso secondo i criteri di gruppo, se ci sono, altrimenti secondo l'impostazione locale (acceso se manca).</summary>
    private static bool ProfileEnabled(string key)
    {
        if (Registry.GetValue($@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\WindowsFirewall\{key}", "EnableFirewall", null) is int gp)
            return gp != 0;
        return Registry.GetValue(
            $@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{key}",
            "EnableFirewall", 1) is not int local || local != 0;
    }

    /// <summary>
    /// Firewall di altri prodotti registrati e accesi nel Centro sicurezza di Windows (lo stesso elenco di
    /// "Protezione firewall e della rete"). Vuoto se c'è solo il Firewall di Windows o se l'elenco non è leggibile.
    /// </summary>
    public static IReadOnlyList<string> OtherFirewalls()
    {
        var names = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState FROM FirewallProduct");
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    var name = item["displayName"] as string;
                    var state = Convert.ToUInt32(item["productState"] ?? 0u);
                    if (!string.IsNullOrWhiteSpace(name) && IsOn(state)) names.Add(name.Trim());
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException or PlatformNotSupportedException)
        {
            // Centro sicurezza assente (es. Windows Server) o non leggibile.
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>productState del Centro sicurezza: il secondo byte dice se il prodotto è acceso (0x10 o 0x11).</summary>
    public static bool IsOn(uint productState) => ((productState >> 8) & 0x10) != 0;
}
