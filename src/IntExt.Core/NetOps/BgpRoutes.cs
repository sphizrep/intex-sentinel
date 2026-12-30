using System.Globalization;
using System.Net;
using System.Text.Json;

namespace IntExt.Core.NetOps;

/// <summary>Un percorso visto da un router (peer) collegato a un collettore RIPE RIS: una riga di «show route».</summary>
public sealed record BgpRoute(string Prefix, int[] Path, string Rrc, string Peer, string? NextHop, string? Origin, string[] Communities,
    DateTimeOffset? LastUpdated);

/// <summary>Quanti router di un collettore vedono un percorso.</summary>
public sealed record BgpSeen(string Rrc, int Peers);

/// <summary>
/// Percorsi uguali raggruppati: Path va da chi osserva all'origine, così com'è annunciato (le ripetizioni restano);
/// Peers = router che lo vedono. I campi Sample* sono di uno dei router, per il dettaglio in stile «show route».
/// </summary>
public sealed class BgpPathGroup
{
    public int[] Path { get; set; } = [];
    public int Peers { get; set; }
    public List<BgpSeen> Seen { get; set; } = new();
    public DateTimeOffset? LastChange { get; set; }
    public string? SamplePeer { get; set; }
    public string? SampleRrc { get; set; }
    public string? SampleNextHop { get; set; }
    public string? SampleOrigin { get; set; }
    public List<string> SampleCommunities { get; set; } = new();

    /// <summary>Il percorso senza ripetizioni consecutive ("3333 3333" → "3333"): le reti davvero attraversate.</summary>
    public int[] Hops() => BgpRoutes.Distinct(Path);

    /// <summary>Quante volte l'origine ripete se stessa in coda (1 = nessuna ripetizione).</summary>
    public int OriginRepeats()
    {
        if (Path.Length == 0) return 0;
        var n = 1;
        for (var i = Path.Length - 2; i >= 0 && Path[i] == Path[^1]; i--) n++;
        return n;
    }
}

/// <summary>
/// La parte BGP di una ricerca: i percorsi verso un prefisso visti dai collettori RIPE RIS (RIPE Stat «looking-glass»),
/// già raggruppati. Salvata nel Registro insieme al resto della ricerca.
/// </summary>
public sealed class BgpSnapshot
{
    /// <summary>
    /// Gruppi tenuti al massimo (i più visti); gli altri restano solo nei conteggi. Fino alla 1.2.3 erano 120: su un
    /// prefisso molto visto restavano fuori i percorsi visti da un solo router, fra cui spesso quello del proprio operatore
    /// (104.100.48.0/20: «8660 1267 6762 20940 16625» era il 253º di 257), che così sembrava invisibile ai collettori.
    /// </summary>
    public const int MaxGroups = 1000;
    /// <summary>Gruppi salvati con le community del router di esempio; oltre, solo percorso e collettori (Registro leggero).</summary>
    public const int DetailedGroups = 120;

    public string Prefix { get; set; } = "";
    public DateTimeOffset? Time { get; set; }
    /// <summary>Router che vedono il prefisso (tutti, anche quelli dei gruppi non tenuti).</summary>
    public int Peers { get; set; }
    /// <summary>Percorsi diversi (tutti).</summary>
    public int DistinctPaths { get; set; }
    /// <summary>Router collegati ai collettori che hanno la tabella completa (da «routing-status»): null se non si sa.</summary>
    public int? TotalPeers { get; set; }
    /// <summary>Collettore → luogo ("rrc10" → "Milano").</summary>
    public Dictionary<string, string> Collectors { get; set; } = new();
    /// <summary>Nomi delle reti dei percorsi, dal database ASN sul PC al momento della ricerca (vuoto se non scaricato).</summary>
    public Dictionary<int, string> Names { get; set; } = new();
    public List<BgpPathGroup> Paths { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<int> Origins => Paths.Where(p => p.Path.Length > 0).Select(p => p.Path[^1]).Distinct();

    /// <summary>"AS1299 Arelion" (solo "AS1299" senza database ASN).</summary>
    public string Label(int asn) => Names.GetValueOrDefault(asn) is { Length: > 0 } n ? $"AS{asn} {n}" : $"AS{asn}";
}

public static class BgpRoutes
{
    /// <summary>Toglie le ripetizioni consecutive (AS prepending).</summary>
    public static int[] Distinct(IReadOnlyList<int> path)
    {
        var list = new List<int>(path.Count);
        foreach (var asn in path)
            if (list.Count == 0 || list[^1] != asn) list.Add(asn);
        return list.ToArray();
    }

