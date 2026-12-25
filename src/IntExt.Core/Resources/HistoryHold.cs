namespace IntExt.Core.Resources;

/// <summary>
/// Il tratto fra l'ultimo minuto salvato e adesso nei grafici dello storico di sistema. Il servizio salva una volta al
/// minuto, quindi il minuto in corso (e quello appena finito, fino al salvataggio) non è ancora nel database: non è uno
/// "spento". Finché il servizio risponde e l'ultimo salvataggio è recente, quel tratto tiene l'ultimo valore salvato
/// invece di scendere a zero. Se mancano dati da più di <see cref="MaxLag"/> è un buco vero e resta "spento".
/// </summary>
public static class HistoryHold
{
    /// <summary>
    /// Ritardo normale massimo dei dati: il minuto in corso più un minuto di attesa del salvataggio, con un margine.
    /// Oltre, fra l'ultimo minuto salvato e adesso c'è un buco vero (servizio fermo, PC in sospensione).
    /// </summary>
    public static readonly TimeSpan MaxLag = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Gli intervalli che tengono l'ultimo valore: dopo l'ultimo con dati (<paramref name="last"/>), iniziati prima di
    /// adesso. Vuoto se l'ultimo salvataggio non è recente (<paramref name="savedUntil"/> più vecchio di
    /// <see cref="MaxLag"/>) o se l'ultimo intervallo con dati non contiene l'ultimo minuto salvato (il grafico guarda il
    /// passato: lì un buco resta un buco).
    /// </summary>
    public static (int From, int To, int Last)? Trailing(IReadOnlyList<DateTimeOffset> starts, IReadOnlyList<bool> hasData,
        int bucketSeconds, DateTimeOffset now, DateTimeOffset? savedUntil)
    {
        if (savedUntil is not { } saved || now - saved > MaxLag || saved > now.AddMinutes(1)) return null;
        var n = Math.Min(starts.Count, hasData.Count);
        var last = -1;
        for (var i = n - 1; i >= 0; i--)
            if (hasData[i]) { last = i; break; }
        if (last < 0) return null;
        var lastEnd = starts[last].AddSeconds(Math.Max(1, bucketSeconds));
        if (lastEnd < saved || starts[last] >= saved) return null;
        var to = last;
        while (to + 1 < n && starts[to + 1] < now) to++;
        return to == last ? null : (last + 1, to, last);
    }
}
