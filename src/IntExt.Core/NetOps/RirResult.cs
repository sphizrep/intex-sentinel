using System.Globalization;
using System.Text.Json;

namespace IntExt.Core.NetOps;

/// <summary>Un prefisso annunciato da un ASN, con la prima e l'ultima volta che RIPE RIS lo ha visto nel periodo.</summary>
public sealed record RirPrefix(string Prefix, DateTimeOffset? First, DateTimeOffset? Last);

/// <summary>Un vicino BGP: Side "left" = fornitore o pari (verso Internet), "right" = cliente; Power = quanti collettori lo vedono.</summary>
public sealed record RirNeighbour(int Asn, string Side, int Power, string? Name = null);

/// <summary>Un periodo in cui una rete (Origin) ha annunciato il prefisso cercato.</summary>
public sealed record RirAnnouncement(int Origin, string Prefix, DateTimeOffset Start, DateTimeOffset End, string? Name = null);

/// <summary>Una ROA che decide la validità RPKI.</summary>
public sealed record RirRoa(int Origin, string Prefix, int MaxLength, string Validity);

/// <summary>Dati di registrazione letti via RDAP dal registro competente.</summary>
public sealed class RirRegistration
{
    public string? Handle { get; set; }
    public string? Name { get; set; }
    public string? Range { get; set; }
    public string? Type { get; set; }
    public string? Status { get; set; }
    public string? Country { get; set; }
    public string? Registrant { get; set; }
    public string? AbuseEmail { get; set; }
    public DateTimeOffset? Registered { get; set; }
    public DateTimeOffset? LastChanged { get; set; }
    public string? Source { get; set; }
}

/// <summary>
/// Esito di una ricerca nella scheda RiR Query, salvato anche nel Registro (doppio clic = di nuovo questi dati, senza
/// contattare Internet). Gli elenchi sono tagliati per tenere piccolo il file del registro.
/// </summary>
public sealed class RirResult
{
    public const int MaxPrefixes = 300;
    public const int MaxNeighbours = 150;
    public const int MaxHistory = 60;

    public string Query { get; set; } = "";
    public RirQueryKind Kind { get; set; }
    public DateTimeOffset Time { get; set; }
    public double Seconds { get; set; }

    /// <summary>
    /// Per un indirizzo o un prefisso è il blocco di «prefix-overview», cioè il registro che lo ha assegnato
    /// («RIPE NCC (Status: ALLOCATED)»), non chi lo possiede: a schermo va <see cref="HolderShown"/>.
    /// </summary>
    public string? Holder { get; set; }

    /// <summary>
    /// Il titolare da mostrare: quello della registrazione (RDAP); se non ha un nome leggibile, il nome della
    /// registrazione (per un ASN prima il nome della rete); il registro solo quando non c'è altro. Calcolato qui e non
    /// salvato, così vale anche per le ricerche già nel Registro.
    /// </summary>
    public string? HolderShown()
    {
        var reg = Registration;
        var registrant = Readable(reg?.Registrant) is { } who && !string.Equals(who, reg?.Handle, StringComparison.OrdinalIgnoreCase) ? who : null;
        if (Kind == RirQueryKind.Asn) return registrant ?? Readable(Holder) ?? Readable(AsnHolder) ?? Readable(reg?.Name);
        return registrant ?? Readable(reg?.Name) ?? RegistryName(Holder) ?? Readable(AsnHolder);
    }