    /// <summary>"1267 1299 3333" (anche con insiemi "{64512,64513}", che si saltano) → numeri.</summary>
    public static int[] ParsePath(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var list = new List<int>();
        var inSet = false;
        foreach (var token in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            var t = token;
            if (t.StartsWith('{') || t.StartsWith('[')) inSet = true;
            var wasSet = inSet;
            if (t.EndsWith('}') || t.EndsWith(']')) inSet = false;
            if (wasSet) continue;
            if (uint.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= int.MaxValue) list.Add((int)n);
        }
        return list.ToArray();
    }

    /// <summary>Raggruppa i percorsi uguali, i più visti prima.</summary>
    public static BgpSnapshot Group(IReadOnlyList<BgpRoute> routes, IReadOnlyDictionary<string, string>? locations = null, DateTimeOffset? time = null)
    {
        var snapshot = new BgpSnapshot { Time = time };
        var usable = routes.Where(r => r.Path.Length > 0).ToList();
        if (usable.Count == 0) return snapshot;
        // Il prefisso più visto (con un IP la risposta è il prefisso che lo contiene: in pratica uno solo).
        snapshot.Prefix = usable.GroupBy(r => r.Prefix).OrderByDescending(g => g.Count()).First().Key;
        usable = usable.Where(r => r.Prefix == snapshot.Prefix).ToList();
        snapshot.Peers = usable.Count;
        var groups = usable.GroupBy(r => string.Join(' ', r.Path)).Select(g =>
        {
            var sample = g.OrderByDescending(r => r.LastUpdated ?? DateTimeOffset.MinValue).First();
            return new BgpPathGroup
            {
                Path = sample.Path, Peers = g.Count(),
                Seen = g.GroupBy(r => r.Rrc).Select(s => new BgpSeen(s.Key, s.Count())).OrderByDescending(s => s.Peers).ThenBy(s => s.Rrc, StringComparer.Ordinal).ToList(),
                LastChange = g.Max(r => r.LastUpdated),
                SamplePeer = sample.Peer, SampleRrc = sample.Rrc, SampleNextHop = sample.NextHop, SampleOrigin = sample.Origin,
                SampleCommunities = sample.Communities.Take(16).ToList(),
            };
        }).OrderByDescending(g => g.Peers).ThenBy(g => g.Path.Length).ThenBy(g => string.Join(' ', g.Path), StringComparer.Ordinal).ToList();
        snapshot.DistinctPaths = groups.Count;
        snapshot.Paths = groups.Take(BgpSnapshot.MaxGroups).ToList();
        foreach (var g in snapshot.Paths.Skip(BgpSnapshot.DetailedGroups)) g.SampleCommunities = [];
        if (locations is not null)
            foreach (var rrc in usable.Select(r => r.Rrc).Distinct())
                if (locations.TryGetValue(rrc, out var place) && place.Length > 0) snapshot.Collectors[rrc] = place;
        return snapshot;
    }

