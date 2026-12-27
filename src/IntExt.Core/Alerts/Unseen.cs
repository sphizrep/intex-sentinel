namespace IntExt.Core.Alerts;

/// <summary>
/// Quanti avvisi di un elenco (il più nuovo in cima) non sono ancora stati visti. Si ricorda l'ultimo avviso visto,
/// non l'ora in cui lo si è guardato: con l'ora, un orologio del PC corretto all'indietro teneva spento il pallino
/// dei nuovi avvisi per tutta la durata del salto.
/// </summary>
public static class Unseen
{
    /// <summary>
    /// Gli avvisi sopra <paramref name="lastSeen"/>. Tutti se non se ne era ancora visto nessuno (null) o se quello
    /// visto non è più nell'elenco (ne sono arrivati così tanti da farlo uscire).
    /// </summary>
    public static int Count<T>(IReadOnlyList<T>? newestFirst, T? lastSeen) where T : class
    {
        if (newestFirst is null) return 0;
        if (lastSeen is null) return newestFirst.Count;
        for (var i = 0; i < newestFirst.Count; i++)
            if (ReferenceEquals(newestFirst[i], lastSeen)) return i;
        return newestFirst.Count;
    }
}
