using System.Buffers.Binary;
using System.Net;

namespace IntExt.Core.Lan;

/// <summary>Stato di una voce della tabella ARP di Windows (NL_NEIGHBOR_STATE).</summary>
public enum NeighborState
{
    Unreachable = 0,
    Incomplete = 1,
    Probe = 2,
    Delay = 3,
    Stale = 4,
    Reachable = 5,
    Permanent = 6,
}

/// <summary>Una voce della tabella dei vicini: un indirizzo IPv4 (ARP) o IPv6 (Neighbor Discovery) della rete locale e la scheda di rete che lo usa.</summary>
public sealed record NeighborEntry(int InterfaceIndex, IPAddress Address, string? Mac, NeighborState State)
{
    /// <summary>Il dispositivo ha risposto da poco (non è solo un ricordo di Windows).</summary>
    public bool Confirmed => State is NeighborState.Reachable or NeighborState.Delay or NeighborState.Probe;

    /// <summary>Voce con un MAC vero (le voci incomplete o fisse di multicast e broadcast non sono dispositivi).</summary>
    public bool IsDevice => Mac is { } m && MacAddresses.IsDevice(m) && State is not (NeighborState.Unreachable or NeighborState.Incomplete or NeighborState.Permanent);
}

/// <summary>
/// Legge il risultato di GetIpNetTable2 (MIB_IPNET_TABLE2 copiata in un array): numero di voci, poi righe
/// MIB_IPNET_ROW2 da 88 byte a partire dal byte 8. IPv4 e IPv6 (le voci IPv6 le scrive Windows da solo:
/// leggerle è passivo, nessun pacchetto in rete).
/// </summary>
public static class NeighborTableParser
{
    public const int RowSize = 88;
    public const int FirstRow = 8;

    public static List<NeighborEntry> Parse(ReadOnlySpan<byte> table)
    {
        var list = new List<NeighborEntry>();
        if (table.Length < 4) return list;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        for (var i = 0; i < count; i++)
        {
            var row = FirstRow + i * RowSize;
            if (row + RowSize > table.Length) break;
            var r = table.Slice(row, RowSize);
            var family = BinaryPrimitives.ReadUInt16LittleEndian(r);
            IPAddress address;
            if (family == 2) address = new IPAddress(r.Slice(4, 4)); // AF_INET: sockaddr_in, indirizzo dal byte 4
            else if (family == 23) address = new IPAddress(r.Slice(8, 16)); // AF_INET6: sockaddr_in6, indirizzo dal byte 8
            else continue;
            var index = BinaryPrimitives.ReadInt32LittleEndian(r[28..]);
            var macLength = BinaryPrimitives.ReadInt32LittleEndian(r[72..]);
            var state = (NeighborState)BinaryPrimitives.ReadInt32LittleEndian(r[76..]);
            var mac = macLength == 6 ? MacAddresses.FromBytes(r.Slice(40, 6)) : null;
            list.Add(new NeighborEntry(index, address, mac, state));
        }
        return list;
    }
}