    /// <summary>Vero se l'indirizzo sta nel prefisso ("193.0.0.0/21").</summary>
    public static bool Contains(string prefix, IPAddress address)
    {
        var slash = prefix.IndexOf('/');
        if (slash < 0 || !IPAddress.TryParse(prefix[..slash], out var network) ||
            !int.TryParse(prefix[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var length)) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var a = address.GetAddressBytes();
        var n = network.GetAddressBytes();
        if (a.Length != n.Length || length < 0 || length > a.Length * 8) return false;
        for (var i = 0; i < a.Length; i++)
        {
            var bits = Math.Clamp(length - i * 8, 0, 8);
            if (bits == 0) break;
            var mask = (byte)(0xFF << (8 - bits));
            if ((a[i] & mask) != (n[i] & mask)) return false;
        }
        return true;
    }

    /// <summary>Statistiche in fondo a «Show route».</summary>
    public static (int Shortest, double Average, int Transits) Stats(BgpSnapshot s)
    {
        var withHops = s.Paths.Select(p => (Hops: p.Hops(), p.Peers)).Where(p => p.Hops.Length > 0).ToList();
        if (withHops.Count == 0) return (0, 0, 0);
        var peers = withHops.Sum(p => p.Peers);
        var transits = withHops.Where(p => p.Hops.Length >= 2).Select(p => p.Hops[^2]).Distinct().Count();
        return (withHops.Min(p => p.Hops.Length), withHops.Sum(p => (double)p.Hops.Length * p.Peers) / peers, transits);
    }

    /// <summary>Una riga per collettore: router, percorsi diversi e il percorso che vi si vede di più.</summary>
    public static List<(string Rrc, string? Place, int Peers, int Paths, BgpPathGroup Top)> ByCollector(BgpSnapshot s) =>
        s.Paths.SelectMany(p => p.Seen.Select(seen => (seen.Rrc, seen.Peers, Group: p)))
            .GroupBy(x => x.Rrc)
            .Select(g => (g.Key, s.Collectors.GetValueOrDefault(g.Key), g.Sum(x => x.Peers), g.Count(), g.OrderByDescending(x => x.Peers).First().Group))
            .OrderByDescending(x => x.Item3).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();

    /// <summary>Dettaglio in stile router del percorso scelto.</summary>
    public static string Detail(BgpSnapshot s, BgpPathGroup g)
    {
        var pad = new string(' ', Math.Max(s.Prefix.Length, 1) + 3);
        var place = g.SampleRrc is { } rrc ? rrc + (s.Collectors.GetValueOrDefault(rrc) is { } p ? ", " + p : "") : L.T("bgp-routes.unknown-collector");
        var lines = new List<string>
        {
            L.T("bgp-routes.from", s.Prefix, g.SamplePeer ?? "?", place, g.SampleNextHop is { Length: > 0 } nh ? $"   next-hop {nh}" : ""),
            $"{pad}AS-path {string.Join(' ', g.Path)}" + (g.SampleOrigin is { Length: > 0 } o ? L.T("bgp-routes.origin", o) : ""),
        };
        if (g.SampleCommunities.Count > 0) lines.Add($"{pad}community {string.Join(' ', g.SampleCommunities)}");
        if (g.LastChange is { } t) lines.Add(L.T("bgp-routes.last-change", pad, t.LocalDateTime.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)));
        return string.Join('\n', lines);
    }
}

/// <summary>
/// Una rete nell'albero di propagazione: Level 0 = origine, 1 = chi le sta accanto, e così via. Asn null = «Altri».
/// FromTrace (1.2.2): rete vista solo dal proprio traceroute, nessun collettore la mostra su questo prefisso.
/// </summary>
public sealed record BgpTreeNode(int? Asn, int Level, int Peers, int Networks = 1, bool FromTrace = false);

/// <summary>
/// Un ramo: dalla rete più lontana (From) verso l'origine (To); Peers = router il cui percorso passa di lì.
/// FromTrace (1.2.2): passaggio visto dal proprio traceroute e da nessun collettore (Peers = 0).
/// </summary>
public sealed record BgpTreeEdge(int? From, int FromLevel, int? To, int ToLevel, int Peers, bool FromTrace = false);

public sealed record BgpTree(IReadOnlyList<BgpTreeNode> Nodes, IReadOnlyList<BgpTreeEdge> Edges, int Levels, int Peers);

/// <summary>
/// Albero di propagazione di un prefisso (come il grafico di Hurricane Electric): le reti a 1, 2, … salti dall'origine e i
/// rami fra loro, pesati con il numero di router dei collettori che vedono passare di lì il percorso.
/// </summary>
public static class BgpTreeBuilder
{
    /// <param name="levels">Quanti livelli oltre l'origine (2 = fornitori di transito e reti dietro di loro).</param>
    /// <param name="perLevel">Reti mostrate per livello; le altre finiscono in un nodo «Altri».</param>
    /// <param name="keep">Rete da tenere sempre visibile (il proprio operatore), anche se poco vista.</param>
    /// <param name="trace">
    /// Reti pubbliche del proprio traceroute verso questo prefisso, in ordine (1.2.2): i passaggi che nessun collettore vede
    /// diventano rami tratteggiati, così il percorso reale dal proprio operatore si vede sempre.
    /// </param>
    public static BgpTree Build(BgpSnapshot snapshot, int levels = 2, int perLevel = 7, int? keep = null, IReadOnlyList<int>? trace = null)
    {
        levels = Math.Max(1, levels);
        // Fino a che distanza leggere ogni percorso: i livelli scelti, ma quelli che passano dal proprio operatore arrivano
        // fino a lui (1.2.2: con «2 livelli» un operatore a 3 reti dall'origine finiva in «Altre reti»).
        var paths = snapshot.Paths.Select(p => (Hops: p.Hops(), p.Peers)).Where(p => p.Hops.Length > 0)
            .Select(p => (p.Hops, p.Peers, Limit: keep is { } k && Array.LastIndexOf(p.Hops, k) is var i and >= 0 ? Math.Max(levels, p.Hops.Length - 1 - i) : levels))
            .ToList();
        var maxLevel = paths.Count == 0 ? levels : Math.Max(levels, paths.Max(p => Math.Min(p.Limit, p.Hops.Length - 1)));
        var peers = paths.Sum(p => p.Peers);
        // Livello di ogni rete = distanza minima dall'origine fra tutti i percorsi.
        var level = new Dictionary<int, int>();
        var weight = new Dictionary<int, int>();
        foreach (var (hops, n, limit) in paths)
            for (var d = 0; d < hops.Length && d <= limit; d++)
            {
                var asn = hops[^(d + 1)];
                level[asn] = level.TryGetValue(asn, out var l) ? Math.Min(l, d) : d;
            }
        foreach (var (hops, n, limit) in paths)
            foreach (var asn in hops.Reverse().Take(limit + 1).Distinct())
                weight[asn] = weight.GetValueOrDefault(asn) + n;

        var kept = new HashSet<int>();
        if (keep is { } own && paths.Where(p => p.Hops.Contains(own)).OrderByDescending(p => p.Peers).Select(p => p.Hops).FirstOrDefault() is { } road)
            kept.UnionWith(road[Array.LastIndexOf(road, own)..]);
        // Reti mostrate: origine/i sempre; per ogni livello le più viste.
        var shown = new HashSet<int>();
        var nodes = new List<BgpTreeNode>();
        var others = new Dictionary<int, (int Peers, int Networks)>();
        for (var l = 0; l <= maxLevel; l++)
        {
            var atLevel = level.Where(kv => kv.Value == l).Select(kv => kv.Key).OrderByDescending(a => weight[a]).ThenBy(a => a).ToList();
            var take = l == 0 ? atLevel.Take(4).ToList() : atLevel.Take(perLevel).ToList();
            // Sempre visibili il proprio operatore e le reti fra lui e l'origine (1.2.4: una rete di mezzo poco vista finiva
            // in «Altre reti» e la strada dell'operatore si interrompeva lì).
            foreach (var k in atLevel.Where(a => kept.Contains(a) && !take.Contains(a)).ToList())
            {
                var drop = take.FindLastIndex(a => !kept.Contains(a));
                if (take.Count >= (l == 0 ? 4 : perLevel) && drop >= 0) take.RemoveAt(drop);
                take.Add(k);
            }
            foreach (var asn in take.OrderByDescending(a => weight[a]).ThenBy(a => a))
            {
                shown.Add(asn);
                nodes.Add(new BgpTreeNode(asn, l, weight[asn]));
            }
        }

        // Rami: ogni coppia di reti consecutive entro i livelli; le reti non mostrate confluiscono in «Altri» del loro livello.
        var edges = new Dictionary<(int? From, int FromLevel, int? To, int ToLevel), int>();
        foreach (var (hops, n, limit) in paths)
        {
            var otherSeen = new HashSet<int>();
            for (var d = 1; d < hops.Length && d <= limit; d++)
            {
                int from = hops[^(d + 1)], to = hops[^d];
                if (from == to) continue;
                int? f = shown.Contains(from) ? from : null, t = shown.Contains(to) ? to : null;
                if (f is null && otherSeen.Add(level[from]))
                {
                    var o = others.GetValueOrDefault(level[from]);
                    others[level[from]] = (o.Peers + n, o.Networks);
                }
                if (f is null && t is null && level[from] == level[to]) continue;
                var key = (f, level[from], t, level[to]);
                edges[key] = edges.GetValueOrDefault(key) + n;
            }
        }
        foreach (var l in others.Keys.ToList())
            others[l] = (others[l].Peers, level.Count(kv => kv.Value == l && !shown.Contains(kv.Key)));
        foreach (var (l, o) in others.OrderBy(o => o.Key))
            if (o.Networks > 0) nodes.Add(new BgpTreeNode(null, l, o.Peers, o.Networks));

        var treeEdges = edges.Select(e => new BgpTreeEdge(e.Key.From, e.Key.FromLevel, e.Key.To, e.Key.ToLevel, e.Value)).OrderByDescending(e => e.Peers).ToList();
        if (trace is { Count: > 1 }) AddTrace(BgpRoutes.Distinct(trace), nodes, treeEdges);
        return new BgpTree(nodes, treeEdges, nodes.Count == 0 ? 0 : nodes.Max(n => n.Level), peers);
    }

