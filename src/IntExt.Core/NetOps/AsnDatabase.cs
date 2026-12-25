using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace IntExt.Core.NetOps;

/// <summary>La rete (sistema autonomo) a cui appartiene un indirizzo, letta dal database ASN locale.</summary>
public sealed record AsnHit(int Asn, string Name, string? Country, string? Rir, string Range)
{
    /// <summary>"AS3269 Telecom Italia".</summary>
    public string Label => $"AS{Asn.ToString(CultureInfo.InvariantCulture)} {Name}".TrimEnd();
}

/// <summary>Nome, Paese e registro (RIR) di un ASN.</summary>
public sealed record AsnInfo(string Name, string? Country, string? Rir);

/// <summary>
/// Database ASN locale (Net-Ops · Traceroute): da quale rete arriva un indirizzo, senza mandarlo a nessuno.
/// Fonti scaricate solo a mano (Net-Ops · Sentinella · Database ASN):
/// iptoasn.com ip2asn-combined (blocchi IP → ASN, Paese e nome ricavati dalle tabelle BGP, pubblico dominio),
/// i file "delegated" dei 5 RIR (registro e Paese di ogni ASN) e i nomi delle reti del RIPE (asn.txt, titolare leggibile).
/// </summary>
public sealed class AsnDatabase
{
    private readonly uint[] _v4Start, _v4End;
    private readonly int[] _v4Asn;
    private readonly UInt128[] _v6Start, _v6End;
    private readonly int[] _v6Asn;
    private readonly Dictionary<int, AsnInfo> _info;

    public int Networks => _info.Count;
    public int Ranges => _v4Start.Length + _v6Start.Length;

    private AsnDatabase(List<(uint S, uint E, int A)> v4, List<(UInt128 S, UInt128 E, int A)> v6, Dictionary<int, AsnInfo> info)
    {
        v4.Sort((a, b) => a.S.CompareTo(b.S));
        v6.Sort((a, b) => a.S.CompareTo(b.S));
        _v4Start = v4.Select(r => r.S).ToArray();
        _v4End = v4.Select(r => r.E).ToArray();
        _v4Asn = v4.Select(r => r.A).ToArray();
        _v6Start = v6.Select(r => r.S).ToArray();
        _v6End = v6.Select(r => r.E).ToArray();
        _v6Asn = v6.Select(r => r.A).ToArray();
        _info = info;
    }

    public static AsnDatabase Empty { get; } = new([], [], new());

    /// <summary>
    /// Costruisce il database dalle righe dei file: <paramref name="ip2asn"/> = righe TSV di iptoasn
    /// (inizio, fine, ASN, Paese, nome), <paramref name="asNames"/> = righe di asn.txt ("13335 CLOUDFLARENET, US"),
    /// <paramref name="delegated"/> = righe dei file delegated dei RIR (solo quelle "asn" contano).
    /// </summary>
    public static AsnDatabase Build(IEnumerable<string> ip2asn, IEnumerable<string>? asNames = null, IEnumerable<string>? delegated = null)
    {
        var v4 = new List<(uint, uint, int)>();
        var v6 = new List<(UInt128, UInt128, int)>();
        var names = new Dictionary<int, (string Name, string? Country)>();
        foreach (var line in ip2asn)
        {
            if (ParseRange(line) is not { } r) continue;
            if (r.Start.AddressFamily == AddressFamily.InterNetwork) v4.Add((V4(r.Start), V4(r.End), r.Asn));
            else v6.Add((V6(r.Start), V6(r.End), r.Asn));
            if (!names.ContainsKey(r.Asn)) names[r.Asn] = (r.Name, r.Country);
        }
        if (asNames is not null)
            foreach (var line in asNames)
                if (ParseAsName(line) is { } n)
                    names[n.Asn] = (n.Name, n.Country ?? (names.TryGetValue(n.Asn, out var old) ? old.Country : null));

        var rirs = delegated is null ? new List<(int Start, int Count, string Rir, string? Cc)>() : ParseDelegated(delegated);
        rirs.Sort((a, b) => a.Start.CompareTo(b.Start));
        var info = new Dictionary<int, AsnInfo>(names.Count);
        foreach (var (asn, (name, country)) in names)
        {
            var rir = FindRir(rirs, asn);
            info[asn] = new AsnInfo(name, country ?? rir?.Cc, rir?.Rir);
        }
        return new AsnDatabase(v4, v6, info);
    }

