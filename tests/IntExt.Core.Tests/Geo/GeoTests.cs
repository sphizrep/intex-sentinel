using System.Net;
using IntExt.Core.Geo;
using Xunit;

namespace IntExt.Core.Tests.Geo;

public class MmdbReaderTests
{
    /// <summary>Database come quello ufficiale di DB-IP (schema GeoIP2), con il Paese condiviso tramite puntatore.</summary>
    private static byte[] OfficialDb()
    {
        var w = new MmdbTestWriter();
        var germany = w.AddData(new Dictionary<string, object> { ["iso_code"] = "DE", ["names"] = new Dictionary<string, object> { ["en"] = "Germany" } });
        var frankfurt = w.AddData(new Dictionary<string, object>
        {
            ["city"] = new Dictionary<string, object> { ["names"] = new Dictionary<string, object> { ["en"] = "Frankfurt am Main", ["it"] = "Francoforte" } },
            ["country"] = new MmdbTestWriter.Pointer(germany),
            ["location"] = new Dictionary<string, object> { ["latitude"] = 50.11, ["longitude"] = 8.68 },
            ["is_in_european_union"] = true,
            ["subdivisions"] = new List<object> { new Dictionary<string, object> { ["names"] = new Dictionary<string, object> { ["en"] = "Hesse" } } },
        });
        var berlin = w.AddData(new Dictionary<string, object>
        {
            ["city"] = new Dictionary<string, object> { ["names"] = new Dictionary<string, object> { ["en"] = "Berlin" } },
            ["country"] = new MmdbTestWriter.Pointer(germany),
            ["location"] = new Dictionary<string, object> { ["latitude"] = 52.52, ["longitude"] = 13.40 },
        });
        w.AddNetwork("8.8.8.0/24", frankfurt);
        w.AddNetwork("185.220.101.0/24", berlin);
        return w.Build();
    }

    [Fact]
    public void FindsCityCountryAndCoordinatesInOfficialSchema()
    {
        using var reader = MmdbReader.FromBytes(OfficialDb());
        Assert.Equal("DBIP-City-Lite", reader.DatabaseType);
        Assert.Equal(4, reader.IpVersion);
        Assert.NotNull(reader.BuildTime);
        var hit = GeoRecord.From(reader.Find(IPAddress.Parse("8.8.8.8")), GeoPrecision.City);
        Assert.NotNull(hit);
        Assert.Equal("DE", hit!.Country);
        Assert.Equal("Francoforte", hit.City); // nome italiano quando c'è
        Assert.Equal(50.11, hit.Lat, 3);
        Assert.Equal(8.68, hit.Lon, 3);
        Assert.Equal(GeoPrecision.City, hit.Precision);
        Assert.Equal("Berlin", GeoRecord.From(reader.Find(IPAddress.Parse("185.220.101.4")), GeoPrecision.City)!.City);
    }

    [Fact]
    public void AddressOutsideEveryNetworkIsNotFound()
    {
        using var reader = MmdbReader.FromBytes(OfficialDb());
        Assert.Null(reader.Find(IPAddress.Parse("9.9.9.9")));
        Assert.Null(reader.Find(IPAddress.Parse("2a00:1450::1"))); // IPv6 in un database solo IPv4
        Assert.NotNull(reader.Find(IPAddress.Parse("::ffff:8.8.8.8"))); // IPv4 scritto come IPv6
    }

    [Fact]
    public void ReadsTheFlatSchemaOfSomeCopies()
    {
        var w = new MmdbTestWriter();
        var data = w.AddData(new Dictionary<string, object>
        {
            ["country_code"] = "it", ["city"] = "Turin", ["latitude"] = 45.07, ["longitude"] = 7.68,
        });
        w.AddNetwork("93.62.0.0/16", data);
        using var reader = MmdbReader.FromBytes(w.Build("dbip-city"));
        var hit = GeoRecord.From(reader.Find(IPAddress.Parse("93.62.1.1")), GeoPrecision.City);
        Assert.Equal(("IT", "Turin"), (hit!.Country, hit.City));
    }