    /// <summary>
    /// Tutti i passaggi (da, verso) dei percorsi che attraversano una rete, da lei fino all'origine (1.2.3): servono a
    /// evidenziare per intero la strada di una rete, non solo il primo ramo.
    /// </summary>
    public static HashSet<(int From, int To)> TowardOrigin(BgpSnapshot snapshot, int asn)
    {
        var steps = new HashSet<(int, int)>();
        foreach (var path in snapshot.Paths)
        {
            var hops = path.Hops();
            for (var i = Array.IndexOf(hops, asn); i >= 0 && i < hops.Length - 1; i++) steps.Add((hops[i], hops[i + 1]));
        }
        return steps;
    }

    /// <summary>
    /// I passaggi da mettere in evidenza come «la mia strada» (1.2.4). Se i collettori vedono il proprio operatore sono i
    /// suoi percorsi fino all'origine. Se non lo vedono, si segue il traceroute: i suoi passaggi, e dall'ultima sua rete
    /// che i collettori conoscono si prosegue fino all'origine (prima l'arancione si fermava alla fine del tratteggio).
    /// </summary>
    public static HashSet<(int From, int To)> Home(BgpSnapshot snapshot, int operatorAsn, IReadOnlyList<int>? trace)
    {
        var steps = TowardOrigin(snapshot, operatorAsn);
        if (steps.Count > 0 || trace is not { Count: > 1 }) return steps;
        var t = BgpRoutes.Distinct(trace);
        var known = snapshot.Paths.SelectMany(p => p.Path).ToHashSet();
        var last = Array.FindLastIndex(t, known.Contains);
        if (last < 0) return steps;
        for (var i = 0; i < last; i++) steps.Add((t[i], t[i + 1]));
        // Dall'ultima rete del traceroute in poi: solo i percorsi che arrivano da quella prima (se c'è), per non colorare
        // tutte le strade di una grande rete di transito.
        var before = last > 0 ? t[last - 1] : (int?)null;
        var onward = snapshot.Paths.Select(p => p.Hops()).Where(h => Array.IndexOf(h, t[last]) is var i and >= 0 && (before is null || (i > 0 && h[i - 1] == before))).ToList();
        if (onward.Count == 0) onward = snapshot.Paths.Select(p => p.Hops()).Where(h => h.Contains(t[last])).ToList();
        foreach (var hops in onward)
            for (var i = Array.IndexOf(hops, t[last]); i < hops.Length - 1; i++) steps.Add((hops[i], hops[i + 1]));
        return steps;
    }

