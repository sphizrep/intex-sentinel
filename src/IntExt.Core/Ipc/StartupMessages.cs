using IntExt.Core.Startup;
using IntExt.Core.SystemServices;

namespace IntExt.Core.Ipc;

/// <summary>
/// Un programma che parte all'accesso. Id va rimandato con SetStartupEnabled. Path è l'eseguibile ricavato dal comando
/// (null se non si capisce); Trigger descrive quando parte un'attività pianificata.
/// </summary>
public sealed record StartupEntryDto(string Id, StartupLocation Location, string Name, string Command, string? Path, bool Enabled)
{
    public bool FileExists { get; init; } = true;
    public string? Publisher { get; init; }
    public string? Trigger { get; init; }
    public DateTimeOffset? DisabledSince { get; init; }

    /// <summary>Attività pianificata di Windows (cartella \Microsoft\): l'app la nasconde di norma.</summary>
    public bool IsWindows { get; init; }

    /// <summary>Dove Windows (e il Task Manager) tiene lo stato attivo/disattivato della voce.</summary>
    public string? StateLocation { get; init; }

    /// <summary>Null se la voce si può attivare o disattivare, altrimenti il motivo.</summary>
    public string? ProtectedReason { get; init; }
}

/// <summary>Risposta a GetStartupEntries. Problems: parti che non si sono potute leggere (es. attività pianificate).</summary>
public sealed record StartupDto(DateTimeOffset Time, IReadOnlyList<StartupEntryDto> Entries, IReadOnlyList<string> Problems);

/// <summary>Un servizio di Windows. Dependents: nomi dei servizi che dipendono da questo.</summary>
public sealed record ServiceDto(
    string Name,
    string DisplayName,
    ServiceStatus Status,
    ServiceStartMode StartMode,
    int ProcessId,
    IReadOnlyList<string> Dependents)
{
    public string? Description { get; init; }
    public string? Account { get; init; }
    public string? Path { get; init; }

    /// <summary>Il servizio accetta il comando di arresto (alcuni, come quelli in avvio, no).</summary>
    public bool CanStop { get; init; } = true;

    /// <summary>Null se si può arrestare e riconfigurare, altrimenti il motivo (avviarlo resta possibile).</summary>
    public string? ProtectedReason { get; init; }
}

public sealed record ServicesDto(DateTimeOffset Time, IReadOnlyList<ServiceDto> Services);
