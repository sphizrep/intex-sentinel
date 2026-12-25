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
        new("sys.cpu", "CPU", "uso del processore"),
        new("sys.memory", "Memoria", "RAM in uso"),
        new("sys.temp", "Temp.", "la temperatura più alta letta dai sensori"),
        new("sys.disk", "Disco", "tempo di attività dei dischi"),
        new("sys.power", "Consumo", "consumo stimato di processore e scheda video"),
        new("net.now", "Rete adesso", "dati ricevuti e inviati in questo momento"),
        new("net.blocked", "Fermati in 24 ore", "tentativi verso destinazioni bloccate nelle ultime 24 ore"),
        new("net.pending", "Da vagliare", "destinazioni in blacklist che aspettano Blocca o Consenti"),
        new("alerts.unread", "Avvisi da leggere", "avvisi arrivati dall'ultima volta che hai aperto il centro avvisi"),
        new("net.connections", "Connessioni attive", "connessioni aperte adesso"),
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
