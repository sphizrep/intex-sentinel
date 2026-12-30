using System.Diagnostics;
using System.Net.Http;
using IntExt.Core.NetOps;

namespace IntExt.App;

/// <summary>
/// RiR e BGP: interroga RIPE Stat (stat.ripe.net, dati di tutti i registri e percorsi BGP dei collettori RIPE RIS) e il server
/// RDAP del registro competente, SOLO quando l'utente preme «Cerca». Esce solo ciò che l'utente ha scritto (e le risorse che ne derivano,
/// es. l'ASN che annuncia l'IP); nessun altro dato del PC. Eccezione approvata alla regola "niente contatti esterni".
/// </summary>
public static class RirClient
{
    private const string RipeStat = "https://stat.ripe.net/data/";

    /// <summary>Etichetta richiesta da RIPE Stat per chi usa il servizio (nessun dato personale).</summary>
    private const string SourceApp = "IntExtMonitor";

    public static async Task<RirResult> QueryAsync(RirQueryTarget target, CancellationToken cancel, IProgress<string>? progress = null)
    {
        var watch = Stopwatch.StartNew();
        var result = new RirResult { Query = target.Text, Kind = target.Kind, Time = DateTimeOffset.Now };
        using var handler = new SocketsHttpHandler { UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10), MaxAutomaticRedirections = 3 };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(SourceApp);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, application/rdap+json");
        result.Sources.Add("RIPE Stat");

        async Task<string?> Stat(string name, string resource, string? extra = null)
        {
            var url = $"{RipeStat}{name}/data.json?resource={Uri.EscapeDataString(resource)}{extra}&sourceapp={SourceApp}";
            try { return await http.GetStringAsync(url, cancel); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                lock (result.Errors) result.Errors.Add($"{name}: {(ex is TaskCanceledException ? L.T("rir-client.no-reply-in-time") : ex.Message)}");
                return null;
            }
        }

        T? Safe<T>(string? json, Func<string, T> parse, string what)
        {
            if (json is null) return default;
            try { return parse(json); }
            catch (System.Text.Json.JsonException)
            {
                lock (result.Errors) result.Errors.Add(L.T("rir-client.unreadable-reply", what));
                return default;
            }
        }

        // ---- 1. Risorsa di partenza: prefisso e rete d'origine ----
        progress?.Report(L.T("rir-client.ripe-stat-holder-registry-and-country"));
        var resource = target.Resource;
        var rirTask = Stat("rir", resource);
        var countryTask = Stat("rir-stats-country", resource);
        if (target.Kind == RirQueryKind.Ip)
        {
            var (prefix, asns) = Safe(await Stat("network-info", resource), RirParsers.NetworkInfo, "network-info");
            result.Prefix = prefix;
            result.Origins = asns ?? [];
        }
        else if (target.Kind == RirQueryKind.Prefix) result.Prefix = target.Resource;
        else result.Asn = target.Asn;

        if (result.Prefix is { } p)
        {
            var (announced, origins, block) = Safe(await Stat("prefix-overview", p), RirParsers.PrefixOverview, "prefix-overview");
            result.Announced = announced;
            if (origins is { Count: > 0 })
            {
                result.Origins = origins.Select(o => o.Asn).Distinct().ToList();
                result.AsnHolder = origins[0].Holder;
            }
            result.Holder = block;
            if (result.Asn is null && result.Origins.Count > 0) result.Asn = result.Origins[0];
        }

        result.Rir = Safe(await rirTask, RirParsers.Rir, "rir");
        result.Country = Safe(await countryTask, RirParsers.Country, "rir-stats-country");
        var db = await AsnStore.GetAsync();
        if (result.Rir is null && result.Asn is { } known && db?.Info(known) is { Rir: { } localRir }) result.Rir = localRir;

        // ---- 2. In parallelo: RDAP, RPKI, storico, prefissi e vicini dell'ASN ----
        progress?.Report(L.T("rir-client.ripe-stat-and-rdap-prefixes-neighbours"));
        var rdapBase = RirParsers.RdapBase(result.Rir) ?? "https://rdap.arin.net/registry/";
        var rdapUrl = target.Kind == RirQueryKind.Asn ? $"{rdapBase}autnum/{target.Asn}" : $"{rdapBase}ip/{target.Resource}";
        result.Sources.Add("RDAP " + (result.Rir ?? L.T("rir-client.arin-points-to-right-registry")));
        var rdapTask = GetRdapAsync(http, rdapUrl, result, cancel);
        var rpkiTask = result.Asn is { } ra && result.Prefix is { } rp ? Stat("rpki-validation", $"AS{ra}", $"&prefix={Uri.EscapeDataString(rp)}") : Task.FromResult<string?>(null);
        var historyTask = result.Prefix is { } hp ? Stat("routing-history", hp) : Task.FromResult<string?>(null);
        var overviewTask = result.Asn is { } oa ? Stat("as-overview", $"AS{oa}") : Task.FromResult<string?>(null);
        var prefixesTask = result.Asn is { } pa ? Stat("announced-prefixes", $"AS{pa}") : Task.FromResult<string?>(null);
        var neighboursTask = result.Asn is { } na ? Stat("asn-neighbours", $"AS{na}") : Task.FromResult<string?>(null);
        // Show route e propagazione (1.2.0): i percorsi AS visti dai collettori RIPE RIS. Per un ASN non si chiede nulla:
        // «looking-glass» risponde solo per un indirizzo o un prefisso.
        var bgpTask = target.Kind == RirQueryKind.Asn ? Task.FromResult<string?>(null) : Stat("looking-glass", target.Resource);
        var visibilityTask = result.Prefix is { } vp ? Stat("routing-status", vp) : Task.FromResult<string?>(null);
        await Task.WhenAll(rdapTask, rpkiTask, historyTask, overviewTask, prefixesTask, neighboursTask, bgpTask, visibilityTask);

