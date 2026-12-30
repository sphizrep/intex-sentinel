using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Reflection;

namespace IntExt.Core.Geo;

/// <summary>Da dove arriva una posizione: database delle città, database dei Paesi o Paese della rete (database ASN).</summary>
public enum GeoPrecision { City, Country, Asn }

/// <summary>Posizione di un indirizzo: Paese (ISO a due lettere), città se nota, coordinate approssimate.</summary>
public sealed record GeoHit(string Country, string? City, double Lat, double Lon, GeoPrecision Precision)
{
    /// <summary>"Francoforte · Germania" o "Germania".</summary>
    public string Label => City is { Length: > 0 } c ? $"{c} · {GeoCountries.Name(Country)}" : GeoCountries.Name(Country);
}

/// <summary>
/// Legge Paese, città e coordinate da un record .mmdb. Accetta i due schemi in uso:
/// quello ufficiale di DB-IP (come GeoIP2: country.iso_code, city.names.en, location.latitude/longitude)
/// e quello "piatto" di alcune copie (country_code, city, latitude, longitude).
/// </summary>
public static class GeoRecord
{
    public static GeoHit? From(object? record, GeoPrecision precision)
    {
        if (record is not Dictionary<string, object?> map) return null;
        var country = Text(Path(map, "country", "iso_code")) ?? Text(map.GetValueOrDefault("country_code"))
                      ?? Text(Path(map, "registered_country", "iso_code"));
        if (country is not { Length: 2 }) return null;
        country = country.ToUpperInvariant();
        string? city = null;
        double? lat = null, lon = null;
        if (precision == GeoPrecision.City)
        {
            city = Name(Path(map, "city", "names")) ?? Text(map.GetValueOrDefault("city"));
            lat = Number(Path(map, "location", "latitude")) ?? Number(map.GetValueOrDefault("latitude"));
            lon = Number(Path(map, "location", "longitude")) ?? Number(map.GetValueOrDefault("longitude"));
        }
        if (lat is not { } la || lon is not { } lo || double.IsNaN(la) || double.IsNaN(lo) || Math.Abs(la) > 90 || Math.Abs(lo) > 180)
        {
            // Senza coordinate (database dei Paesi): il centro del Paese.
            if (GeoCountries.Center(country) is not { } center) return new GeoHit(country, null, double.NaN, double.NaN, GeoPrecision.Country);
            return new GeoHit(country, null, center.Lat, center.Lon, GeoPrecision.Country);
        }
        return new GeoHit(country, string.IsNullOrWhiteSpace(city) ? null : city.Trim(), la, lo, GeoPrecision.City);
    }

    private static object? Path(Dictionary<string, object?> map, string a, string b) =>
        map.GetValueOrDefault(a) is Dictionary<string, object?> inner ? inner.GetValueOrDefault(b) : null;

    /// <summary>Nome in italiano se c'è, altrimenti in inglese.</summary>
    private static string? Name(object? names) => names is Dictionary<string, object?> n
        ? Text(n.GetValueOrDefault("it")) ?? Text(n.GetValueOrDefault("en")) ?? n.Values.OfType<string>().FirstOrDefault()
        : null;

    private static string? Text(object? value) => value is string { Length: > 0 } s ? s : null;

    private static double? Number(object? value) => value switch
    {
        double d => d,
        long l => l,
        _ => null,
    };
}

/// <summary>Nomi italiani e inglesi e centro approssimato dei Paesi (risorsa countries.txt, generata da scripts/geo/make_world.js).</summary>
public static class GeoCountries
{
    private static readonly Lazy<Dictionary<string, (string Name, string English, double Lat, double Lon)>> Table = new(Load);

    public static string Name(string? code) =>
        code is { Length: 2 } && Table.Value.TryGetValue(code.ToUpperInvariant(), out var c) ? L.Current == Languages.Italian ? c.Name : c.English : code ?? "";

    public static (double Lat, double Lon)? Center(string? code) =>
        code is { Length: 2 } && Table.Value.TryGetValue(code.ToUpperInvariant(), out var c) && !double.IsNaN(c.Lat) ? (c.Lat, c.Lon) : null;

    private static Dictionary<string, (string, string, double, double)> Load()
    {
        var table = new Dictionary<string, (string, string, double, double)>(StringComparer.OrdinalIgnoreCase);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("IntExt.Core.Geo.countries.txt");
        if (stream is null) return table;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(';');
            if (parts.Length < 4 || parts[0].Length != 2) continue;
            var lat = double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ? a : double.NaN;
            var lon = double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) ? b : double.NaN;
            table[parts[0]] = (parts[1], parts.Length > 4 ? parts[4] : parts[1], lat, lon);
        }
        return table;
    }
}

/// <summary>Un punto della mappa a puntini: centro di una cella di terra e Paese a cui appartiene.</summary>
public readonly record struct WorldDot(float Lat, float Lon, string Country);

/// <summary>
/// La terra del planisfero come griglia di celle da 0,5° (risorsa world-dots.txt.gz, da Natural Earth 1:50m, pubblico dominio).
/// Per disegnare meno puntini a zoom basso si prende una cella ogni <c>stride</c> in entrambe le direzioni.
/// </summary>
public static class WorldDots
{
    public const double Step = 0.5;
    private static readonly Lazy<WorldDot[]> All = new(Load);

    public static IReadOnlyList<WorldDot> Dots => All.Value;