    /// <summary>Un nome che dice qualcosa: non vuoto, con almeno una lettera, non oscurato dal registro.</summary>
    private static string? Readable(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value) || !value.Any(char.IsLetter)) return null;
        return value.Contains("REDACTED", StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    /// <summary>«RIPE NCC (Status: ALLOCATED)» → «RIPE NCC».</summary>
    private static string? RegistryName(string? block)
    {
        var value = Readable(block);
        if (value is null) return null;
        var at = value.IndexOf(" (Status:", StringComparison.OrdinalIgnoreCase);
        return at > 0 ? value[..at].TrimEnd() : value;
    }

    public int? Asn { get; set; }
    public string? AsnHolder { get; set; }
    public List<int> Origins { get; set; } = new();
    public string? Prefix { get; set; }
    public bool? Announced { get; set; }
    public string? Rir { get; set; }
    public string? Country { get; set; }

    public string? RpkiStatus { get; set; }
    public List<RirRoa> Roas { get; set; } = new();

    public int PrefixesV4 { get; set; }
    public int PrefixesV6 { get; set; }
    public List<RirPrefix> Prefixes { get; set; } = new();

    public int NeighboursLeft { get; set; }
    public int NeighboursRight { get; set; }
    public List<RirNeighbour> Neighbours { get; set; } = new();

    public List<RirAnnouncement> History { get; set; } = new();

    public RirRegistration? Registration { get; set; }

    /// <summary>Percorsi BGP verso il prefisso visti dai collettori RIPE RIS (null: ricerca di un ASN, o salvata prima della 1.2.0).</summary>
    public BgpSnapshot? Bgp { get; set; }

    /// <summary>Servizi contattati ("RIPE Stat", "RDAP APNIC").</summary>
    public List<string> Sources { get; set; } = new();

    /// <summary>Parti non riuscite ("vicini: nessuna risposta"): il resto vale lo stesso.</summary>
    public List<string> Errors { get; set; } = new();

    /// <summary>Riga per il Registro: "AS13335 Cloudflare, Inc. · 1.1.1.0/24 · RPKI valido".</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Asn is { } a) parts.Add($"AS{a}" + (AsnHolder is { Length: > 0 } h ? " " + h : ""));
            else if (HolderShown() is { } holder) parts.Add(holder);
            if (Kind != RirQueryKind.Asn && Prefix is { } p && p != Query) parts.Add(p);
            if (Rir is { } r) parts.Add(r + (Country is { } c ? " " + c : ""));
            if (RpkiStatus is { } rpki) parts.Add("RPKI " + RpkiText(rpki));
            if (Kind == RirQueryKind.Asn && PrefixesV4 + PrefixesV6 > 0) parts.Add(L.N("rir-result.prefix-3", PrefixesV4 + PrefixesV6));
            return parts.Count == 0 ? L.T("rir-result.no-data-found") : string.Join(" · ", parts);
        }
    }

    public static string RpkiText(string status) => status.ToLowerInvariant() switch
    {
        "valid" => L.T("rir-result.valid"),
        "invalid" or "invalid_asn" or "invalid_length" => L.T("rir-result.not-valid"),
        "unknown" or "not-found" or "notfound" => L.T("rir-result.no-roa"),
        var s => s,
    };
}

