using System.Net;

namespace IntExt.Core.NetOps;

/// <summary>Un tratto del percorso del traceroute in una rete sola ("AS3269 Telecom Italia · IT", passaggi 4-5).</summary>
public sealed record AsnSegment(string Label, int? Asn, bool Private, int FirstTtl, int LastTtl);

/// <summary>
/// Riga "Percorso per rete" del traceroute: i passaggi raggruppati per rete, nell'ordine in cui si attraversano.
/// I passaggi privati (casa, CGNAT dell'operatore) diventano un tratto "Casa e operatore (privato)"; quelli muti si saltano.
/// </summary>
public static class AsnPath
{
    public static string PrivateLabel => L.T("asn-path.home-and-provider-private");

    /// <param name="hops">Per ogni passaggio: TTL, indirizzo (null = nessuna risposta) e rete trovata nel database.</param>
    public static IReadOnlyList<AsnSegment> Summarize(IEnumerable<(int Ttl, string? Address, AsnHit? Hit)> hops)
    {
        var list = new List<AsnSegment>();
        foreach (var (ttl, address, hit) in hops)
        {
            if (address is null || !IPAddress.TryParse(address, out var ip)) continue;
            var scope = NetTarget.ScopeOf(ip);
            AsnSegment seg = scope is TargetScope.Public
                ? hit is { } h ? new(h.Label + (h.Country is { } cc ? " · " + cc : ""), h.Asn, false, ttl, ttl) : new(L.T("asn-path.unknown-network"), null, false, ttl, ttl)
                : new(PrivateLabel, null, true, ttl, ttl);
            if (list.Count > 0 && list[^1] is var last && last.Asn == seg.Asn && last.Private == seg.Private && last.Label == seg.Label)
                list[^1] = last with { LastTtl = ttl };
            else list.Add(seg);
        }
        return list;
    }

    /// <summary>Reti pubbliche distinte attraversate.</summary>
    public static int Networks(IReadOnlyList<AsnSegment> segments) =>
        segments.Where(s => s.Asn is not null).Select(s => s.Asn).Distinct().Count();
}
