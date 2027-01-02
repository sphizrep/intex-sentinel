using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using IntExt.Core.Ipc;

namespace IntExt.Core.Blacklists;

/// <summary>Una lista che segnala una destinazione. Domain è il dominio della lista che ha fatto scattare la segnalazione (null per gli IP).</summary>
public sealed record ListHit(string Id, string Name, ListMode Mode, string? Domain);

/// <summary>
/// Confronta un IP (e il nome a cui il PC l'ha chiesto) con tutte le liste caricate e dice quali lo segnalano.
/// Le liste di domini segnalano gli IP in due modi: il nome host della connessione è nella lista, oppure da pochi minuti
/// il DNS ha risposto con quell'IP a una domanda per un dominio in lista (<see cref="RecordResolution"/>).
/// Le liste spente non vengono confrontate. Thread-safe: le liste si sostituiscono in blocco quando vengono aggiornate.
/// </summary>
public sealed class BlacklistMatcher
{
    /// <summary>Per quanto tempo un IP restituito dal DNS per un dominio in lista resta segnalato.</summary>
    public static readonly TimeSpan ResolvedFor = TimeSpan.FromMinutes(10);

    private const int MaxResolved = 20_000;

    private sealed record Entry(Func<string> Label, IpRangeSet Ips, DomainSet Domains)
    {
        public string Name => Label();
        public int Count => Ips.Count + Domains.Count;
    }

    private ImmutableDictionary<string, Entry> _lists = ImmutableDictionary<string, Entry>.Empty;
    private ImmutableDictionary<string, ListMode> _modes = ImmutableDictionary<string, ListMode>.Empty;
    private readonly ConcurrentDictionary<IPAddress, (string Name, DateTimeOffset Until)> _resolved = new();

    /// <summary>Orologio per i test.</summary>
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    public void SetList(string id, string displayName, IpRangeSet set) =>
        ImmutableInterlocked.Update(ref _lists, l => l.SetItem(id, new Entry(() => displayName, set, DomainSet.Empty)));

    public void SetDomainList(string id, string displayName, DomainSet set) =>
        ImmutableInterlocked.Update(ref _lists, l => l.SetItem(id, new Entry(() => displayName, new IpRangeSet([]), set)));

    /// <summary>
    /// Lista con indirizzi e domini insieme (la blacklist manuale). Il suo nome è un testo dell'app: si chiede ogni volta, perché
    /// il servizio cambia lingua mentre gira.
    /// </summary>
    public void SetMixedList(string id, Func<string> displayName, IpRangeSet ips, DomainSet domains) =>
        ImmutableInterlocked.Update(ref _lists, l => l.SetItem(id, new Entry(displayName, ips, domains)));

    public void RemoveList(string id) => ImmutableInterlocked.Update(ref _lists, l => l.Remove(id));

    /// <summary>Comportamento di ogni lista; quelle non indicate valgono "Avviso".</summary>
    public void SetModes(IReadOnlyDictionary<string, ListMode> modes) =>
        _modes = modes.ToImmutableDictionary();

    public ListMode ModeOf(string id) => _modes.GetValueOrDefault(id, ListMode.Alert);

    /// <summary>Voci (intervalli o domini) di ogni lista caricata.</summary>
    public IReadOnlyDictionary<string, int> RangeCounts =>
        _lists.ToDictionary(kv => kv.Key, kv => kv.Value.Count);

    /// <summary>Gli intervalli della lista, per il blocco preventivo; vuoto se non è caricata o è di domini.</summary>
    public IpRangeSet? RangesOf(string id) => _lists.TryGetValue(id, out var e) ? e.Ips : null;

