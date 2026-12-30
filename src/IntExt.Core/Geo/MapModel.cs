using System.Net;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;

namespace IntExt.Core.Geo;

/// <summary>
/// Una destinazione da mettere sulla mappa: indirizzo remoto con il traffico del periodo scelto
/// (connessioni attive adesso, oppure i totali dello storico per 1 ora, 24 ore o 7 giorni).
/// </summary>
public sealed record MapFlow(string Address, string? Host, string? Program, long Sent, long Received, int Connections)
{
    /// <summary>Liste che segnalano l'indirizzo (vuoto se pulito).</summary>
    public IReadOnlyList<string> Lists { get; init; } = [];

    /// <summary>Decisione presa (Vagliate): bloccata, consentita, da vagliare, o null se non è mai stata in blacklist.</summary>
    public VettedStatus? Decision { get; init; }

    /// <summary>Porta remota e PID della connessione principale (solo "Adesso").</summary>
    public int Port { get; init; }
    public int ProcessId { get; init; }

    /// <summary>
    /// Minaccia bloccata senza traffico nel periodo (riscontro 0.22.5): destinazione Bloccata nelle Vagliate, aggiunta alla mappa
    /// anche se non ha scambiato byte (il blocco l'ha fermata prima), così le minacce passate restano visibili.
    /// </summary>
    public bool BlockedThreat { get; init; }

    /// <summary>Tentativi fermati dal blocco (in tutto) e ultimo tentativo; 0 e null se non è bloccata o non ci ha mai riprovato.</summary>
    public long BlockedAttempts { get; init; }
    public DateTimeOffset? LastBlocked { get; init; }

    public long Total => Sent + Received;
    public bool Blacklisted => Lists.Count > 0 || BlockedThreat;
}

/// <summary>Una destinazione Bloccata nelle Vagliate, da mettere sulla mappa come minaccia bloccata.</summary>
public sealed record BlockedDestination(string Address, string? Host, string? Program, IReadOnlyList<string> Lists,
    DateTimeOffset DecidedAt, long Attempts, DateTimeOffset? LastAttempt)
{
    /// <summary>Ultima volta in cui la destinazione ha fatto parlare di sé: blocco deciso o ultimo tentativo fermato.</summary>
    public DateTimeOffset LastSeen => LastAttempt is { } a && a > DecidedAt ? a : DecidedAt;
}

/// <summary>Un luogo sulla mappa (città, o Paese se la città non è nota): somma delle destinazioni che vi cadono.</summary>
public sealed class MapPlace
{
    public required string Key { get; init; }
    public required string Country { get; init; }
    public string? City { get; init; }
    public double Lat { get; init; }
    public double Lon { get; init; }
    public long Sent { get; set; }
    public long Received { get; set; }
    public int Connections { get; set; }
    public List<MapFlow> Flows { get; } = new();
    public long Total => Sent + Received;
    public bool Blacklisted => Flows.Any(f => f.Blacklisted);

    /// <summary>1, 2, 3 = i tre luoghi col traffico maggiore (in ambra sulla mappa); 0 = gli altri.</summary>
    public int Rank { get; set; }

    public string Label => City is { Length: > 0 } c ? $"{c} · {GeoCountries.Name(Country)}" : GeoCountries.Name(Country);

    /// <summary>I programmi con più traffico verso questo luogo, per il riquadro al passaggio del mouse.</summary>
    public IReadOnlyList<string> TopPrograms(int count = 3) => Flows.Where(f => f.Program is { Length: > 0 })
        .GroupBy(f => f.Program!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Sum(f => f.Total))
        .Take(count).Select(g => g.Key).ToList();
}

/// <summary>Totale di un Paese, per la classifica a destra e per colorare i puntini.</summary>
public sealed record CountryTotal(string Country, long Sent, long Received, int Connections, int Destinations, bool Blacklisted)
{
    public long Total => Sent + Received;
}

public sealed record MapSummary(
    IReadOnlyList<MapPlace> Places,
    IReadOnlyList<CountryTotal> Countries,
    int Destinations,
    int Unlocated,
    int Local,
    long Sent,
    long Received)
{
    public static MapSummary Empty { get; } = new([], [], 0, 0, 0, 0, 0);

    public int BlacklistedDestinations => Places.Sum(p => p.Flows.Count(f => f.Blacklisted));

    /// <summary>Intensità del Paese da 0 a 1 rispetto al Paese col traffico maggiore (radice: i piccoli restano visibili).</summary>
    public double Intensity(string country)
    {
        var max = Countries.Count == 0 ? 0 : Countries.Max(c => c.Total);
        var c = Countries.FirstOrDefault(c => c.Country == country);
        if (c is null || max <= 0) return c is null ? 0 : 0.25;
        return Math.Clamp(0.2 + 0.8 * Math.Sqrt((double)c.Total / max), 0.2, 1);
    }
}

