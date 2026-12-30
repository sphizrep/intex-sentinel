namespace IntExt.Core.SystemServices;

/// <summary>Stato di un servizio, con gli stessi valori di Windows (SERVICE_STOPPED = 1 …).</summary>
public enum ServiceStatus { Unknown = 0, Stopped = 1, StartPending = 2, StopPending = 3, Running = 4, ContinuePending = 5, PausePending = 6, Paused = 7 }

/// <summary>Tipo di avvio. Boot e System valgono solo per i driver e non si scelgono dall'app.</summary>
public enum ServiceStartMode { Unknown, Boot, System, Automatic, AutomaticDelayed, Manual, Disabled }

public enum ServiceAction { Start, Stop, Restart }

public static class ServiceLabels
{
    /// <summary>I tipi di avvio che si possono scegliere dall'app.</summary>
    public static readonly IReadOnlyList<ServiceStartMode> SelectableModes =
        [ServiceStartMode.Automatic, ServiceStartMode.AutomaticDelayed, ServiceStartMode.Manual, ServiceStartMode.Disabled];

    public static string Label(ServiceStatus s) => s switch
    {
        ServiceStatus.Stopped => L.T("service-models.stopped"),
        ServiceStatus.StartPending => L.T("service-models.starting"),
        ServiceStatus.StopPending => L.T("service-models.stopping"),
        ServiceStatus.Running => L.T("service-models.running"),
        ServiceStatus.ContinuePending => L.T("service-models.resuming"),
        ServiceStatus.PausePending => L.T("service-models.pausing"),
        ServiceStatus.Paused => L.T("service-models.paused"),
        _ => L.T("service-models.unknown"),
    };

    public static string Label(ServiceStartMode m) => m switch
    {
        ServiceStartMode.Automatic => L.T("service-models.automatic"),
        ServiceStartMode.AutomaticDelayed => L.T("service-models.automatic-delayed"),
        ServiceStartMode.Manual => L.T("service-models.manual"),
        ServiceStartMode.Disabled => L.T("service-models.disabled"),
        ServiceStartMode.Boot => L.T("service-models.boot-driver"),
        ServiceStartMode.System => L.T("service-models.system-driver"),
        _ => L.T("service-models.unknown"),
    };

    public static string Label(ServiceAction a) => a switch
    {
        ServiceAction.Start => L.T("service-models.start"),
        ServiceAction.Stop => L.T("service-models.stop"),
        _ => L.T("service-models.restart"),
    };

    /// <summary>Dal valore "Start" del registro (0-4) e da "DelayedAutostart".</summary>
    public static ServiceStartMode FromRegistry(int? start, bool delayed) => start switch
    {
        0 => ServiceStartMode.Boot,
        1 => ServiceStartMode.System,
        2 => delayed ? ServiceStartMode.AutomaticDelayed : ServiceStartMode.Automatic,
        3 => ServiceStartMode.Manual,
        4 => ServiceStartMode.Disabled,
        _ => ServiceStartMode.Unknown,
    };

    /// <summary>Valore "Start" per ChangeServiceConfig e se va attivato l'avvio ritardato.</summary>
    public static (int Start, bool Delayed) ToWindows(ServiceStartMode m) => m switch
    {
        ServiceStartMode.Automatic => (2, false),
        ServiceStartMode.AutomaticDelayed => (2, true),
        ServiceStartMode.Manual => (3, false),
        ServiceStartMode.Disabled => (4, false),
        _ => throw new ArgumentOutOfRangeException(nameof(m), L.T("service-models.startup-type-not-allowed")),
    };
}