    /// <summary>
    /// True se il ramo fa parte di quei passaggi. Un capo «Altri» (null) vale per qualunque rete non mostrata nell'albero.
    /// </summary>
    public static bool Carries(BgpTree tree, BgpTreeEdge edge, IReadOnlySet<(int From, int To)> steps)
    {
        if (steps.Count == 0) return false;
        if (edge.From is { } f && edge.To is { } t) return steps.Contains((f, t));
        if (edge.FromTrace) return false;
        if (edge.From is null && edge.To is null) return false;
        bool Hidden(int a) => !tree.Nodes.Any(n => n.Asn == a);
        return edge.From is { } from ? steps.Any(s => s.From == from && Hidden(s.To)) : steps.Any(s => s.To == edge.To && Hidden(s.From));
    }

    /// <summary>
    /// Aggiunge i passaggi del traceroute che l'albero non ha. Si parte dall'ultima rete del traceroute che l'albero mostra
    /// (di solito l'origine) e si risale: le reti già nell'albero restano al loro posto, le altre vanno una colonna più in là.
    /// </summary>
    private static void AddTrace(int[] trace, List<BgpTreeNode> nodes, List<BgpTreeEdge> edges)
    {
        int? LevelOf(int asn) => nodes.Where(n => n.Asn == asn).Select(n => (int?)n.Level).Min();
        var anchor = Array.FindLastIndex(trace, a => LevelOf(a) is not null);
        if (anchor <= 0) return;
        var level = new int[trace.Length];
        level[anchor] = LevelOf(trace[anchor])!.Value;
        for (var i = anchor - 1; i >= 0; i--)
        {
            if (LevelOf(trace[i]) is { } shown) level[i] = shown;
            else
            {
                level[i] = level[i + 1] + 1;
                nodes.Add(new BgpTreeNode(trace[i], level[i], 0, FromTrace: true));
            }
            // Un ramo va sempre verso l'origine (colonna più bassa): un passaggio all'indietro non si disegna.
            if (level[i] <= level[i + 1]) continue;
            int from = trace[i], to = trace[i + 1];
            int fl = level[i], tl = level[i + 1];
            if (!edges.Any(e => e.From == from && e.FromLevel == fl && e.To == to && e.ToLevel == tl))
                edges.Add(new BgpTreeEdge(from, fl, to, tl, 0, FromTrace: true));
        }
    }
}

public enum BgpMatch
{
    None, Same, Partial, Different,
    /// <summary>La destinazione non ha risposto: il traceroute coincide con il percorso BGP fin dove arriva.</summary>
    SameSoFar,
}

/// <summary>Esito del confronto fra le reti attraversate dal traceroute e il percorso BGP annunciato.</summary>
/// <param name="From">
/// Rete da cui parte il confronto: di solito la prima del traceroute (il proprio operatore); se nessun collettore la vede
/// su questo prefisso, la prima rete del traceroute che i collettori vedono (1.2.4). Null = nessuna in comune.
/// </param>
public sealed record BgpComparison(int[] Trace, BgpPathGroup? Bgp, bool FromOperator, BgpMatch Match, int[] Common, int? From = null);

/// <summary>
/// Confronto indicativo: il traceroute mostra l'andata dei pacchetti, il BGP il percorso annunciato. Si sceglie il percorso
/// BGP visto da un router della stessa rete di partenza (il proprio operatore); se nessuno parla con i collettori, il più visto.
/// </summary>
public static class BgpCompare
{
    /// <param name="traceAsns">Reti pubbliche attraversate dal traceroute, in ordine (anche ripetute: si ripuliscono qui).</param>
    /// <param name="reached">False se la destinazione non ha risposto: il traceroute può fermarsi prima dell'origine.</param>
    public static BgpComparison Compare(IReadOnlyList<int> traceAsns, BgpSnapshot snapshot, bool reached = true)
    {
        var trace = BgpRoutes.Distinct(traceAsns);
        if (trace.Length == 0 || snapshot.Paths.Count == 0) return new(trace, snapshot.Paths.FirstOrDefault(), false, BgpMatch.None, []);
        var own = snapshot.Paths.Where(p => p.Path.Length > 0 && p.Path[0] == trace[0]).OrderByDescending(p => p.Peers).FirstOrDefault();
        // Senza un router del proprio operatore: il percorso più visto che passa comunque dalla rete di partenza. Se nemmeno
        // quello esiste, si confronta dalla prima rete del traceroute che i collettori vedono (1.2.4: prima si prendeva il
        // percorso più visto in assoluto, di una rete qualunque, e l'esito era quasi sempre «Diverso»).
        BgpPathGroup? bgp = own;
        var first = 0;
        for (; bgp is null && first < trace.Length; first++)
        {
            var asn = trace[first];
            // Fra i percorsi che passano di lì, quello che segue di più il resto del traceroute; a parità il più visto.
            bgp = snapshot.Paths.Where(p => p.Path.Contains(asn))
                .OrderByDescending(p => Shared(p.Hops(), trace, first)).ThenByDescending(p => p.Peers).FirstOrDefault();
            if (bgp is not null) break;
        }
        if (bgp is null) return new(trace, snapshot.Paths[0], false, BgpMatch.Different, []);
        var part = trace[first..];
        var hops = bgp.Hops();
        var tail = hops[Array.IndexOf(hops, part[0])..];
        var common = part.Where(tail.Contains).ToArray();
        // «In parte» = oltre a partenza e arrivo c'è almeno una rete di mezzo in comune.
        var middle = common.Count(a => a != part[0] && a != part[^1]);
        var match = tail.SequenceEqual(part) ? BgpMatch.Same
            : !reached && part.Length < tail.Length && tail.AsSpan(0, part.Length).SequenceEqual(part) ? BgpMatch.SameSoFar
            : middle > 0 || (!reached && common.Length > 1) ? BgpMatch.Partial : BgpMatch.Different;
        // Partiti da una rete più avanti con una sola rete in comune: non basta per dire che coincide.
        if (first > 0 && part.Length == 1 && match is (BgpMatch.Same or BgpMatch.SameSoFar)) match = BgpMatch.Partial;
        return new(trace, bgp, own is not null, match, common, part[0]);
    }