/// <summary>Raggruppa le destinazioni per luogo (città o Paese) usando la funzione di ricerca della posizione.</summary>
public static class MapAggregator
{
    public static MapSummary Build(IEnumerable<MapFlow> flows, Func<IPAddress, GeoHit?> locate, bool byCity, string? onlyProgram = null,
        bool onlyBlacklisted = false)
    {
        var places = new Dictionary<string, MapPlace>(StringComparer.Ordinal);
        int unlocated = 0, local = 0;
        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long sent = 0, received = 0;
        foreach (var flow in flows)
        {
            if (onlyProgram is not null && !string.Equals(flow.Program, onlyProgram, StringComparison.OrdinalIgnoreCase)) continue;
            if (onlyBlacklisted && !flow.Blacklisted) continue;
            if (!IPAddress.TryParse(flow.Address, out var ip) || !IpClassifier.IsPublic(ip))
            {
                local++;
                continue;
            }
            addresses.Add(flow.Address);
            sent += flow.Sent;
            received += flow.Received;
            if (locate(ip) is not { } hit || double.IsNaN(hit.Lat))
            {
                unlocated++;
                continue;
            }
            var city = byCity ? hit.City : null;
            var (lat, lon) = byCity || GeoCountries.Center(hit.Country) is not { } center ? (hit.Lat, hit.Lon) : center;
            var key = city is null ? hit.Country : $"{hit.Country}|{city}";
            if (!places.TryGetValue(key, out var place))
                places[key] = place = new MapPlace { Key = key, Country = hit.Country, City = city, Lat = lat, Lon = lon };
            place.Sent += flow.Sent;
            place.Received += flow.Received;
            place.Connections += flow.BlockedThreat ? 0 : Math.Max(1, flow.Connections);
            place.Flows.Add(flow);
        }
        var ordered = places.Values.OrderByDescending(p => p.Total).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
        var rank = 0;
        foreach (var p in ordered)
            if (rank < 3 && p.Total > 0 && !p.Blacklisted) p.Rank = ++rank;
        var countries = ordered.GroupBy(p => p.Country)
            .Select(g => new CountryTotal(g.Key, g.Sum(p => p.Sent), g.Sum(p => p.Received), g.Sum(p => p.Connections),
                g.SelectMany(p => p.Flows).Select(f => f.Address).Distinct(StringComparer.OrdinalIgnoreCase).Count(), g.Any(p => p.Blacklisted)))
            .OrderByDescending(c => c.Total).ThenBy(c => c.Country, StringComparer.Ordinal).ToList();
        return new MapSummary(ordered, countries, addresses.Count, unlocated, local, sent, received);
    }

    /// <summary>
    /// Aggiunge le minacce bloccate del periodo (bloccate o ritentate da <paramref name="from"/> in poi) che non hanno traffico:
    /// una voce senza byte, Bloccata. Le destinazioni bloccate che hanno anche traffico restano come sono, con i tentativi fermati.
    /// </summary>
    public static List<MapFlow> WithBlocked(IEnumerable<MapFlow> flows, IEnumerable<BlockedDestination> blocked, DateTimeOffset from)
    {
        var byAddress = blocked.GroupBy(b => b.Address, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.LastSeen).First(), StringComparer.OrdinalIgnoreCase);
        var result = new List<MapFlow>();
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var flow in flows)
        {
            present.Add(flow.Address);
            result.Add(byAddress.TryGetValue(flow.Address, out var b) ? flow with { BlockedAttempts = b.Attempts, LastBlocked = b.LastAttempt } : flow);
        }
        foreach (var b in byAddress.Values.Where(b => !present.Contains(b.Address) && b.LastSeen >= from).OrderByDescending(b => b.LastSeen))
            result.Add(new MapFlow(b.Address, b.Host, b.Program, 0, 0, 0)
            {
                Lists = b.Lists, Decision = VettedStatus.Blocked, BlockedThreat = true, BlockedAttempts = b.Attempts, LastBlocked = b.LastAttempt,
            });
        return result;
    }

    /// <summary>
    /// Connessioni attive → una voce per indirizzo e programma (più connessioni verso lo stesso indirizzo diventano una sola,
    /// con i byte sommati).
    /// </summary>
    public static List<MapFlow> Merge(IEnumerable<MapFlow> connections) => connections
        .GroupBy(c => (c.Address.ToLowerInvariant(), (c.Program ?? "").ToLowerInvariant()))
        .Select(g => g.First() with
        {
            Sent = g.Sum(c => c.Sent), Received = g.Sum(c => c.Received), Connections = g.Sum(c => Math.Max(1, c.Connections)),
            Host = g.Select(c => c.Host).FirstOrDefault(h => !string.IsNullOrEmpty(h)),
            Lists = g.SelectMany(c => c.Lists).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        })
        .ToList();
}

/// <summary>Testi della mappa.</summary>
public static class MapLabels
{
    /// <summary>
    /// Nome del programma di una voce dello storico: il traffico dell'app stessa (aggiornamento di liste e database, RiR Query)
    /// porta il nome che l'utente conosce invece di quello dell'eseguibile; null se il programma non è noto.
    /// </summary>
    public static string? Program(string? name, string? path, string? ownPath)
    {
        if (path is { Length: > 0 } && ownPath is { Length: > 0 } && string.Equals(path, ownPath, StringComparison.OrdinalIgnoreCase))
            return L.T("map-model.this-app", AppIdentity.DisplayName);
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }
}

