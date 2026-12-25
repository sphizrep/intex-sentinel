namespace IntExt.Core.Blacklists;

/// <summary>Che cosa fa l'app quando una connessione va verso una destinazione di una lista.</summary>
public enum ListMode
{
    /// <summary>Lista spenta: non viene scaricata né confrontata.</summary>
    Off,

    /// <summary>Solo nota: la connessione mostra la lista, ma nessun avviso.</summary>
    Note,

    /// <summary>Avviso con Blocca e Consenti (comportamento di sempre).</summary>
    Alert,

    /// <summary>Blocco automatico: alla prima connessione il servizio blocca subito e avvisa dopo.</summary>
    AutoBlock,
}

/// <summary>Comportamento scelto per una lista. Preventive = indirizzi bloccati in anticipo, prima di qualsiasi connessione.</summary>
public sealed record ListPolicy(string ListId, ListMode Mode, bool Preventive)
{
    /// <summary>La nuova scelta protegge meno di questa: un comportamento più debole, o il blocco preventivo che si spegne.</summary>
    public bool IsLoweredBy(ListMode mode, bool preventive) => mode < Mode || Preventive && !(preventive && mode != ListMode.Off);
}

/// <summary>
/// Comportamento di ogni lista dello scudo. Le opzioni di blocco automatico e preventivo sono spente di default:
/// senza una scelta esplicita ogni lista è "Avviso", come prima della fase 3.
/// Thread-safe.
/// </summary>
public sealed class ShieldSettings(IEnumerable<ListPolicy>? saved = null)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, ListPolicy> _policies =
        (saved ?? []).Where(p => !string.IsNullOrWhiteSpace(p.ListId)).GroupBy(p => p.ListId).ToDictionary(g => g.Key, g => g.Last());

    public event Action<IReadOnlyList<ListPolicy>>? Changed;

    public static ListPolicy Default(string listId) => new(listId, ListMode.Alert, false);

    public ListPolicy For(string listId)
    {
        lock (_lock) return _policies.TryGetValue(listId, out var p) ? p : Default(listId);
    }

    public IReadOnlyDictionary<string, ListMode> Modes
    {
        get { lock (_lock) return _policies.ToDictionary(kv => kv.Key, kv => kv.Value.Mode); }
    }

    public IReadOnlyList<ListPolicy> All
    {
        get { lock (_lock) return _policies.Values.OrderBy(p => p.ListId, StringComparer.Ordinal).ToList(); }
    }

    /// <summary>Salva la scelta. Una lista spenta non può avere il blocco preventivo. Ritorna la politica salvata.</summary>
    public ListPolicy Set(string listId, ListMode mode, bool preventive)
    {
        var policy = new ListPolicy(listId, mode, preventive && mode != ListMode.Off);
        lock (_lock) _policies[listId] = policy;
        Changed?.Invoke(All);
        return policy;
    }
}

/// <summary>Che cosa fare per una connessione verso una destinazione segnalata.</summary>
public enum ShieldAction
{
    /// <summary>Niente: nessuna lista attiva, solo liste in "solo nota", oppure destinazione già bloccata.</summary>
    None,

    /// <summary>Avviso con Blocca e Consenti.</summary>
    Alert,

    /// <summary>Blocco subito, avviso dopo (lista con blocco automatico).</summary>
    AutoBlock,

    /// <summary>Blocco subito, avviso dopo (lista con blocco preventivo).</summary>
    PreventiveBlock,
}

public static class ShieldDecision
{
    /// <summary>
    /// Regole dello scudo: una destinazione Consentita nelle Vagliate non viene mai bloccata in automatico (segue le regole
    /// degli alert); una già Bloccata non serve toccarla; altrimenti vince la lista più severa: preventivo, poi blocco
    /// automatico, poi avviso. Le liste in "solo nota" non avvisano.
    /// </summary>
    public static ShieldAction Decide(IReadOnlyList<ListHit> hits, Func<string, ListPolicy> policy, Ipc.VettedStatus? status)
    {
        if (hits.Count == 0 || status == Ipc.VettedStatus.Blocked) return ShieldAction.None;
        var active = hits.Where(h => h.Mode != ListMode.Off).ToList();
        if (active.Count == 0) return ShieldAction.None;
        var alerts = active.Any(h => h.Mode is ListMode.Alert or ListMode.AutoBlock) || active.Any(h => policy(h.Id).Preventive);
        if (status == Ipc.VettedStatus.Allowed) return alerts ? ShieldAction.Alert : ShieldAction.None;
        if (active.Any(h => policy(h.Id).Preventive)) return ShieldAction.PreventiveBlock;
        if (active.Any(h => h.Mode == ListMode.AutoBlock)) return ShieldAction.AutoBlock;
        return alerts ? ShieldAction.Alert : ShieldAction.None;
    }
}
