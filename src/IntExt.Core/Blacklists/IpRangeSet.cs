using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.Blacklists;

/// <summary>
/// Insieme di intervalli IP ottimizzato per la ricerca: intervalli ordinati e fusi, ricerca binaria.
/// Una lista da decine di migliaia di righe risponde in microsecondi.
/// </summary>
public sealed class IpRangeSet
{
    private readonly uint[] _v4Start;
    private readonly uint[] _v4End;
    private readonly UInt128[] _v6Start;
    private readonly UInt128[] _v6End;

    public IpRangeSet(IEnumerable<IpRange> ranges)
    {
        var v4 = new List<(uint, uint)>();
        var v6 = new List<(UInt128, UInt128)>();
        foreach (var r in ranges)
        {
            if (r.First.AddressFamily == AddressFamily.InterNetwork)
                v4.Add((ToUInt32(r.First), ToUInt32(r.Last)));
            else
                v6.Add((ToUInt128(r.First), ToUInt128(r.Last)));
        }
        (_v4Start, _v4End) = Merge(v4);
        (_v6Start, _v6End) = Merge(v6);
    }

    /// <summary>Numero di intervalli dopo la fusione.</summary>
    public int Count => _v4Start.Length + _v6Start.Length;

    public bool Contains(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? Find(_v4Start, _v4End, ToUInt32(address))
            : Find(_v6Start, _v6End, ToUInt128(address));
    }

    /// <summary>Gli intervalli (già fusi), IPv4 e poi IPv6, in ordine.</summary>
    public IEnumerable<IpRange> Ranges
    {
        get
        {
            for (var i = 0; i < _v4Start.Length; i++)
                yield return new IpRange(FromUInt32(_v4Start[i]), FromUInt32(_v4End[i]));
            for (var i = 0; i < _v6Start.Length; i++)
                yield return new IpRange(FromUInt128(_v6Start[i]), FromUInt128(_v6End[i]));
        }
    }

    private static IPAddress FromUInt32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        return new IPAddress(b);
    }

    private static IPAddress FromUInt128(UInt128 v)
    {
        var b = new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(b, v);
        return new IPAddress(b);
    }

    internal static uint ToUInt32(IPAddress a) => BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());

    private static UInt128 ToUInt128(IPAddress a) => BinaryPrimitives.ReadUInt128BigEndian(a.GetAddressBytes());

    private static bool Find<T>(T[] starts, T[] ends, T value) where T : IComparable<T>
    {
        // Ultimo intervallo che inizia prima o in corrispondenza di value.
        int lo = 0, hi = starts.Length - 1, found = -1;
        while (lo <= hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (starts[mid].CompareTo(value) <= 0) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found >= 0 && ends[found].CompareTo(value) >= 0;
    }

    private static (T[], T[]) Merge<T>(List<(T Start, T End)> items) where T : IComparable<T>, IEquatable<T>
    {
        items.Sort((a, b) => a.Start.CompareTo(b.Start));
        var starts = new List<T>();
        var ends = new List<T>();
        foreach (var (s, e) in items)
        {
            if (ends.Count > 0 && s.CompareTo(ends[^1]) <= 0)
            {
                if (e.CompareTo(ends[^1]) > 0) ends[^1] = e;
                continue;
            }
            starts.Add(s);
            ends.Add(e);
        }
        return (starts.ToArray(), ends.ToArray());
    }
}
