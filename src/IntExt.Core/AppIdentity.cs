namespace IntExt.Core;

/// <summary>
/// Nomi condivisi tra servizio e app: devono restare stabili perché finiscono
/// nel Firewall di Windows, nel registro dei servizi e nella named pipe.
/// Dalla 0.20 l'app si chiama InteX Sentinel (prima Int/Ext Monitor): cambia solo <see cref="DisplayName"/>.
/// I nomi tecnici "IntExtMonitor" (servizio, pipe, cartelle dati, eseguibile, regole firewall) restano quelli
/// di prima, così l'aggiornamento non deve spostare dati né ricreare blocchi (scelta dell'utente, 2026-12-12).
/// </summary>
public static class AppIdentity
{
    /// <summary>Nome che vede l'utente (titoli, area di notifica, notifiche, installer).</summary>
    public const string DisplayName = "InteX Sentinel";

    /// <summary>Nome visibile fino alla 0.19 (oggi resta solo negli script di installazione, per togliere il vecchio collegamento).</summary>
    public const string LegacyDisplayName = "Int/Ext Monitor";

    /// <summary>Nome del servizio Windows (sc.exe, services.msc).</summary>
    public const string ServiceName = "IntExtMonitor";

    /// <summary>Named pipe tra servizio elevato e app utente.</summary>
    public const string PipeName = "IntExtMonitor.Pipe";

    /// <summary>Prefisso di ogni regola firewall creata dall'app: serve a riconoscerle e a rimuoverle.</summary>
    public const string FirewallRulePrefix = "IntExtMonitor";

    /// <summary>Mutex che garantisce una sola app utente per sessione di Windows ("Local\" = per utente connesso).</summary>
    public const string SingleInstanceMutexName = @"Local\IntExtMonitor.App";

    /// <summary>Evento con cui una seconda istanza chiede alla prima di aprire la dashboard.</summary>
    public const string ShowDashboardEventName = @"Local\IntExtMonitor.ShowDashboard";

    /// <summary>Argomento da riga di comando che avvia l'eseguibile in modalità servizio.</summary>
    public const string ServiceSwitch = "--service";

    public static string FirewallRuleName(string remoteAddress) =>
        $"{FirewallRulePrefix} – Blocca {remoteAddress}";

    public static bool IsServiceMode(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, ServiceSwitch, StringComparison.OrdinalIgnoreCase));

    /// <summary>Avvio automatico all'accesso: l'app parte solo nell'area di notifica, senza aprire la dashboard.</summary>
    public const string TraySwitch = "--tray";

    public static bool IsTrayMode(IEnumerable<string> args) =>
        args.Any(a => string.Equals(a, TraySwitch, StringComparison.OrdinalIgnoreCase));
}