/// <summary>
/// Letture delle risposte JSON di RIPE Stat (stat.ripe.net/data/…) e di RDAP. Nessuna rete qui: solo il testo ricevuto.
/// Campi mancanti o di forma inattesa vengono ignorati.
/// </summary>
public static class RirParsers
{
    private static JsonElement? Data(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d.Clone() : null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static int? Int(JsonElement e, string name) => int.TryParse(Str(e, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static IEnumerable<JsonElement> Arr(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static DateTimeOffset? Time(JsonElement e, string name) =>
        Str(e, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private static int? AsnOf(string? s) =>
        s is null ? null : int.TryParse(s.StartsWith("AS", StringComparison.OrdinalIgnoreCase) ? s[2..] : s, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>network-info: prefisso annunciato che contiene l'IP e ASN di origine.</summary>
    public static (string? Prefix, List<int> Asns) NetworkInfo(string json)
    {
        if (Data(json) is not { } d) return (null, []);
        var asns = Arr(d, "asns").Select(a => AsnOf(a.ValueKind == JsonValueKind.String ? a.GetString() : a.GetRawText())).OfType<int>().ToList();
        return (Str(d, "prefix"), asns);
    }

    /// <summary>prefix-overview: annunciato o no, ASN di origine con titolare, nome del blocco.</summary>
    public static (bool? Announced, List<(int Asn, string? Holder)> Asns, string? BlockName) PrefixOverview(string json)
    {
        if (Data(json) is not { } d) return (null, [], null);
        bool? announced = d.TryGetProperty("announced", out var a) && a.ValueKind is JsonValueKind.True or JsonValueKind.False ? a.GetBoolean() : null;
        var asns = Arr(d, "asns").Select(x => (Asn: Int(x, "asn"), Holder: Str(x, "holder"))).Where(x => x.Asn is not null)
            .Select(x => (x.Asn!.Value, x.Holder is { } h ? AsnDatabase.CleanName(h) : null)).ToList();
        var block = d.TryGetProperty("block", out var b) ? Str(b, "desc") ?? Str(b, "name") : null;
        return (announced, asns, block);
    }

    /// <summary>as-overview: titolare e se l'ASN annuncia qualcosa.</summary>
    public static (string? Holder, bool? Announced) AsOverview(string json)
    {
        if (Data(json) is not { } d) return (null, null);
        bool? announced = d.TryGetProperty("announced", out var a) && a.ValueKind is JsonValueKind.True or JsonValueKind.False ? a.GetBoolean() : null;
        return (Str(d, "holder") is { } h ? AsnDatabase.CleanName(h) : null, announced);
    }

    /// <summary>rir: il registro che gestisce la risorsa (l'ultimo dell'elenco).</summary>
    public static string? Rir(string json)
    {
        if (Data(json) is not { } d) return null;
        return Arr(d, "rirs").Select(r => Str(r, "rir")).LastOrDefault(r => r is not null) is { } rir ? NormalizeRir(rir) : null;
    }

    /// <summary>rir-stats-country: Paese di registrazione.</summary>
    public static string? Country(string json)
    {
        if (Data(json) is not { } d) return null;
        return Arr(d, "located_resources").Select(r => Str(r, "location")).FirstOrDefault(c => c is { Length: 2 })?.ToUpperInvariant();
    }

    /// <summary>rpki-validation: stato e ROA che lo decidono.</summary>
    public static (string? Status, List<RirRoa> Roas) Rpki(string json)
    {
        if (Data(json) is not { } d) return (null, []);
        var roas = Arr(d, "validating_roas").Select(r => new RirRoa(AsnOf(Str(r, "origin")) ?? 0, Str(r, "prefix") ?? "", Int(r, "max_length") ?? 0,
            Str(r, "validity") ?? "")).Where(r => r.Prefix.Length > 0).Take(20).ToList();
        return (Str(d, "status"), roas);
    }

    /// <summary>announced-prefixes: i prefissi annunciati dall'ASN (tutti contati, i primi tenuti).</summary>
    public static (int V4, int V6, List<RirPrefix> Prefixes) AnnouncedPrefixes(string json)
    {
        if (Data(json) is not { } d) return (0, 0, []);
        var all = Arr(d, "prefixes").Select(p =>
        {
            var timelines = Arr(p, "timelines").ToList();
            return new RirPrefix(Str(p, "prefix") ?? "", timelines.Select(t => Time(t, "starttime")).Min(), timelines.Select(t => Time(t, "endtime")).Max());
        }).Where(p => p.Prefix.Length > 0).ToList();
        var v6 = all.Count(p => p.Prefix.Contains(':'));
        return (all.Count - v6, v6, all.OrderBy(p => NetTarget.PrefixKey(p.Prefix), StringComparer.Ordinal).Take(RirResult.MaxPrefixes).ToList());
    }

    /// <summary>asn-neighbours: quanti a sinistra/destra e i vicini più visti.</summary>
    public static (int Left, int Right, List<RirNeighbour> Neighbours) Neighbours(string json)
    {
        if (Data(json) is not { } d) return (0, 0, []);
        // Versioni diverse dell'API: "power" (3.x) oppure "path_count" (4.x).
        var list = Arr(d, "neighbours").Select(n => new RirNeighbour(Int(n, "asn") ?? 0, Str(n, "type") ?? "uncertain",
                Int(n, "power") ?? Int(n, "path_count") ?? Int(n, "peer_count") ?? 0))
            .Where(n => n.Asn > 0).OrderByDescending(n => n.Power).ToList();
        var left = list.Count(n => n.Side == "left");
        var right = list.Count(n => n.Side == "right");
        if (d.TryGetProperty("neighbour_counts", out var c))
        {
            left = Int(c, "left") ?? left;
            right = Int(c, "right") ?? right;
        }
        return (left, right, list.Take(RirResult.MaxNeighbours).ToList());
    }

    /// <summary>routing-history: chi ha annunciato il prefisso e quando (periodi uniti per rete e prefisso, i più recenti prima).</summary>
    public static List<RirAnnouncement> RoutingHistory(string json)
    {
        if (Data(json) is not { } d) return [];
        var list = new List<RirAnnouncement>();
        foreach (var origin in Arr(d, "by_origin"))
        {
            if (AsnOf(Str(origin, "origin")) is not { } asn) continue;
            foreach (var p in Arr(origin, "prefixes"))
            {
                var prefix = Str(p, "prefix") ?? "";
                foreach (var t in Arr(p, "timelines"))
                    if (Time(t, "starttime") is { } s && Time(t, "endtime") is { } e)
                        list.Add(new RirAnnouncement(asn, prefix, s, e));
            }
        }
        return Merge(list).OrderByDescending(a => a.End).Take(RirResult.MaxHistory).ToList();
    }

    /// <summary>Unisce i periodi della stessa rete e dello stesso prefisso separati da meno di un giorno.</summary>
    public static IEnumerable<RirAnnouncement> Merge(IEnumerable<RirAnnouncement> items)
    {
        foreach (var group in items.GroupBy(a => (a.Origin, a.Prefix)))
        {
            RirAnnouncement? current = null;
            foreach (var a in group.OrderBy(a => a.Start))
            {
                if (current is null) { current = a; continue; }
                if (a.Start - current.End <= TimeSpan.FromDays(1)) current = current with { End = a.End > current.End ? a.End : current.End };
                else { yield return current; current = a; }
            }
            if (current is not null) yield return current;
        }
    }

    /// <summary>
    /// looking-glass: per ogni collettore (rrc) i router collegati e il percorso AS che ognuno usa verso il prefisso.
    /// Restituisce anche il luogo di ogni collettore e l'ora dei dati.
    /// </summary>
    public static (List<BgpRoute> Routes, Dictionary<string, string> Locations, DateTimeOffset? Time) LookingGlass(string json)
    {
        var routes = new List<BgpRoute>();
        var locations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Data(json) is not { } d) return (routes, locations, null);
        foreach (var rrc in Arr(d, "rrcs"))
        {
            var id = (Str(rrc, "rrc") ?? "").ToLowerInvariant();
            if (id.Length == 0) continue;
            if (Str(rrc, "location") is { Length: > 0 } place) locations[id] = Place(place);
            foreach (var peer in Arr(rrc, "peers"))
            {
                var path = peer.TryGetProperty("as_path", out var ap) && ap.ValueKind == JsonValueKind.Array
                    ? ap.EnumerateArray().Select(x => AsnOf(x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())).OfType<int>().ToArray()
                    : BgpRoutes.ParsePath(Str(peer, "as_path"));
                if (path.Length == 0 || Str(peer, "prefix") is not { Length: > 0 } prefix) continue;
                var communities = (Str(peer, "community") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                routes.Add(new BgpRoute(prefix, path, id, Str(peer, "peer") ?? "", Str(peer, "next_hop"), Str(peer, "origin"),
                    communities.Length > 32 ? communities[..32] : communities, Time(peer, "last_updated")));
            }
        }
        return (routes, locations, Time(d, "latest_time"));
    }

    /// <summary>"Amsterdam, Netherlands" → "Amsterdam" (basta la città; il nome intero resta se non c'è la virgola).</summary>
    private static string Place(string location)
    {
        var comma = location.IndexOf(',');
        var city = (comma > 0 ? location[..comma] : location).Trim();
        return city.Length > 40 ? city[..40] : city;
    }

    /// <summary>routing-status: quanti router dei collettori vedono la risorsa, su quanti in tutto (IPv4 o IPv6 secondo la risorsa).</summary>
    public static (int? Seeing, int? Total) RoutingStatus(string json, bool v6)
    {
        if (Data(json) is not { } d || !d.TryGetProperty("visibility", out var vis) || vis.ValueKind != JsonValueKind.Object) return (null, null);
        if (!vis.TryGetProperty(v6 ? "v6" : "v4", out var family)) return (null, null);
        return (Int(family, "ris_peers_seeing"), Int(family, "total_ris_peers"));
    }

    /// <summary>"RIPE NCC", "ARIN", … anche da "ripencc" o "RIPE".</summary>
    public static string NormalizeRir(string rir) => rir.Replace(" ", "").ToLowerInvariant() switch
    {
        "ripencc" or "ripe" => "RIPE NCC",
        var other => AsnDatabase.RirName(other),
    };

    /// <summary>Server RDAP del registro (null se sconosciuto: si usa ARIN, che rimanda al registro giusto).</summary>
    public static string? RdapBase(string? rir) => rir switch
    {
        "RIPE NCC" => "https://rdap.db.ripe.net/",
        "ARIN" => "https://rdap.arin.net/registry/",
        "APNIC" => "https://rdap.apnic.net/",
        "LACNIC" => "https://rdap.lacnic.net/rdap/",
        "AFRINIC" => "https://rdap.afrinic.net/rdap/",
        _ => null,
    };

    /// <summary>Risposta RDAP (ip o autnum): nome, blocco, stato, Paese, titolare, contatto abusi, date.</summary>
    public static RirRegistration Rdap(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var reg = new RirRegistration
        {
            Handle = Str(root, "handle"),
            Name = Str(root, "name"),
            Type = Str(root, "type"),
            Country = Str(root, "country")?.ToUpperInvariant(),
            Source = Str(root, "port43"),
        };
        if (Str(root, "startAddress") is { } s && Str(root, "endAddress") is { } e) reg.Range = $"{s} – {e}";
        else if (Int(root, "startAutnum") is { } sa && Int(root, "endAutnum") is { } ea) reg.Range = sa == ea ? $"AS{sa}" : $"AS{sa} – AS{ea}";
        var status = Arr(root, "status").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()).ToList();
        if (status.Count > 0) reg.Status = string.Join(", ", status);
        foreach (var ev in Arr(root, "events"))
        {
            var when = Time(ev, "eventDate");
            switch (Str(ev, "eventAction"))
            {
                case "registration": reg.Registered = when; break;
                case "last changed": reg.LastChanged = when; break;
            }
        }
        foreach (var (roles, vcard) in Entities(root, 0))
        {
            if (reg.AbuseEmail is null && roles.Contains("abuse") && VcardValue(vcard, "email") is { } mail) reg.AbuseEmail = mail;
            if (reg.Registrant is null && roles.Contains("registrant") && VcardValue(vcard, "fn") is { } fn) reg.Registrant = fn;
        }
        return reg;
    }

    private static IEnumerable<(HashSet<string> Roles, JsonElement Vcard)> Entities(JsonElement e, int depth)
    {
        if (depth > 4) yield break;
        foreach (var ent in Arr(e, "entities"))
        {
            var roles = Arr(ent, "roles").Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).ToHashSet();
            if (ent.TryGetProperty("vcardArray", out var v)) yield return (roles, v);
            foreach (var inner in Entities(ent, depth + 1)) yield return inner;
        }
    }

    /// <summary>Valore di una proprietà di una vCard jCard: ["vcard", [["fn", {}, "text", "Nome"], …]].</summary>
    private static string? VcardValue(JsonElement vcard, string property)
    {
        if (vcard.ValueKind != JsonValueKind.Array || vcard.GetArrayLength() < 2 || vcard[1].ValueKind != JsonValueKind.Array) return null;
        foreach (var item in vcard[1].EnumerateArray())
            if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() >= 4 && item[0].ValueKind == JsonValueKind.String &&
                item[0].GetString() == property && item[3].ValueKind == JsonValueKind.String && item[3].GetString() is { Length: > 0 } value)
                return value.Length > 200 ? value[..200] : value;
        return null;
    }
}