    [Fact]
    public void CountryDatabaseGoesToTheCenterOfTheCountry()
    {
        var w = new MmdbTestWriter();
        var data = w.AddData(new Dictionary<string, object> { ["country"] = new Dictionary<string, object> { ["iso_code"] = "FR" } });
        w.AddNetwork("2.0.0.0/8", data);
        using var reader = MmdbReader.FromBytes(w.Build("DBIP-Country-Lite"));
        var hit = GeoRecord.From(reader.Find(IPAddress.Parse("2.1.2.3")), GeoPrecision.Country)!;
        Assert.Equal("FR", hit.Country);
        Assert.Null(hit.City);
        Assert.Equal(GeoPrecision.Country, hit.Precision);
        Assert.InRange(hit.Lat, 42, 51);
        Assert.InRange(hit.Lon, -5, 8);
        Assert.False(GeoSources.LooksValid(reader, GeoPrecision.Country)); // 8.8.8.8 non c'è: non è un database vero
    }

    [Fact]
    public void LooksValidAcceptsTheRightKindOnly()
    {
        using var reader = MmdbReader.FromBytes(OfficialDb());
        Assert.True(GeoSources.LooksValid(reader, GeoPrecision.City));
        Assert.True(GeoSources.LooksValid(reader, GeoPrecision.Country)); // un database città contiene anche il Paese
        var w = new MmdbTestWriter();
        w.AddNetwork("8.8.8.0/24", w.AddData(new Dictionary<string, object> { ["country"] = new Dictionary<string, object> { ["iso_code"] = "US" } }));
        using var asn = MmdbReader.FromBytes(w.Build("DBIP-ASN-Lite"));
        Assert.False(GeoSources.LooksValid(asn, GeoPrecision.City));
    }

