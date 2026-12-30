namespace IntExt.Core.Preferences;

/// <summary>Una voce che si può mostrare nel mini pannello dell'icona.</summary>
public sealed record TrayPanelItem(string Id, string Label, string Tip);

/// <summary>
/// Mini pannello dall'icona vicino all'orologio (1.2.5): quali valori mostra, fino a <see cref="Max"/>, nell'ordine scelto.
/// Le prime tre voci compaiono come riquadri, le altre come righe. Lo stato della protezione e i pulsanti ci sono sempre.
/// </summary>
public static class TrayPanelItems
{
    public const int Max = 6;

    public static readonly IReadOnlyList<TrayPanelItem> All =
    [
        new("sys.cpu", "CPU", L.T("tray-panel-items.processor-use")),
        new("sys.memory", L.T("tray-panel-items.memory"), L.T("tray-panel-items.ram-in-use")),
        new("sys.temp", "Temp.", L.T("tray-panel-items.highest-temperature-read-by-sensors")),
        new("sys.disk", L.T("tray-panel-items.disk"), L.T("tray-panel-items.disk-active-time")),
        new("sys.power", L.T("tray-panel-items.power"), L.T("tray-panel-items.estimated-power-processor-and-graphics-card")),
        new("net.now", L.T("tray-panel-items.network-now"), L.T("tray-panel-items.data-being-received-and-sent-right")),
        new("net.blocked", L.T("tray-panel-items.stopped-in-24-hours"), L.T("tray-panel-items.attempts-to-reach-blocked-destinations-in")),
        new("net.pending", L.T("tray-panel-items.to-review"), L.T("tray-panel-items.blacklisted-destinations-waiting-for-block-or")),
        new("alerts.unread", L.T("tray-panel-items.unread-alerts"), L.T("tray-panel-items.alerts-since-you-last-opened-alert")),
        new("net.connections", L.T("tray-panel-items.active-connections"), L.T("tray-panel-items.connections-open-right-now")),
    ];

    /// <summary>Voci all'inizio: come nel mockup approvato.</summary>
    public static readonly IReadOnlyList<string> Default = ["sys.cpu", "sys.memory", "sys.temp", "net.now", "net.blocked", "alerts.unread"];

    public static bool IsKnown(string id) => All.Any(i => i.Id == id);

    /// <summary>Elenco da mostrare: quello salvato ripulito (sconosciute, doppioni, oltre il massimo); se vuoto, il predefinito.</summary>
    public static List<string> Effective(IReadOnlyList<string>? saved)
    {
        var list = (saved ?? []).Where(IsKnown).Distinct().Take(Max).ToList();
        return list.Count > 0 ? list : Default.ToList();
    }

    /// <summary>
    /// Accende o spegne una voce partendo dall'elenco mostrato. Ritorna il nuovo elenco, o null se il cambio non si può fare
    /// (già <see cref="Max"/> voci, oppure si toglierebbe l'ultima).
    /// </summary>
    public static List<string>? Toggle(IReadOnlyList<string>? saved, string id, bool on)
    {
        if (!IsKnown(id)) return null;
        var list = Effective(saved);
        if (on)
        {
            if (list.Contains(id)) return list;
            if (list.Count >= Max) return null;
            list.Add(id);
            return list;
        }
        if (!list.Contains(id)) return list;
        if (list.Count == 1) return null;
        list.Remove(id);
        return list;
    }
}
