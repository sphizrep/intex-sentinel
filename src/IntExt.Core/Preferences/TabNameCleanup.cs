namespace IntExt.Core.Preferences;

/// <summary>
/// Nomi delle schede scelti dall'utente (tasto destro › Rinomina la scheda) che non valgono più dopo un aggiornamento (1.0.1).
/// Ogni nome ricorda il nome originale della scheda nel momento in cui è stato scelto: se l'app dà poi alla scheda un nome
/// diverso (la pagina è cambiata, unita o spostata) il nome scelto va via, perché parlava della pagina di prima. Per esempio
/// «Gestione Rete», dato alla vecchia scheda «Gestione», non resta sulla scheda «Firewall e soglie».
/// </summary>
public static class TabNameCleanup
{
    /// <summary>
    /// Schede che hanno cambiato nome o contenuto dalla 0.23.0 alla 1.0.1. Un nome salvato prima della 1.0.1 non ricorda il nome
    /// originale: su queste schede va via, sulle altre resta (e da qui in poi ricorda il nome originale attuale).
    /// </summary>
    public static readonly IReadOnlySet<string> RelabeledBefore101 = new HashSet<string>(StringComparer.Ordinal)
    {
        "NavApps", "NavBlacklist", "NavConnections", "NavHomeRouter", "NavLan", "NavNetControl", "NavNetwork",
        "NavOpsPing", "NavOpsPorts", "NavOpsRir", "NavProcesses", "NavSystem",
    };

    /// <summary>
    /// Toglie da <paramref name="names"/> i nomi che non valgono più e tiene <paramref name="origins"/> allineato.
    /// <paramref name="originals"/> = nome originale attuale di ogni scheda che esiste. Restituisce le schede il cui nome
    /// scelto è stato tolto e se c'è qualcosa da salvare.
    /// </summary>
    public static (IReadOnlyList<string> Removed, bool Changed) Clean(IDictionary<string, string> names, IDictionary<string, string> origins,
        IReadOnlyDictionary<string, string> originals)
    {
        var removed = new List<string>();
        var changed = false;
        foreach (var (tab, _) in names.ToList())
        {
            var stale = !originals.TryGetValue(tab, out var original) // scheda tolta o unita a un'altra
                        || (origins.TryGetValue(tab, out var origin) ? origin != original : RelabeledBefore101.Contains(tab));
            if (stale)
            {
                names.Remove(tab);
                origins.Remove(tab);
                removed.Add(tab);
                changed = true;
            }
            else if (!origins.ContainsKey(tab))
            {
                origins[tab] = original!;
                changed = true;
            }
        }
        foreach (var tab in origins.Keys.Where(t => !names.ContainsKey(t)).ToList())
        {
            origins.Remove(tab);
            changed = true;
        }
        return (removed, changed);
    }
}
