using System.Collections.Frozen;
using System.Net;

namespace IntExt.Core.Blacklists;

/// <summary>Nomi di dominio nella forma usata per i confronti: minuscoli, senza punto finale né prefisso "*.".</summary>
public static class DomainName
{
    public const int MaxLength = 253;

    public static bool TryNormalize(string? text, out string domain)
    {
        domain = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var d = text.Trim().TrimEnd('.').ToLowerInvariant();
        if (d.StartsWith("*.", StringComparison.Ordinal)) d = d[2..];
        if (d.StartsWith("||", StringComparison.Ordinal)) d = d[2..].TrimEnd('^'); // forma Adblock "||dominio^"
        if (d.Length is 0 or > MaxLength || !d.Contains('.')) return false;
        if (IPAddress.TryParse(d, out _)) return false;
        foreach (var label in d.Split('.'))
        {
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-') return false;
            foreach (var c in label)
                if (!(c is >= 'a' and <= 'z' || c is >= '0' and <= '9' || c is '-' or '_')) return false;
        }
        domain = d;
        return true;
    }

    /// <summary>Il nome e tutti i domini che lo contengono: "a.b.example.com", "b.example.com", "example.com" (non "com").</summary>
    public static IEnumerable<string> SelfAndParents(string domain)
    {
        var d = domain;
        while (true)
        {
            yield return d;
            var dot = d.IndexOf('.');
            if (dot < 0) yield break;
            d = d[(dot + 1)..];
            if (!d.Contains('.')) yield break;
        }
    }
}

/// <summary>
/// Insieme di domini di una lista: un dominio vale anche per tutti i suoi sottodomini
/// (la lista dice "evil.com", corrisponde anche "cdn.evil.com"). Immutabile e thread-safe.
/// </summary>
public sealed class DomainSet
{
    private readonly FrozenSet<string> _domains;
    private readonly string[] _sorted;

    public DomainSet(IEnumerable<string> domains)
    {
        _domains = domains
            .Select(d => DomainName.TryNormalize(d, out var n) ? n : null)
            .OfType<string>()
            .ToFrozenSet(StringComparer.Ordinal);
        _sorted = _domains.Order(StringComparer.Ordinal).ToArray();
    }

    public static DomainSet Empty { get; } = new([]);

    public int Count => _domains.Count;

    public IReadOnlyList<string> Domains => _sorted;

    /// <summary>Il dominio della lista che copre il nome (lui stesso o un dominio padre), o null.</summary>
    public string? Find(string? name)
    {
        if (!DomainName.TryNormalize(name, out var n)) return null;
        foreach (var candidate in DomainName.SelfAndParents(n))
            if (_domains.Contains(candidate)) return candidate;
        return null;
    }
}
