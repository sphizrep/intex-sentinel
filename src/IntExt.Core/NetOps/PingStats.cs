namespace IntExt.Core.NetOps;

/// <summary>
/// Riepilogo di una serie di ping: inviati, ricevuti, persi, tempo minimo/medio/massimo e variazione (jitter,
/// media delle differenze tra due risposte consecutive, come in RFC 3550 senza la media mobile).
/// </summary>
public sealed record PingStats(int Sent, int Received, double? Min, double? Avg, double? Max, double? Jitter, double? Last)
{
    public int Lost => Sent - Received;

    /// <summary>Percentuale persa, 0-100 (0 se non si è inviato nulla).</summary>
    public double LossPercent => Sent == 0 ? 0 : 100.0 * Lost / Sent;

    public static readonly PingStats Empty = new(0, 0, null, null, null, null, null);

    /// <summary>Statistiche dai tempi di risposta in millisecondi; null = nessuna risposta (persa).</summary>
    public static PingStats Of(IReadOnlyList<double?> replies)
    {
        if (replies.Count == 0) return Empty;
        var ok = replies.Where(r => r.HasValue).Select(r => r!.Value).ToList();
        double? jitter = null;
        if (ok.Count >= 2)
        {
            double sum = 0;
            for (var i = 1; i < ok.Count; i++) sum += Math.Abs(ok[i] - ok[i - 1]);
            jitter = sum / (ok.Count - 1);
        }
        return new PingStats(replies.Count, ok.Count,
            ok.Count > 0 ? ok.Min() : null, ok.Count > 0 ? ok.Average() : null, ok.Count > 0 ? ok.Max() : null, jitter, replies[^1]);
    }

    /// <summary>Giudizio in parole, per chi non sa che cosa sia un buon ping.</summary>
    public string Verdict(TargetScope scope)
    {
        if (Sent == 0) return L.T("ping-stats.no-tests");
        if (Received == 0) return L.T("ping-stats.no-answer-off-unreachable-or-doesnt");
        var lan = scope is TargetScope.Local or TargetScope.Loopback;
        var (good, fair) = lan ? (5.0, 30.0) : (40.0, 120.0);
        var quality = Avg <= good ? L.T("ping-stats.excellent") : Avg <= fair ? L.T("ping-stats.good") : L.T("ping-stats.slow");
        var loss = LossPercent switch
        {
            0 => L.T("ping-stats.nothing-lost"),
            < 2 => L.T("ping-stats.hardly-any-loss"),
            < 10 => L.T("ping-stats.some-loss"),
            _ => L.T("ping-stats.heavy-loss"),
        };
        return $"{quality}, {loss}";
    }
}

/// <summary>
/// Un passaggio del traceroute ripetuto (stile MTR): l'indirizzo che risponde a quel numero di salti e le statistiche
/// delle risposte di tutte le prove. Un passaggio che non risponde mai è normale (molti router ignorano queste prove);
/// conta la perdita che continua fino all'ultimo passaggio.
/// </summary>
public sealed class HopStats(int ttl)
{
    private readonly List<double?> _replies = new();

    public int Ttl { get; } = ttl;

    /// <summary>Ultimo indirizzo che ha risposto a questo numero di salti (può cambiare: percorsi bilanciati).</summary>
    public string? Address { get; private set; }

    /// <summary>Tutti gli indirizzi visti a questo salto, nell'ordine.</summary>
    public List<string> Addresses { get; } = new();

    public string? HostName { get; set; }

    /// <summary>True se a questo salto ha risposto la destinazione stessa.</summary>
    public bool IsDestination { get; private set; }

    public IReadOnlyList<double?> Replies => _replies;

    public PingStats Stats => PingStats.Of(_replies);

    /// <summary>Aggiunge una prova: chi ha risposto (null = nessuno) e in quanto tempo.</summary>
    public void Add(string? address, double? ms, bool destination)
    {
        _replies.Add(address is null ? null : ms ?? 0);
        if (address is null) return;
        Address = address;
        if (!Addresses.Contains(address)) Addresses.Add(address);
        if (destination) IsDestination = true;
    }
}

/// <summary>Quanto pesa la perdita di un passaggio: decide il colore nella tabella del percorso.</summary>
public enum HopLossLevel
{
    /// <summary>Niente da segnalare: nessuna perdita, oppure un router intermedio che non risponde mai.</summary>
    None,

    /// <summary>Persa meno della metà delle prove.</summary>
    Low,

    /// <summary>Persa la metà delle prove o più.</summary>
    High,
}

/// <summary>Lettura di un percorso: dove si perde (se si perde) e cosa significa.</summary>
public static class RouteVerdict
{
    /// <summary>Da questa percentuale persa in su la perdita è <see cref="HopLossLevel.High"/>.</summary>
    public const double HighLossPercent = 50;

    /// <summary>
    /// Livello della perdita di un passaggio. Un passaggio intermedio che non risponde mai (dopo di lui qualcuno
    /// risponde) non si segnala: è un router che ignora le prove. Se tace la fine del percorso, la perdita conta.
    /// </summary>
    public static HopLossLevel LossLevel(IReadOnlyList<HopStats> hops, int index)
    {
        var stats = hops[index].Stats;
        if (stats.Lost == 0) return HopLossLevel.None;
        if (stats.Received == 0)
            for (var i = index + 1; i < hops.Count; i++)
                if (hops[i].Stats.Received > 0) return HopLossLevel.None;
        return stats.LossPercent >= HighLossPercent ? HopLossLevel.High : HopLossLevel.Low;
    }

    /// <summary>
    /// Primo salto da cui la perdita prosegue fino alla destinazione (null se non c'è perdita reale).
    /// Una perdita solo su un passaggio intermedio, con quelli dopo a posto, è il router che limita le risposte: non conta.
    /// </summary>
    public static int? LossStart(IReadOnlyList<HopStats> hops, double threshold = 5)
    {
        var answered = hops.Where(h => h.Stats.Received > 0).ToList();
        if (answered.Count == 0) return null;
        var last = answered[^1];
        if (last.Stats.LossPercent < threshold) return null;
        var start = last.Ttl;
        for (var i = answered.Count - 2; i >= 0; i--)
        {
            if (answered[i].Stats.LossPercent < threshold) break;
            start = answered[i].Ttl;
        }
        return start;
    }

    /// <summary>Frase per l'utente: rete di casa, operatore o destinazione.</summary>
    public static string Explain(IReadOnlyList<HopStats> hops, Func<string, TargetScope> scopeOf)
    {
        if (hops.Count == 0) return L.T("ping-stats.no-data");
        var reached = hops.Any(h => h.IsDestination);
        var start = LossStart(hops);
        if (start is null)
            return reached ? L.T("ping-stats.healthy-route-no-loss-that-carries") : L.T("ping-stats.destination-didnt-answer-it-may-be");
        var hop = hops.First(h => h.Ttl == start);
        var scope = hop.Address is { } a && System.Net.IPAddress.TryParse(a, out _) ? scopeOf(a) : TargetScope.Public;
        var where = scope switch
        {
            TargetScope.Local or TargetScope.Loopback => L.T("ping-stats.in-your-home-network-router-or"),
            TargetScope.Carrier => L.T("ping-stats.in-providers-network-just-past-router"),
            _ => start <= 3 ? L.T("ping-stats.just-past-router-in-providers-network") : L.T("ping-stats.further-along-on-internet-outside-your"),
        };
        return L.T("ping-stats.losses-start-at-hop-and-carry", start, where);
    }
}
