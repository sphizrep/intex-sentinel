using IntExt.Core.Ipc;
using IntExt.Core.SystemServices;
using IntExt.Windows.Startup;
using IntExt.Windows.SystemServices;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Startup;

/// <summary>
/// Pagina Avvio e servizi: legge programmi all'avvio e servizi quando l'app li chiede, e li modifica dopo i controlli
/// sulle voci protette. Gira nel servizio (SYSTEM) perché le voci di sistema e i servizi richiedono l'amministratore.
/// </summary>
public sealed class StartupServicesModule(ServiceOptions options, ILogger<StartupServicesModule> logger)
{
    private readonly StartupManager _startup = new(options.AllowedUser.Value);
    private readonly Lock _lock = new();

    public StartupDto ReadStartup()
    {
        lock (_lock) return _startup.Read();
    }

    public string? SetStartupEnabled(string? id, bool enabled)
    {
        if (string.IsNullOrEmpty(id)) return L.T("startup-services-module.no-startup-item-given");
        lock (_lock)
        {
            var error = _startup.SetEnabled(id, enabled);
            if (error is null) logger.LogInformation("Avvio automatico {Action} su richiesta dell'utente: {Id}", enabled ? "attivato" : "disattivato", id);
            return error;
        }
    }

    public static ServicesDto ReadServices() => ServiceManager.Read();

    public string? Control(string? name, ServiceAction action)
    {
        var (target, all, error) = Find(name);
        if (target is null) return error;
        if (ProtectedServices.Check(action, target, all) is { } refused) return refused;
        // Prima si fermano i dipendenti più lontani, poi quelli diretti.
        var dependents = action == ServiceAction.Start ? []
            : ProtectedServices.RunningDependents(target, all).Select(d => d.Name).Reverse().ToList();
        var result = action switch
        {
            ServiceAction.Start => ServiceManager.Start(target.Name),
            ServiceAction.Stop => ServiceManager.Stop(target.Name, dependents, TimeSpan.FromSeconds(5)),
            _ => ServiceManager.Stop(target.Name, dependents, TimeSpan.FromSeconds(20)) ?? ServiceManager.Start(target.Name),
        };
        logger.LogInformation("Servizio {Name}: richiesta di {Action} dall'utente{Deps} — {Result}", target.Name, ServiceLabels.Label(action),
            dependents.Count > 0 ? $" (anche {string.Join(", ", dependents)})" : "", result ?? "riuscito");
        return result;
    }

    public string? SetStartMode(string? name, ServiceStartMode? mode)
    {
        if (mode is not { } m) return L.T("startup-services-module.no-startup-type-given");
        var (target, _, error) = Find(name);
        if (target is null) return error;
        if (ProtectedServices.CheckStartMode(target, m) is { } refused) return refused;
        var result = ServiceManager.SetStartMode(target.Name, m);
        logger.LogInformation("Servizio {Name}: tipo di avvio {From} → {To} su richiesta dell'utente — {Result}",
            target.Name, ServiceLabels.Label(target.StartMode), ServiceLabels.Label(m), result ?? "riuscito");
        return result;
    }

    private static (ServiceDto? Target, IReadOnlyList<ServiceDto> All, string? Error) Find(string? name)
    {
        if (string.IsNullOrEmpty(name)) return (null, [], L.T("startup-services-module.no-service-given"));
        var all = ServiceManager.Read().Services;
        var target = all.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        return (target, all, target is null ? L.T("startup-services-module.service-no-longer-exists-refresh-list") : null);
    }
}