        result.Registration = await rdapTask;
        var rpki = Safe(await rpkiTask, RirParsers.Rpki, "rpki-validation");
        result.RpkiStatus = rpki.Status;
        result.Roas = rpki.Roas ?? [];
        result.History = Safe(await historyTask, RirParsers.RoutingHistory, "routing-history") ?? [];
        var (asHolder, _) = Safe(await overviewTask, RirParsers.AsOverview, "as-overview");
        if (asHolder is not null) result.AsnHolder = asHolder;
        var announcedPrefixes = Safe(await prefixesTask, RirParsers.AnnouncedPrefixes, "announced-prefixes");
        if (announcedPrefixes.Prefixes is not null) (result.PrefixesV4, result.PrefixesV6, result.Prefixes) = announcedPrefixes;
        var neighbours = Safe(await neighboursTask, RirParsers.Neighbours, "asn-neighbours");
        if (neighbours.Neighbours is not null) (result.NeighboursLeft, result.NeighboursRight, result.Neighbours) = neighbours;

        if (target.Kind != RirQueryKind.Asn)
        {
            var glass = Safe(await bgpTask, RirParsers.LookingGlass, "looking-glass");
            // Un prefisso scritto a mano che non è annunciato proprio così non dà percorsi: si chiede allora il suo primo
            // indirizzo, e la risposta è il prefisso annunciato che lo contiene.
            if (glass.Routes is not { Count: > 0 } && target.Kind == RirQueryKind.Prefix && target.Address is { } first)
            {
                progress?.Report(L.T("rir-client.ripe-stat-paths-prefix-that-contains"));
                glass = Safe(await Stat("looking-glass", first.ToString()), RirParsers.LookingGlass, "looking-glass");
            }
            if (glass.Routes is { Count: > 0 } routes)
            {
                var bgp = BgpRoutes.Group(routes, glass.Locations, glass.Time);
                var (seeing, total) = Safe(await visibilityTask, json => RirParsers.RoutingStatus(json, bgp.Prefix.Contains(':')), "routing-status");
                if (total is > 0 && bgp.Prefix == result.Prefix) bgp.TotalPeers = Math.Max(total.Value, seeing ?? 0);
                if (db is not null)
                    foreach (var asn in bgp.Paths.SelectMany(g => g.Path).Distinct())
                        if (db.Info(asn)?.Name is { Length: > 0 } name) bgp.Names[asn] = name;
                result.Bgp = bgp;
            }
        }

        // Nomi dei vicini e delle reti dello storico dal database ASN locale (nessuna domanda in più).
        if (db is not null)
        {
            result.Neighbours = result.Neighbours.Select(n => n with { Name = db.Info(n.Asn)?.Name }).ToList();
            result.History = result.History.Select(h => h with { Name = db.Info(h.Origin)?.Name }).ToList();
        }
        if (target.Kind == RirQueryKind.Asn) result.Holder ??= result.Registration?.Registrant ?? result.AsnHolder;
        result.Holder ??= result.Registration?.Registrant ?? result.Registration?.Name;
        result.Country ??= result.Registration?.Country;
        result.Seconds = watch.Elapsed.TotalSeconds;
        return result;
    }

    private static async Task<RirRegistration?> GetRdapAsync(HttpClient http, string url, RirResult result, CancellationToken cancel)
    {
        try
        {
            using var response = await http.GetAsync(url, cancel);
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) throw new HttpRequestException(L.T("rir-client.redirected-away-from-https"));
            response.EnsureSuccessStatusCode();
            var reg = RirParsers.Rdap(await response.Content.ReadAsStringAsync(cancel));
            reg.Source ??= response.RequestMessage?.RequestUri?.Host;
            return reg;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException && !cancel.IsCancellationRequested)
        {
            lock (result.Errors) result.Errors.Add("RDAP: " + (ex is TaskCanceledException ? L.T("rir-client.no-reply-in-time") : ex.Message));
            return null;
        }
    }
}
