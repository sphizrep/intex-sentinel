namespace IntExt.Core.Preferences;

/// <summary>Una delle quattro sezioni principali che si possono nascondere (La mia pagina resta sempre).</summary>
/// <param name="Id">Nome del pulsante in alto nella finestra (SectionNet, SectionHome, SectionSys, SectionOps).</param>
/// <param name="Audience">A chi serve, in parole semplici: «Per tutti», «Per chi è curioso», «Per chi se ne intende».</param>
public sealed record MainSection(string Id, string Name, string Description, string Audience);

/// <summary>
/// Sezioni principali mostrate o nascoste (1.2.5): si scelgono al primo avvio («Cosa vuoi vedere nell'app?») e in
/// Impostazioni › Generale; all'inizio sono tutte accese. Nascondere una sezione toglie solo il pulsante in alto: la
/// protezione, gli avvisi e gli storici continuano come prima, e le sue pagine non vengono costruite finché non si aprono.
/// </summary>
public static class MainSections
{
    /// <summary>Le quattro sezioni nell'ordine della guida: da quella per tutti a quella per esperti.</summary>
    public static readonly IReadOnlyList<MainSection> All =
    [
        new("SectionSys", "Sistema",
            "Come sta il PC: uso di processore e memoria, temperature, dischi, programmi in esecuzione e all'avvio.", "Per tutti"),
        new("SectionNet", "Rete",
            "Con chi comunica il PC: mappa, connessioni attive, traffico per programma, destinazioni bloccate e storico.", "Per chi è curioso"),
        new("SectionHome", "Rete di casa",
            "I dispositivi collegati alla tua rete, il router, il Wi-Fi e la qualità del collegamento.", "Per chi è curioso"),
        new("SectionOps", "Strumenti",
            "Ping, traceroute, DNS, analisi delle porte, RiR Query e test di velocità tra due PC.", "Per chi se ne intende"),
    ];

    /// <summary>Ordine dei pulsanti nella barra in alto (dopo La mia pagina).</summary>
    public static readonly IReadOnlyList<string> BarOrder = ["SectionNet", "SectionHome", "SectionSys", "SectionOps"];

    public static bool IsKnown(string id) => All.Any(s => s.Id == id);

    /// <summary>Toglie dall'elenco salvato nomi sconosciuti e doppioni. Ritorna true se l'elenco è cambiato.</summary>
    public static bool Clean(List<string> hidden)
    {
        var cleaned = hidden.Where(IsKnown).Distinct().ToList();
        if (cleaned.SequenceEqual(hidden)) return false;
        hidden.Clear();
        hidden.AddRange(cleaned);
        return true;
    }

    /// <summary>
    /// Sezione da aprire: quella voluta se è visibile, altrimenti la prima visibile nella barra; null se sono tutte
    /// nascoste (allora resta La mia pagina).
    /// </summary>
    public static string? Fallback(IReadOnlyCollection<string> hidden, string? preferred)
    {
        if (preferred is not null && IsKnown(preferred) && !hidden.Contains(preferred)) return preferred;
        return BarOrder.FirstOrDefault(id => !hidden.Contains(id));
    }

    /// <summary>Accende o spegne una sezione nell'elenco delle nascoste. Ritorna true se qualcosa è cambiato.</summary>
    public static bool Set(List<string> hidden, string id, bool visible)
    {
        if (!IsKnown(id)) return false;
        if (visible) return hidden.Remove(id);
        if (hidden.Contains(id)) return false;
        hidden.Add(id);
        return true;
    }
}