    /// <summary>Celle a passo <paramref name="stride"/> × 0,5° (1 = tutte, 2 = un grado, 4 = due gradi…).</summary>
    public static List<WorldDot> Sample(int stride)
    {
        stride = Math.Max(1, stride);
        var result = new List<WorldDot>(All.Value.Length / (stride * stride) + 16);
        foreach (var d in All.Value)
        {
            var row = (int)Math.Round((80 - Step / 2 - d.Lat) / Step);
            var col = (int)Math.Round((d.Lon + 180 - Step / 2) / Step);
            if (row % stride == 0 && (col + (row / stride % 2) * (stride / 2)) % stride == 0) result.Add(d);
        }
        return result;
    }

    private static readonly Lazy<Dictionary<int, string>> Cells = new(() =>
    {
        var cells = new Dictionary<int, string>(All.Value.Length);
        foreach (var d in All.Value) cells[CellOf(d.Lat, d.Lon)] = d.Country;
        return cells;
    });

    /// <summary>Paese della cella di terra che contiene il punto (clic sulla mappa); null sul mare.</summary>
    public static string? CountryAt(double lat, double lon)
    {
        if (double.IsNaN(lat) || double.IsNaN(lon) || lat > 80 || lat < -58) return null;
        lon = ((lon + 180) % 360 + 360) % 360 - 180;
        return Cells.Value.GetValueOrDefault(CellOf(lat, lon));
    }

    private static int CellOf(double lat, double lon)
    {
        var row = (int)Math.Floor((80 - lat) / Step);
        var col = (int)Math.Floor((lon + 180) / Step);
        return row * 1000 + Math.Clamp(col, 0, 719);
    }

    private static WorldDot[] Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("IntExt.Core.Geo.world-dots.txt.gz");
        if (stream is null) return [];
        using var reader = new StreamReader(new GZipStream(stream, CompressionMode.Decompress));
        return Parse(reader).ToArray();
    }

    /// <summary>Formato: prima riga "step=…;lat0=…;lon0=…", poi "riga:colonnaA-colonnaBCC,…" per ogni riga con terra.</summary>
    public static IEnumerable<WorldDot> Parse(TextReader reader)
    {
        var header = reader.ReadLine() ?? "";
        var values = header.Split(';').Select(p => p.Split('=')).Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => double.Parse(p[1], CultureInfo.InvariantCulture));
        var step = values.GetValueOrDefault("step", Step);
        var lat0 = values.GetValueOrDefault("lat0", 80);
        var lon0 = values.GetValueOrDefault("lon0", -180);
        while (reader.ReadLine() is { } line)
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || !int.TryParse(line.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var row)) continue;
            var lat = (float)(lat0 - (row + 0.5) * step);
            foreach (var run in line[(colon + 1)..].Split(','))
            {
                var dash = run.IndexOf('-');
                if (dash <= 0 || run.Length < dash + 4) continue;
                var country = run[^2..];
                if (!int.TryParse(run.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
                    !int.TryParse(run.AsSpan(dash + 1, run.Length - dash - 3), NumberStyles.None, CultureInfo.InvariantCulture, out var end)) continue;
                for (var c = start; c <= end; c++) yield return new WorldDot(lat, (float)(lon0 + (c + 0.5) * step), country);
            }
        }
    }
}

/// <summary>Fonti del database geografico (DB-IP Lite, licenza CC BY 4.0: va citato «IP Geolocation by DB-IP»).</summary>
public static class GeoSources
{
    public const string Attribution = "IP Geolocation by DB-IP";
    public static readonly Uri AttributionUrl = new("https://db-ip.com");

    /// <summary>DB-IP pubblica i file Lite una volta al mese: l'avviso compare dopo 35 giorni (scelta dell'utente, 0.21).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(35);

    /// <summary>Limite del file decompresso: oltre, il download si ferma (il database delle città è circa 130 MB).</summary>
    public static long MaxBytes(GeoPrecision kind) => kind == GeoPrecision.City ? 400L * 1024 * 1024 : 64L * 1024 * 1024;

    public static string FileName(GeoPrecision kind) => kind == GeoPrecision.City ? "dbip-city-lite.mmdb" : "dbip-country-lite.mmdb";

    /// <summary>Download indicativo per la pagina ("circa 120 MB").</summary>
    public static string DownloadSize(GeoPrecision kind) => kind == GeoPrecision.City ? L.T("geo-location.about-120-mb") : L.T("geo-location.about-8-mb");

    /// <summary>
    /// Indirizzi da provare, dal mese corrente al precedente (il file del mese esce nei primi giorni):
    /// https://download.db-ip.com/free/dbip-city-lite-2026-12.mmdb.gz
    /// </summary>
    public static IReadOnlyList<Uri> Candidates(GeoPrecision kind, DateTimeOffset now)
    {
        var name = kind == GeoPrecision.City ? "city" : "country";
        var utc = now.UtcDateTime;
        var first = new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return [Url(first), Url(first.AddMonths(-1))];
        Uri Url(DateTime month) => new($"https://download.db-ip.com/free/dbip-{name}-lite-{month:yyyy}-{month:MM}.mmdb.gz");
    }

    /// <summary>Il file è quello atteso: database DB-IP del tipo giusto, con un indirizzo pubblico noto che ha un Paese.</summary>
    public static bool LooksValid(MmdbReader reader, GeoPrecision kind)
    {
        var type = reader.DatabaseType;
        if (!type.Contains(kind == GeoPrecision.City ? "City" : "Country", StringComparison.OrdinalIgnoreCase) &&
            !(kind == GeoPrecision.Country && type.Contains("City", StringComparison.OrdinalIgnoreCase))) return false;
        return GeoRecord.From(reader.Find(IPAddress.Parse("8.8.8.8")), kind) is not null
               || GeoRecord.From(reader.Find(IPAddress.Parse("1.1.1.1")), kind) is not null;
    }
}
