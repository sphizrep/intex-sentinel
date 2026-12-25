using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Indirizzi da mettere nelle regole del blocco preventivo di una lista: gli intervalli della lista meno le reti locali o
/// riservate (FireHOL level1 contiene anche 10.0.0.0/8 e 192.168.0.0/16: bloccarle taglierebbe fuori la rete di casa)
/// e meno le destinazioni Consentite nelle Vagliate. Il risultato è diviso in gruppi da al massimo
/// <see cref="ChunkSize"/> voci, una regola del firewall per gruppo.
/// </summary>
public static class PreventiveRanges
{
    /// <summary>Voci per regola del Firewall di Windows: restano ben sotto i limiti del campo "indirizzi remoti".</summary>
    public const int ChunkSize = 1000;

    public static List<List<string>> Build(IpRangeSet set, IEnumerable<string> allowed)
    {
        var excluded = IpClassifier.NonPublicRanges.ToList();
        foreach (var a in allowed)
            if (IpRange.TryParse(a, out var r)) excluded.Add(r);

        var entries = new List<string>();
        foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
        {
            var cuts = excluded.Where(r => r.First.AddressFamily == family)
                .Select(r => (Start: ToNumber(r.First), End: ToNumber(r.Last)))
                .OrderBy(c => c.Start)
                .ToList();
            foreach (var range in set.Ranges.Where(r => r.First.AddressFamily == family))
                foreach (var (start, end) in Subtract(ToNumber(range.First), ToNumber(range.Last), cuts))
                    entries.Add(Format(start, end, family));
        }

        var chunks = new List<List<string>>();
        for (var i = 0; i < entries.Count; i += ChunkSize)
            chunks.Add(entries.GetRange(i, Math.Min(ChunkSize, entries.Count - i)));
        return chunks;
    }

    /// <summary>Gli intervalli della lista senza le parti locali o riservate.</summary>
    internal static IEnumerable<IpRange> PublicParts(IpRangeSet set)
    {
        foreach (var family in new[] { AddressFamily.InterNetwork, AddressFamily.InterNetworkV6 })
        {
            var cuts = IpClassifier.NonPublicRanges.Where(r => r.First.AddressFamily == family)
                .Select(r => (Start: ToNumber(r.First), End: ToNumber(r.Last))).OrderBy(c => c.Start).ToList();
            foreach (var range in set.Ranges.Where(r => r.First.AddressFamily == family))
                foreach (var (start, end) in Subtract(ToNumber(range.First), ToNumber(range.Last), cuts))
                    yield return new IpRange(FromNumber(start, family), FromNumber(end, family));
        }
    }

    /// <summary>L'intervallo [start, end] meno i tagli (ordinati per inizio).</summary>
    internal static IEnumerable<(UInt128 Start, UInt128 End)> Subtract(UInt128 start, UInt128 end, IReadOnlyList<(UInt128 Start, UInt128 End)> cuts)
    {
        var current = start;
        foreach (var (cs, ce) in cuts)
        {
            if (ce < current) continue;
            if (cs > end) break;
            if (cs > current) yield return (current, cs - 1);
            if (ce >= end) yield break;
            current = ce + 1;
        }
        yield return (current, end);
    }

    private static UInt128 ToNumber(IPAddress a)
    {
        var b = a.GetAddressBytes();
        return b.Length == 4 ? BinaryPrimitives.ReadUInt32BigEndian(b) : BinaryPrimitives.ReadUInt128BigEndian(b);
    }

    private static IPAddress FromNumber(UInt128 v, AddressFamily family)
    {
        if (family == AddressFamily.InterNetwork)
        {
            var b4 = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b4, (uint)v);
            return new IPAddress(b4);
        }
        var b = new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(b, v);
        return new IPAddress(b);
    }

    /// <summary>Forma accettata dal Firewall di Windows: "1.2.3.4", "1.2.3.0/24" oppure "1.2.3.4-1.2.3.9".</summary>
    private static string Format(UInt128 start, UInt128 end, AddressFamily family)
    {
        var first = FromNumber(start, family);
        var last = FromNumber(end, family);
        var text = new IpRange(first, last).ToString();
        return text.Contains(' ') ? $"{first}-{last}" : text;
    }
}