/// <summary>Proiezioni della mappa: planisfero (equirettangolare, ritagliato ai poli) e globo (ortografica).</summary>
public static class MapProjection
{
    /// <summary>Latitudini mostrate dal planisfero: l'Antartide e il Nord estremo non servono.</summary>
    public const double TopLat = 80, BottomLat = -58;

    /// <summary>Planisfero: x e y nella mappa intera larga <paramref name="width"/> (da -180° a 180°).</summary>
    public static (double X, double Y) Flat(double lat, double lon, double width)
    {
        var height = width * (TopLat - BottomLat) / 360;
        return ((lon + 180) / 360 * width, (TopLat - lat) / (TopLat - BottomLat) * height);
    }

    /// <summary>Inverso di <see cref="Flat"/>.</summary>
    public static (double Lat, double Lon) Unflat(double x, double y, double width)
    {
        var height = width * (TopLat - BottomLat) / 360;
        return (TopLat - y / height * (TopLat - BottomLat), x / width * 360 - 180);
    }

    /// <summary>
    /// Globo: coordinate sul disco di raggio 1 centrato in (0,0), con il centro della vista in (<paramref name="lat0"/>, <paramref name="lon0"/>).
    /// <c>Front</c> è falso per i punti sull'altra faccia.
    /// </summary>
    public static (double X, double Y, bool Front) Globe(double lat, double lon, double lat0, double lon0)
    {
        var φ = lat * Math.PI / 180;
        var λ = (lon - lon0) * Math.PI / 180;
        var φ0 = lat0 * Math.PI / 180;
        var cosC = Math.Sin(φ0) * Math.Sin(φ) + Math.Cos(φ0) * Math.Cos(φ) * Math.Cos(λ);
        var x = Math.Cos(φ) * Math.Sin(λ);
        var y = Math.Cos(φ0) * Math.Sin(φ) - Math.Sin(φ0) * Math.Cos(φ) * Math.Cos(λ);
        return (x, -y, cosC >= 0);
    }

    /// <summary>Inverso di <see cref="Globe"/>: il punto del disco (x a destra, y in basso) → latitudine e longitudine; null fuori dal globo.</summary>
    public static (double Lat, double Lon)? Unglobe(double x, double y, double lat0, double lon0)
    {
        y = -y;
        var ρ = Math.Sqrt(x * x + y * y);
        if (ρ > 1) return null;
        var φ0 = lat0 * Math.PI / 180;
        if (ρ < 1e-12) return (lat0, lon0);
        var c = Math.Asin(ρ);
        var lat = Math.Asin(Math.Cos(c) * Math.Sin(φ0) + y * Math.Sin(c) * Math.Cos(φ0) / ρ);
        var lon = lon0 * Math.PI / 180 + Math.Atan2(x * Math.Sin(c), ρ * Math.Cos(c) * Math.Cos(φ0) - y * Math.Sin(c) * Math.Sin(φ0));
        var deg = lon * 180 / Math.PI;
        deg = ((deg + 180) % 360 + 360) % 360 - 180;
        return (lat * 180 / Math.PI, deg);
    }

    /// <summary>Punti lungo l'arco di cerchio massimo tra due luoghi (per le linee sul globo), estremi compresi.</summary>
    public static IEnumerable<(double Lat, double Lon)> GreatCircle(double lat1, double lon1, double lat2, double lon2, int segments)
    {
        var a = ToVector(lat1, lon1);
        var b = ToVector(lat2, lon2);
        var dot = Math.Clamp(a.X * b.X + a.Y * b.Y + a.Z * b.Z, -1, 1);
        var ω = Math.Acos(dot);
        for (var i = 0; i <= segments; i++)
        {
            var t = (double)i / segments;
            double x, y, z;
            if (ω < 1e-9) (x, y, z) = (a.X, a.Y, a.Z);
            else
            {
                var s1 = Math.Sin((1 - t) * ω) / Math.Sin(ω);
                var s2 = Math.Sin(t * ω) / Math.Sin(ω);
                (x, y, z) = (s1 * a.X + s2 * b.X, s1 * a.Y + s2 * b.Y, s1 * a.Z + s2 * b.Z);
            }
            yield return (Math.Asin(Math.Clamp(z, -1, 1)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI);
        }
    }

    /// <summary>Distanza in km sul globo (per scegliere quanto curvare le linee).</summary>
    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        var a = ToVector(lat1, lon1);
        var b = ToVector(lat2, lon2);
        return 6371 * Math.Acos(Math.Clamp(a.X * b.X + a.Y * b.Y + a.Z * b.Z, -1, 1));
    }

    private static (double X, double Y, double Z) ToVector(double lat, double lon)
    {
        var φ = lat * Math.PI / 180;
        var λ = lon * Math.PI / 180;
        return (Math.Cos(φ) * Math.Cos(λ), Math.Cos(φ) * Math.Sin(λ), Math.Sin(φ));
    }
}