    /// <summary>
    /// Voci delle liste per la consultazione: con un IP nella ricerca, gli intervalli che lo contengono;
    /// con un nome di dominio, il dominio delle liste che lo copre; con altro testo, le voci il cui testo o nome di lista
    /// lo contiene. Al massimo <paramref name="limit"/>.
    /// </summary>
    public BlacklistBrowseResult Browse(string? query, int limit)
    {
        query = query?.Trim() ?? "";
        IPAddress? ip = null;
        if (query.Length > 0 && IPAddress.TryParse(query, out var parsed) && (query.Contains(':') || query.Count(c => c == '.') == 3))
            ip = parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed;
        var domainQuery = ip is null && DomainName.TryNormalize(query, out var d) ? d : null;

        var entries = new List<BlacklistEntryDto>();
        var total = 0;
        void Add(string id, string name, string text)
        {
            total++;
            if (entries.Count < limit) entries.Add(new BlacklistEntryDto(id, name, text));
        }

        foreach (var (id, e) in _lists.OrderBy(kv => kv.Value.Name, StringComparer.Ordinal))
        {
            if (ip is null || e.Ips.Contains(ip))
            {
                foreach (var range in e.Ips.Ranges)
                {
                    if (ip is not null && !range.Contains(ip)) continue;
                    var text = range.ToString();
                    if (ip is null && query.Length > 0
                        && !text.Contains(query, StringComparison.OrdinalIgnoreCase)
                        && !e.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Add(id, e.Name, text);
                }
            }

            if (e.Domains.Count == 0) continue;
            if (ip is not null)
            {
                if (ResolvedName(ip) is { } name && e.Domains.Find(name) is { } hit) Add(id, e.Name, hit);
                continue;
            }
            if (domainQuery is not null && e.Domains.Find(domainQuery) is { } covering)
            {
                Add(id, e.Name, covering);
                continue;
            }
            var listMatches = query.Length == 0 || e.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
            foreach (var domain in e.Domains.Domains)
                if (listMatches || domain.Contains(query, StringComparison.OrdinalIgnoreCase))
                    Add(id, e.Name, domain);
        }
        return new BlacklistBrowseResult(entries, total);
    }

    /// <summary>Nomi delle liste (non spente) che segnalano la destinazione; vuoto se non è pubblica o non è in nessuna lista.</summary>
    public IReadOnlyList<string> Match(IPAddress address, string? host = null) =>
        Hits(address, host).Select(h => h.Name).ToList();

    /// <summary>Le liste (non spente) che segnalano la destinazione, in ordine di nome.</summary>
    public IReadOnlyList<ListHit> Hits(IPAddress address, string? host = null)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (!IpClassifier.IsPublic(address)) return [];
        var resolved = ResolvedName(address);
        var result = new List<ListHit>();
        foreach (var (id, e) in _lists)
        {
            var mode = ModeOf(id);
            if (mode == ListMode.Off) continue;
            if (e.Ips.Contains(address))
            {
                result.Add(new ListHit(id, e.Name, mode, null));
                continue;
            }
            if (e.Domains.Count == 0) continue;
            var domain = e.Domains.Find(host) ?? (resolved is null ? null : e.Domains.Find(resolved));
            if (domain is not null) result.Add(new ListHit(id, e.Name, mode, domain));
        }
        return result.OrderBy(h => h.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Le liste di domini (non spente) che contengono il nome o un suo dominio padre.</summary>
    public IReadOnlyList<ListHit> HitsForName(string? name)
    {
        var result = new List<ListHit>();
        if (!DomainName.TryNormalize(name, out var n)) return result;
        foreach (var (id, e) in _lists)
        {
            var mode = ModeOf(id);
            if (mode == ListMode.Off || e.Domains.Count == 0) continue;
            if (e.Domains.Find(n) is { } domain) result.Add(new ListHit(id, e.Name, mode, domain));
        }
        return result.OrderBy(h => h.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Il DNS ha risposto alla domanda <paramref name="name"/> con <paramref name="addresses"/>. Se il nome è in una lista
    /// di domini, gli IP pubblici restano segnalati per <see cref="ResolvedFor"/>. Ritorna le liste che lo segnalano.
    /// </summary>
    public IReadOnlyList<ListHit> RecordResolution(string? name, IEnumerable<IPAddress> addresses)
    {
        var hits = HitsForName(name);
        if (hits.Count == 0) return hits;
        DomainName.TryNormalize(name, out var n);
        var until = Now() + ResolvedFor;
        if (_resolved.Count >= MaxResolved) PruneResolved();
        foreach (var a in addresses)
        {
            var ip = a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a;
            if (IpClassifier.IsPublic(ip)) _resolved[ip] = (n, until);
        }
        return hits;
    }

    private string? ResolvedName(IPAddress ip)
    {
        if (!_resolved.TryGetValue(ip, out var r)) return null;
        if (r.Until > Now()) return r.Name;
        _resolved.TryRemove(ip, out _);
        return null;
    }

    private void PruneResolved()
    {
        var now = Now();
        foreach (var (ip, r) in _resolved)
            if (r.Until <= now) _resolved.TryRemove(ip, out _);
        if (_resolved.Count >= MaxResolved) _resolved.Clear();
    }
}
