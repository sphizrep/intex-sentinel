namespace IntExt.Core.Blacklists;

/// <summary>
/// Età delle copie locali scaricate solo a mano (blacklist e database ASN): oltre 7 giorni compare un avviso giallo,
/// senza scaricare nulla. Dalla 0.20.0 nessuna lista si aggiorna da sola.
/// </summary>
public static class ListFreshness
{
    /// <summary>Oltre questa età una lista è "vecchia" e la pagina lo dice.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(7);

    /// <summary>True se la lista non è mai stata scaricata o ha più di 7 giorni.</summary>
    public static bool IsStale(DateTimeOffset? lastUpdate, DateTimeOffset now) => lastUpdate is not { } t || now - t > StaleAfter;

    /// <summary>"oggi", "ieri", "3 giorni fa", "mai".</summary>
    public static string Age(DateTimeOffset? lastUpdate, DateTimeOffset now)
    {
        if (lastUpdate is not { } t) return L.T("list-freshness.never");
        var days = (int)Math.Floor((now.LocalDateTime.Date - t.LocalDateTime.Date).TotalDays);
        return days <= 0 ? L.T("list-freshness.today") : days == 1 ? L.T("list-freshness.yesterday") : L.T("list-freshness.days-ago", days);
    }
}