    /// <summary>Quante reti consecutive del traceroute, da quella in posizione start, il percorso ripete di seguito.</summary>
    private static int Shared(int[] hops, int[] trace, int start)
    {
        var i = Array.IndexOf(hops, trace[start]);
        var n = 0;
        while (i >= 0 && i + n < hops.Length && start + n < trace.Length && hops[i + n] == trace[start + n]) n++;
        return n;
    }

    /// <summary>
    /// Il traceroute del Registro da confrontare con un prefisso: il più recente (l'elenco arriva dal più recente) che è
    /// partito verso un indirizzo del prefisso. Conta l'indirizzo della prova (salvato dalla 1.2.1, o il bersaglio se era
    /// già un IP), anche quando la destinazione non ha risposto; per le prove più vecchie, il passaggio di destinazione
    /// o l'ultimo passaggio che ha risposto.
    /// </summary>
    public static NetOpsEntry? TraceFor(string prefix, IEnumerable<NetOpsEntry> newestFirst)
    {
        if (string.IsNullOrEmpty(prefix)) return null;
        bool In(string? address) => address is not null && System.Net.IPAddress.TryParse(address.Trim(), out var ip) && BgpRoutes.Contains(prefix, ip);
        return newestFirst.FirstOrDefault(e => e.Tool == NetTool.Trace && e.HopDetails is { Count: > 0 } hops &&
            (In(e.Address) || In(e.Target) || hops.Any(h => h.Destination && In(h.Address)) || In(hops.LastOrDefault(h => h.Address is not null)?.Address)));
    }

    /// <summary>True se il traceroute salvato è arrivato alla destinazione.</summary>
    public static bool Reached(NetOpsEntry trace) => trace.HopDetails?.Any(h => h.Destination) == true;

    /// <summary>"AS3269 Telecom Italia · IT" → 3269 (la colonna «Rete» dei passaggi salvati nel Registro).</summary>
    public static int? AsnOfLabel(string? network)
    {
        if (network is null || !network.StartsWith("AS", StringComparison.OrdinalIgnoreCase)) return null;
        var end = 2;
        while (end < network.Length && char.IsAsciiDigit(network[end])) end++;
        return end > 2 && int.TryParse(network.AsSpan(2, end - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }
}