    /// <summary>La rete dell'indirizzo; null per gli indirizzi privati o non annunciati.</summary>
    public AsnHit? Lookup(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        int asn;
        string range;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var v = V4(address);
            var i = Find(_v4Start, v);
            if (i < 0 || v > _v4End[i]) return null;
            asn = _v4Asn[i];
            range = $"{FromV4(_v4Start[i])} – {FromV4(_v4End[i])}";
        }
        else if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var v = V6(address);
            var i = Find(_v6Start, v);
            if (i < 0 || v > _v6End[i]) return null;
            asn = _v6Asn[i];
            range = $"{FromV6(_v6Start[i])} – {FromV6(_v6End[i])}";
        }
        else return null;
        var info = Info(asn);
        return new AsnHit(asn, info?.Name ?? "", info?.Country, info?.Rir, range);
    }

    public AsnInfo? Info(int asn) => _info.GetValueOrDefault(asn);

    // ---------- Formati ----------

    /// <summary>Una riga di ip2asn: "1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET". ASN 0 = "non annunciato" (scartata).</summary>
    public static (IPAddress Start, IPAddress End, int Asn, string? Country, string Name)? ParseRange(string line)
    {
        var parts = line.Split('\t');
        if (parts.Length < 5) return null;
        if (!IPAddress.TryParse(parts[0], out var start) || !IPAddress.TryParse(parts[1], out var end)) return null;
        if (start.AddressFamily != end.AddressFamily) return null;
        if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var asn) || asn <= 0) return null;
        var cc = parts[3].Trim();
        var name = CleanName(parts[4]);
        return (start, end, asn, cc.Length == 2 && cc != "None" ? cc.ToUpperInvariant() : null, name);
    }

    /// <summary>Una riga di asn.txt del RIPE: "13335 CLOUDFLARENET, US" oppure "3269 ASN-IBSNAZ Telecom Italia, IT".</summary>
    public static (int Asn, string Name, string? Country)? ParseAsName(string line)
    {
        line = line.Trim();
        var space = line.IndexOf(' ');
        if (space <= 0 || !int.TryParse(line.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var asn) || asn <= 0) return null;
        var rest = line[(space + 1)..].Trim();
        string? cc = null;
        // Il Paese è in fondo dopo una virgola: ", US".
        if (rest.Length > 4 && rest[^4] == ',' && rest[^3] == ' ' && char.IsAsciiLetter(rest[^2]) && char.IsAsciiLetter(rest[^1]))
        {
            cc = rest[^2..].ToUpperInvariant();
            rest = rest[..^4];
        }
        var name = CleanName(rest);
        return name.Length == 0 ? null : (asn, name, cc);
    }

    /// <summary>Righe "asn" dei file delegated dei RIR: "ripencc|IT|asn|3269|1|19940101|allocated|…".</summary>
    public static List<(int Start, int Count, string Rir, string? Cc)> ParseDelegated(IEnumerable<string> lines)
    {
        var list = new List<(int, int, string, string?)>();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split('|');
            if (p.Length < 7 || p[2] != "asn") continue;
            if (!int.TryParse(p[3], NumberStyles.None, CultureInfo.InvariantCulture, out var start)) continue; // riga di riepilogo "*"
            if (!int.TryParse(p[4], NumberStyles.None, CultureInfo.InvariantCulture, out var count) || count <= 0) continue;
            if (p[6] is not ("allocated" or "assigned")) continue;
            list.Add((start, count, RirName(p[0]), p[1].Length == 2 ? p[1].ToUpperInvariant() : null));
        }
        return list;
    }

    /// <summary>Nome leggibile del registro: "ripencc" → "RIPE NCC".</summary>
    public static string RirName(string registry) => registry.ToLowerInvariant() switch
    {
        "ripencc" or "ripe" => "RIPE NCC",
        "arin" => "ARIN",
        "apnic" => "APNIC",
        "lacnic" => "LACNIC",
        "afrinic" => "AFRINIC",
        var other => other.ToUpperInvariant(),
    };

    /// <summary>Toglie il prefisso tecnico ripetuto ("CLOUDFLARENET - Cloudflare, Inc." → "Cloudflare, Inc.") e gli spazi in più.</summary>
    public static string CleanName(string raw)
    {
        var name = raw.Trim();
        var dash = name.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && dash < name.Length - 3 && !name[..dash].Contains(' ')) name = name[(dash + 3)..].Trim();
        return name.Length > 80 ? name[..80] : name;
    }

    private static (int Start, int Count, string Rir, string? Cc)? FindRir(List<(int Start, int Count, string Rir, string? Cc)> rirs, int asn)
    {
        int lo = 0, hi = rirs.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (rirs[mid].Start <= asn) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        if (found < 0) return null;
        var r = rirs[found];
        return (long)asn < (long)r.Start + r.Count ? r : null;
    }

    private static int Find<T>(T[] starts, T value) where T : IComparable<T>
    {
        int lo = 0, hi = starts.Length - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (starts[mid].CompareTo(value) <= 0) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    private static uint V4(IPAddress a)
    {
        Span<byte> b = stackalloc byte[4];
        a.TryWriteBytes(b, out _);
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    private static UInt128 V6(IPAddress a)
    {
        Span<byte> b = stackalloc byte[16];
        a.TryWriteBytes(b, out _);
        UInt128 v = 0;
        foreach (var x in b) v = (v << 8) | x;
        return v;
    }

    private static IPAddress FromV4(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    private static IPAddress FromV6(UInt128 v)
    {
        var b = new byte[16];
        for (var i = 15; i >= 0; i--) { b[i] = (byte)v; v >>= 8; }
        return new IPAddress(b);
    }
}
