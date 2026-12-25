namespace IntExt.Core.Preferences;

/// <summary>
/// «Rimetti le schede di … come all'inizio» (tasto destro su una riga di schede): toglie nomi scelti, schede nascoste e
/// ordine cambiato della sola riga indicata. Le altre righe restano come l'utente le ha sistemate.
/// </summary>
public static class TabRowReset
{
    /// <summary>La riga ha qualcosa di cambiato rispetto all'inizio?</summary>
    public static bool HasCustom(IReadOnlyDictionary<string, string> names, IReadOnlyCollection<string> hidden,
        IReadOnlyDictionary<string, List<string>> order, string row, IReadOnlyCollection<string> tabs) =>
        order.ContainsKey(row) || tabs.Any(t => names.ContainsKey(t) || hidden.Contains(t));

    /// <summary>Toglie le personalizzazioni della riga. Ritorna true se qualcosa è cambiato.</summary>
    public static bool Apply(IDictionary<string, string> names, IDictionary<string, string> origins, List<string> hidden,
        IDictionary<string, List<string>> order, string row, IReadOnlyCollection<string> tabs)
    {
        var changed = order.Remove(row);
        foreach (var tab in tabs)
        {
            changed |= names.Remove(tab);
            changed |= origins.Remove(tab);
            changed |= hidden.RemoveAll(h => h == tab) > 0;
        }
        return changed;
    }

    /// <summary>
    /// Mostra o nasconde una scheda. L'ultima scheda visibile della riga non si può nascondere: la riga resterebbe vuota.
    /// Ritorna true se l'elenco delle nascoste è cambiato.
    /// </summary>
    public static bool SetVisible(List<string> hidden, IReadOnlyCollection<string> tabs, string tab, bool visible)
    {
        if (visible) return hidden.RemoveAll(h => h == tab) > 0;
        if (hidden.Contains(tab) || !tabs.Contains(tab)) return false;
        if (tabs.Count(t => !hidden.Contains(t)) <= 1) return false;
        hidden.Add(tab);
        return true;
    }
}