    [Fact]
    public void BrokenFilesAreRejectedWithoutReadingOutside()
    {
        Assert.Throws<InvalidDataException>(() => MmdbReader.FromBytes(new byte[100]));
        var good = OfficialDb();
        // Albero dichiarato enorme: più grande del file.
        var tampered = (byte[])good.Clone();
        var truncated = good[..(good.Length / 3)];
        Assert.Throws<InvalidDataException>(() => MmdbReader.FromBytes(truncated));
        // Dati rovinati: il primo byte della sezione dati diventa un tipo inesistente.
        using var reader = MmdbReader.FromBytes(good);
        var dataStart = (int)(reader.NodeCount * 24 * 2 / 8 + 16);
        tampered[dataStart] = 0x00;
        tampered[dataStart + 1] = 0xF0; // tipo esteso 7 + 240
        using var bad = MmdbReader.FromBytes(tampered);
        Assert.Throws<InvalidDataException>(() => bad.Find(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void RecordWithoutCountryOrWithBadCoordinates()
    {
        Assert.Null(GeoRecord.From(null, GeoPrecision.City));
        Assert.Null(GeoRecord.From(new Dictionary<string, object?> { ["city"] = "X" }, GeoPrecision.City));
        var hit = GeoRecord.From(new Dictionary<string, object?> { ["country_code"] = "DE", ["latitude"] = 200.0, ["longitude"] = 8.0 }, GeoPrecision.City)!;
        Assert.Equal(GeoPrecision.Country, hit.Precision); // coordinate impossibili: centro del Paese
    }
}

public class WorldMapDataTests
{
    [Fact]
    public void LandDotsAndCountriesAreEmbedded()
    {
        Assert.InRange(WorldDots.Dots.Count, 50_000, 70_000);
        Assert.Equal("IT", WorldDots.CountryAt(41.9, 12.5));
        Assert.Equal("FR", WorldDots.CountryAt(48.85, 2.35));
        Assert.Equal("US", WorldDots.CountryAt(39.0, -100.0));
        Assert.Equal("RU", WorldDots.CountryAt(64.0, 175.0)); // la Russia oltre l'antimeridiano
        Assert.Null(WorldDots.CountryAt(40.0, -30.0)); // Atlantico
        Assert.True(WorldDots.Sample(4).Count < WorldDots.Sample(1).Count / 10);
    }

    [Fact]
    public void CountryNamesInItalianAndCenters()
    {
        Assert.Equal("Germania", GeoCountries.Name("DE"));
        Assert.Equal("Stati Uniti", GeoCountries.Name("us"));
        Assert.Equal("ZZ", GeoCountries.Name("ZZ"));
        var italy = GeoCountries.Center("IT")!.Value;
        Assert.InRange(italy.Lat, 40, 46);
        Assert.InRange(italy.Lon, 9, 16);
        Assert.NotNull(GeoCountries.Center("SG")); // troppo piccolo per la mappa, ma con un centro
    }

    [Fact]
    public void ParsesRunsOfCells()
    {
        var dots = WorldDots.Parse(new StringReader("step=0.5;lat0=80;lon0=-180\n2:0-1IT,4-4FR\n")).ToList();
        Assert.Equal(3, dots.Count);
        Assert.Equal(78.75f, dots[0].Lat);
        Assert.Equal(-179.75f, dots[0].Lon);
        Assert.Equal("FR", dots[2].Country);
    }
}

public class GeoSourcesTests
{
    [Fact]
    public void TriesThisMonthThenTheMonthBefore()
    {
        var urls = GeoSources.Candidates(GeoPrecision.City, new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
        Assert.Equal("https://download.db-ip.com/free/dbip-city-lite-2026-12.mmdb.gz", urls[0].ToString());
        Assert.Equal("https://download.db-ip.com/free/dbip-city-lite-2026-11.mmdb.gz", urls[1].ToString());
        var january = GeoSources.Candidates(GeoPrecision.Country, new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(1)));
        Assert.Equal("https://download.db-ip.com/free/dbip-country-lite-2026-12.mmdb.gz", january[0].ToString()); // ancora dicembre in UTC
        Assert.All(urls, u => Assert.Equal(Uri.UriSchemeHttps, u.Scheme));
    }

    [Fact]
    public void WarningAfter35DaysAndSizeLimits()
    {
        Assert.Equal(35, GeoSources.StaleAfter.TotalDays);
        Assert.True(GeoSources.MaxBytes(GeoPrecision.City) > 200L * 1024 * 1024);
        Assert.True(GeoSources.MaxBytes(GeoPrecision.Country) < GeoSources.MaxBytes(GeoPrecision.City));
        Assert.NotEqual(GeoSources.FileName(GeoPrecision.City), GeoSources.FileName(GeoPrecision.Country));
    }
}

public class MapAggregatorTests
{
    private static readonly Dictionary<string, GeoHit> Places = new()
    {
        ["8.8.8.8"] = new("DE", "Francoforte", 50.11, 8.68, GeoPrecision.City),
        ["8.8.4.4"] = new("DE", "Francoforte", 50.11, 8.68, GeoPrecision.City),
        ["1.1.1.1"] = new("DE", "Berlino", 52.52, 13.40, GeoPrecision.City),
        ["9.9.9.9"] = new("US", "Ashburn", 39.04, -77.49, GeoPrecision.City),
        ["4.4.4.4"] = new("IE", "Dublino", 53.35, -6.26, GeoPrecision.City),
        ["5.5.5.5"] = new("NL", "Amsterdam", 52.37, 4.9, GeoPrecision.City),
        ["185.220.101.4"] = new("RU", "Mosca", 55.75, 37.62, GeoPrecision.City),
        ["45.0.0.1"] = new("PL", "Varsavia", 52.23, 21.01, GeoPrecision.City),
        ["46.0.0.1"] = new("SE", "Stoccolma", 59.33, 18.07, GeoPrecision.City),
    };

    private static GeoHit? Locate(IPAddress ip) => Places.GetValueOrDefault(ip.ToString());

    private static List<MapFlow> Flows() =>
    [
        new("8.8.8.8", "dns.google", "chrome.exe", 100, 1000, 2),
        new("8.8.4.4", null, "steam.exe", 50, 500, 1),
        new("1.1.1.1", null, "chrome.exe", 10, 20, 1),
        new("9.9.9.9", null, "OneDrive.exe", 300, 900, 1),
        new("4.4.4.4", null, "Teams.exe", 10, 10, 1),
        new("5.5.5.5", null, "Teams.exe", 5, 5, 1),
        new("185.220.101.4", null, "updater.exe", 9_000, 9_000, 1) { Lists = ["FireHOL level1"] },
        new("192.168.1.1", null, "svchost.exe", 1, 1, 1),
        new("77.77.77.77", null, "svchost.exe", 1, 1, 1),
    ];

    [Fact]
    public void GroupsByCityAndRanksTheHeaviest()
    {
        var s = MapAggregator.Build(Flows(), Locate, byCity: true);
        Assert.Equal(6, s.Places.Count); // Francoforte unisce due indirizzi
        Assert.Equal(1, s.Local);
        Assert.Equal(1, s.Unlocated);
        Assert.Equal(8, s.Destinations);
        var frankfurt = s.Places.Single(p => p.City == "Francoforte");
        Assert.Equal(1650, frankfurt.Total);
        Assert.Equal(3, frankfurt.Connections);
        // La destinazione in blacklist ha più traffico di tutte ma non prende un posto tra i tre più pesanti (è rossa).
        Assert.Equal(0, s.Places.Single(p => p.City == "Mosca").Rank);
        Assert.Equal([1, 2, 3], s.Places.Where(p => p.Rank > 0).OrderBy(p => p.Rank).Select(p => p.Rank));
        Assert.Equal("Francoforte", s.Places.Single(p => p.Rank == 1).City);
        Assert.Equal(1, s.BlacklistedDestinations);
        Assert.True(s.Countries.Single(c => c.Country == "RU").Blacklisted);
        Assert.Equal(["chrome.exe", "steam.exe"], frankfurt.TopPrograms());
    }

    [Fact]
    public void BlockedThreatsWithoutTrafficAreAddedForThePeriod()
    {
        var now = new DateTimeOffset(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);
        var blocked = new List<BlockedDestination>
        {
            // Bloccata due giorni fa, ritentata un'ora fa: entra in «1 giorno».
            new("45.0.0.1", "evil.example", "svchost.exe", ["FireHOL level1"], now.AddDays(-2), 7, now.AddHours(-1)),
            // Bloccata 10 giorni fa e mai più ritentata: fuori da «1 settimana», dentro «2 settimane».
            new("46.0.0.1", null, null, [], now.AddDays(-10), 0, null),
            // Ha anche traffico nel periodo: resta la voce del traffico, con i tentativi.
            new("185.220.101.4", null, "tor.exe", ["Feodo"], now.AddDays(-1), 3, now.AddMinutes(-5)),
        };
        var week = MapAggregator.WithBlocked(Flows(), blocked, now.AddDays(-7));
        Assert.Equal(Flows().Count + 1, week.Count);
        var added = week.Single(f => f.Address == "45.0.0.1");
        Assert.True(added.BlockedThreat);
        Assert.True(added.Blacklisted);
        Assert.Equal(IntExt.Core.Ipc.VettedStatus.Blocked, added.Decision);
        Assert.Equal(0, added.Total);
        Assert.Equal(7, added.BlockedAttempts);
        var tor = week.Single(f => f.Address == "185.220.101.4");
        Assert.False(tor.BlockedThreat);
        Assert.Equal(3, tor.BlockedAttempts);
        Assert.DoesNotContain(week, f => f.Address == "46.0.0.1");

        var twoWeeks = MapAggregator.WithBlocked(Flows(), blocked, now.AddDays(-14));
        var manual = twoWeeks.Single(f => f.Address == "46.0.0.1");
        Assert.True(manual.Blacklisted); // bloccata a mano, senza liste: rossa lo stesso

        // Sulla mappa: Varsavia c'è, in rosso, senza traffico né connessioni, e non ruba un posto tra i tre più pesanti.
        var s = MapAggregator.Build(week, Locate, byCity: true);
        var warsaw = s.Places.Single(p => p.City == "Varsavia");
        Assert.True(warsaw.Blacklisted);
        Assert.Equal(0, warsaw.Rank);
        Assert.Equal(0, warsaw.Connections);
    }

    [Fact]
    public void ByCountryUsesTheCenterOfTheCountry()
    {
        var s = MapAggregator.Build(Flows(), Locate, byCity: false);
        var germany = s.Places.Single(p => p.Country == "DE");
        Assert.Null(germany.City);
        Assert.Equal(1680, germany.Total);
        Assert.Equal(GeoCountries.Center("DE")!.Value.Lat, germany.Lat);
        Assert.Equal(3, s.Countries.Single(c => c.Country == "DE").Destinations);
    }

    [Fact]
    public void FiltersByProgramAndBlacklist()
    {
        Assert.Equal(2, MapAggregator.Build(Flows(), Locate, true, onlyProgram: "CHROME.EXE").Places.Count);
        var bl = MapAggregator.Build(Flows(), Locate, true, onlyBlacklisted: true);
        Assert.Equal("Mosca", Assert.Single(bl.Places).City);
        Assert.Equal(0, bl.Local);
    }

    [Fact]
    public void IntensityIsRelativeToTheBusiestCountry()
    {
        var s = MapAggregator.Build(Flows(), Locate, true);
        Assert.Equal(1, s.Intensity("RU"), 3);
        Assert.InRange(s.Intensity("NL"), 0.2, 0.3);
        Assert.Equal(0, s.Intensity("JP"));
    }

    [Fact]
    public void MergeSumsConnectionsToTheSameAddressAndProgram()
    {
        var merged = MapAggregator.Merge(
        [
            new("8.8.8.8", null, "chrome.exe", 10, 20, 1),
            new("8.8.8.8", "dns.google", "Chrome.exe", 5, 5, 1) { Lists = ["x"] },
            new("8.8.8.8", null, "steam.exe", 1, 1, 1),
        ]);
        Assert.Equal(2, merged.Count);
        var chrome = merged.Single(m => m.Program!.StartsWith("c", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((15L, 25L, 2), (chrome.Sent, chrome.Received, chrome.Connections));
        Assert.Equal("dns.google", chrome.Host);
        Assert.True(chrome.Blacklisted);
    }
}

public class MapProjectionTests
{
    [Fact]
    public void FlatRoundTrip()
    {
        var (x, y) = MapProjection.Flat(45, 9, 1000);
        var (lat, lon) = MapProjection.Unflat(x, y, 1000);
        Assert.Equal(45, lat, 6);
        Assert.Equal(9, lon, 6);
        Assert.Equal(0, MapProjection.Flat(MapProjection.TopLat, -180, 1000).Y, 6);
    }

    [Fact]
    public void GlobeCenterBackAndInverse()
    {
        var (x, y, front) = MapProjection.Globe(42, 12, 42, 12);
        Assert.True(front);
        Assert.Equal(0, x, 6);
        Assert.Equal(0, y, 6);
        Assert.False(MapProjection.Globe(-42, -168, 42, 12).Front); // agli antipodi
        var north = MapProjection.Globe(60, 12, 42, 12);
        Assert.True(north.Y < 0); // il nord è in alto
        var p = MapProjection.Globe(50.1, 8.7, 42, 12);
        var back = MapProjection.Unglobe(p.X, p.Y, 42, 12)!.Value;
        Assert.Equal(50.1, back.Lat, 5);
        Assert.Equal(8.7, back.Lon, 5);
        Assert.Null(MapProjection.Unglobe(0.9, 0.9, 42, 12));
    }

    [Fact]
    public void GreatCircleAndDistance()
    {
        var points = MapProjection.GreatCircle(41.9, 12.5, 40.7, -74.0, 10).ToList();
        Assert.Equal(11, points.Count);
        Assert.Equal(41.9, points[0].Lat, 5);
        Assert.Equal(-74.0, points[^1].Lon, 5);
        Assert.True(points.Max(p => p.Lat) > 45); // il percorso più breve passa più a nord
        Assert.InRange(MapProjection.DistanceKm(41.9, 12.5, 45.46, 9.19), 460, 500); // Roma-Milano
    }
}
