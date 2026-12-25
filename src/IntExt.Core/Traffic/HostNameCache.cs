using System.Collections.Concurrent;
using System.Net;

namespace IntExt.Core.Traffic;

/// <summary>
/// Associa gli IP ai nomi che il PC ha chiesto al DNS (letti dagli eventi del client DNS di Windows).
/// Nessuna query aggiuntiva: si usano solo le risposte già ricevute.
/// </summary>
public sealed class HostNameCache(int capacity = 50_000)
{
    private readonly ConcurrentDictionary<IPAddress, string> _names = new();

    public int Count => _names.Count;

    public string? Lookup(IPAddress address) =>
        _names.TryGetValue(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address, out var name) ? name : null;

    /// <summary>
    /// Tutti gli indirizzi (IPv4 e IPv6) che il DNS ha restituito per <paramref name="domain"/> o per un suo sottodominio,
    /// tra le risposte ricordate. Serve allo scudo per bloccare un dominio su tutti i suoi indirizzi, non solo su quello usato.
    /// </summary>
    public IReadOnlyList<IPAddress> AddressesOf(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return [];
        var d = domain.Trim().TrimEnd('.').ToLowerInvariant();
        var suffix = "." + d;
        return _names
            .Where(kv => kv.Value == d || kv.Value.EndsWith(suffix, StringComparison.Ordinal))
            .Select(kv => kv.Key)
            .ToList();
    }

    /// <summary>Registra una risposta DNS. <paramref name="queryResults"/> è il campo QueryResults dell'evento 3008.</summary>
    public void Record(string? queryName, string? queryResults)
    {
        if (string.IsNullOrWhiteSpace(queryName)) return;
        var name = queryName.Trim().TrimEnd('.').ToLowerInvariant();
        var addresses = ParseAddresses(queryResults).ToList();
        foreach (var ip in addresses)
        {
            if (_names.Count >= capacity && !_names.ContainsKey(ip)) _names.Clear(); // semplice e raro: riparte da zero
            _names[ip] = name;
        }
        if (addresses.Count > 0) Recorded?.Invoke(name, addresses);
    }

    /// <summary>Una risposta DNS con almeno un indirizzo: nome chiesto e indirizzi (scudo: domini in blacklist).</summary>
    public event Action<string, IReadOnlyList<IPAddress>>? Recorded;

    /// <summary>
    /// Il campo ha la forma "type:  5 alias.cdn.net;::ffff:93.184.216.34;2606:2800::1;":
    /// voci separate da ';', quelle "type: N ..." sono record non-indirizzo (es. CNAME) e vanno saltate.
    /// </summary>
    public static IEnumerable<IPAddress> ParseAddresses(string? queryResults)
    {
        if (string.IsNullOrEmpty(queryResults)) yield break;
        foreach (var part in queryResults.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("type:", StringComparison.OrdinalIgnoreCase)) continue;
            if (IPAddress.TryParse(part, out var ip) && (part.Contains(':') || part.Count(c => c == '.') == 3))
                yield return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        }
    }
}
