using System.Text.RegularExpressions;
using IntExt.Core.Ipc;

namespace IntExt.Core.SystemServices;

/// <summary>
/// Servizi che l'app non arresta, non riavvia e a cui non cambia il tipo di avvio (avviarli invece è permesso):
/// <list type="bullet">
/// <item>servizi critici di Windows: fermarli blocca il PC, la rete o l'accesso;</item>
/// <item>antivirus, Sicurezza di Windows e Firewall: un programma malevolo potrebbe voler usare l'app per spegnerli;</item>
/// <item>Windows Update: senza aggiornamenti il PC resta esposto;</item>
/// <item>InteX Sentinel stesso.</item>
/// </list>
/// I servizi "per utente" (es. CDPUserSvc_4a8f2) valgono con il loro nome di base.
/// </summary>
public static partial class ProtectedServices
{
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "EventLog", "EventSystem", "Schedule", "ProfSvc", "Power",
        "PlugPlay", "BrokerInfrastructure", "CoreMessagingRegistrar", "SystemEventsBroker", "TimeBrokerSvc", "gpsvc",
        "Winmgmt", "CryptSvc", "KeyIso", "VaultSvc", "Appinfo", "UserManager", "StateRepository", "AudioEndpointBuilder",
        "Dhcp", "Dnscache", "nsi", "NlaSvc", "Wcmsvc", "BFE", "msiserver", "sppsvc", "camsvc",
    };

    private static readonly HashSet<string> Security = new(StringComparer.OrdinalIgnoreCase)
    {
        "mpssvc", "WinDefend", "WdNisSvc", "Sense", "MDCoreSvc", "SecurityHealthService", "wscsvc", "SgrmBroker",
        "webthreatdefsvc", "webthreatdefusersvc", "AppIDSvc", "EFS", "ekrn", "EraAgentSvc",
    };

    private static readonly HashSet<string> Updates = new(StringComparer.OrdinalIgnoreCase)
    {
        "wuauserv", "UsoSvc", "WaaSMedicSvc", "TrustedInstaller", "BITS",
    };

    /// <summary>Nome senza il suffisso dei servizi per utente ("CDPUserSvc_4a8f2" → "CDPUserSvc").</summary>
    public static string BaseName(string name)
    {
        var m = PerUserSuffix().Match(name);
        return m.Success ? m.Groups[1].Value : name;
    }

    /// <summary>Null se il servizio si può arrestare e riconfigurare, altrimenti il motivo da mostrare.</summary>
    public static string? Reason(string name)
    {
        var baseName = BaseName(name);
        if (string.Equals(baseName, AppIdentity.ServiceName, StringComparison.OrdinalIgnoreCase))
            return "È il servizio di InteX Sentinel stesso: per fermarlo usa \"Esci\" dal menu dell'icona.";
        if (Security.Contains(baseName))
            return "Fa parte dell'antivirus, del Firewall o della sicurezza di Windows: l'app non lo arresta e non lo modifica, " +
                   "così nessun programma può usarla per spegnere le difese del PC.";
        if (Updates.Contains(baseName))
            return "Serve a Windows Update: l'app non lo arresta e non lo disabilita, per non lasciare il PC senza aggiornamenti di sicurezza.";
        if (Critical.Contains(baseName))
            return "È un servizio critico di Windows: arrestarlo o disabilitarlo può bloccare il PC, la rete o l'accesso.";
        return null;
    }

    /// <summary>
    /// Null se l'azione si può fare sul servizio <paramref name="target"/>, altrimenti il motivo.
    /// <paramref name="all"/> serve per i servizi che dipendono da quello da arrestare.
    /// </summary>
    public static string? Check(ServiceAction action, ServiceDto target, IReadOnlyList<ServiceDto> all)
    {
        if (action == ServiceAction.Start)
        {
            if (target.StartMode == ServiceStartMode.Disabled)
                return $"{target.DisplayName} è disabilitato: prima cambia il tipo di avvio.";
            return target.Status is ServiceStatus.Running or ServiceStatus.StartPending
                ? $"{target.DisplayName} è già in esecuzione." : null;
        }
        if ((target.ProtectedReason ?? Reason(target.Name)) is { } reason) return reason;
        if (action == ServiceAction.Restart && target.StartMode == ServiceStartMode.Disabled)
            return $"{target.DisplayName} è disabilitato: dopo l'arresto non si potrebbe riavviare.";
        if (target.Status is ServiceStatus.Stopped or ServiceStatus.StopPending)
            return $"{target.DisplayName} è già arrestato.";
        // Arrestare un servizio ferma anche quelli che dipendono da lui: nessuno di loro deve essere protetto.
        foreach (var dependent in RunningDependents(target, all))
            if ((dependent.ProtectedReason ?? Reason(dependent.Name)) is not null)
                return $"Arrestare {target.DisplayName} fermerebbe anche {dependent.DisplayName}, che è protetto.";
        return null;
    }

    public static string? CheckStartMode(ServiceDto target, ServiceStartMode mode)
    {
        if (!ServiceLabels.SelectableModes.Contains(mode)) return "Tipo di avvio non consentito.";
        return target.ProtectedReason ?? Reason(target.Name);
    }

    /// <summary>Servizi in esecuzione che dipendono (anche indirettamente) da <paramref name="target"/>.</summary>
    public static IReadOnlyList<ServiceDto> RunningDependents(ServiceDto target, IReadOnlyList<ServiceDto> all)
    {
        var byName = all.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { target.Name };
        var queue = new Queue<string>(target.Dependents);
        var result = new List<ServiceDto>();
        while (queue.Count > 0)
        {
            var name = queue.Dequeue();
            if (!seen.Add(name) || !byName.TryGetValue(name, out var s)) continue;
            if (s.Status is not ServiceStatus.Stopped) result.Add(s);
            foreach (var d in s.Dependents) queue.Enqueue(d);
        }
        return result;
    }

    [GeneratedRegex(@"^(.+)_[0-9a-fA-F]{4,8}$")]
    private static partial Regex PerUserSuffix();
}
