using IntExt.Core.Alerts;

namespace IntExt.App;

/// <summary>
/// Centro avvisi dell'app (0.23.0): una sola copia del registro degli avvisi (<see cref="AlertJournal"/>), riempita da
/// <see cref="AlertNotifier"/> per ogni avviso, anche a dashboard chiusa, e salvata sul PC.
/// </summary>
public static class AlertLog
{
    public static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "alerts.json");

    private static AlertJournal? _shared;

    public static AlertJournal Shared => _shared ??= AlertJournal.Load(FilePath);

    /// <summary>Scatta (anche da altri thread) quando arriva un avviso o l'elenco viene svuotato.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static void Add(AlertCategory category, string title, string text, string? key = null, string? address = null,
        string? group = null, DateTimeOffset? time = null, string? program = null)
    {
        if (Shared.Add(time ?? DateTimeOffset.Now, category, title, text, key, address, group, program) is null) return;
        Save();
        ChangedEvent.Handlers?.Invoke();
    }

    public static void Clear()
    {
        Shared.Clear();
        Save();
        ChangedEvent.Handlers?.Invoke();
    }

    private static void Save()
    {
        try
        {
            Shared.Save(FilePath);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            CrashLog.Write("Salvataggio del centro avvisi", ex);
        }
    }

    /// <summary>Nome del tipo come nel filtro del centro avvisi.</summary>
    public static string Label(AlertCategory category) => category switch
    {
        AlertCategory.Blacklist => "Blacklist",
        AlertCategory.Traffic => "Traffico",
        AlertCategory.Quota => "Quote",
        AlertCategory.Sensor => "Sensori",
        AlertCategory.Disk => "Dischi",
        AlertCategory.HomeNetwork => "Rete di casa",
        AlertCategory.Wifi => "Wi-Fi",
        AlertCategory.NewProgram => "Programmi nuovi",
        AlertCategory.Confirmation => "Conferme",
        _ => category.ToString(),
    };

    /// <summary>Pagina da cui viene l'avviso, come la mostra la colonna "Dove".</summary>
    public static string Place(AlertEntry e) => e.Category switch
    {
        AlertCategory.Blacklist => "Rete › Protezione",
        AlertCategory.Traffic => "Rete › Protezione › Firewall e soglie",
        AlertCategory.Quota => "Rete › Protezione › Programmi e quote",
        AlertCategory.Sensor => "Sistema › Sensori",
        AlertCategory.Disk => "Sistema › Dischi",
        AlertCategory.HomeNetwork => e.Key?.StartsWith("router-", StringComparison.Ordinal) == true ? "Rete di casa › Sentinella e router"
            : e.Key?.StartsWith("sentinel-", StringComparison.Ordinal) == true ? "Rete di casa › Sentinella e router"
            : "Rete di casa › Dispositivi",
        AlertCategory.Wifi => "Rete di casa › Collegamento",
        AlertCategory.NewProgram => "Rete › Protezione › Programmi e quote",
        AlertCategory.Confirmation => "Avvisi › Registro azioni",
        _ => "",
    };
}
