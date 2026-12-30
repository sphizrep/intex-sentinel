using System.Net;
using IntExt.Core.Blacklists;
using IntExt.Core.NetOps;

namespace IntExt.Core.Tests.NetOps;

public class AsnDatabaseTests
{
    private static readonly string[] Ip2Asn =
    [
        "1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET",
        "1.0.1.0\t1.0.3.255\t0\tNone\tNot routed",
        "93.32.0.0\t93.63.255.255\t3269\tIT\tASN-IBSNAZ",
        "2606:4700::\t2606:4700:ffff:ffff:ffff:ffff:ffff:ffff\t13335\tUS\tCLOUDFLARENET",
        "riga rotta",
    ];

    private static readonly string[] AsNames =
    [
        "13335 CLOUDFLARENET - Cloudflare, Inc., US",
        "3269 ASN-IBSNAZ, IT",
    ];

    private static readonly string[] Delegated =
    [
        "2|ripencc|20261211|1|19830705|20261211|+0100",
        "ripencc|*|asn|*|38000|summary",
        "ripencc|IT|asn|3269|1|19940101|allocated|abc",
        "arin|US|asn|13335|1|20100714|assigned|def",
        "ripencc|IT|ipv4|93.32.0.0|2097152|20070101|allocated|abc",
    ];

    [Fact]
    public void Lookup_finds_ipv4_and_ipv6_with_name_country_and_registry()
    {
        var db = AsnDatabase.Build(Ip2Asn, AsNames, Delegated);
        Assert.Equal(3, db.Ranges); // la riga "Not routed" (ASN 0) e quella rotta sono scartate

        var tim = db.Lookup(IPAddress.Parse("93.63.100.141"))!;
        Assert.Equal(3269, tim.Asn);
        Assert.Equal("ASN-IBSNAZ", tim.Name);
        Assert.Equal("IT", tim.Country);
        Assert.Equal("RIPE NCC", tim.Rir);
        Assert.Equal("AS3269 ASN-IBSNAZ", tim.Label);

        var cf6 = db.Lookup(IPAddress.Parse("2606:4700::1111"))!;
        Assert.Equal(13335, cf6.Asn);
        Assert.Equal("Cloudflare, Inc.", cf6.Name); // da asn.txt, senza il prefisso tecnico ripetuto
        Assert.Equal("ARIN", cf6.Rir);
    }

    [Theory]
    [InlineData("1.0.2.5")]      // blocco non annunciato
    [InlineData("8.8.8.8")]      // fuori da ogni blocco
    [InlineData("192.168.1.1")]
    public void Lookup_returns_null_outside_known_ranges(string ip) =>
        Assert.Null(AsnDatabase.Build(Ip2Asn).Lookup(IPAddress.Parse(ip)));

    [Fact]
    public void Empty_database_finds_nothing() => Assert.Null(AsnDatabase.Empty.Lookup(IPAddress.Parse("1.1.1.1")));

    [Theory]
    [InlineData("13335 CLOUDFLARENET, US", 13335, "CLOUDFLARENET", "US")]
    [InlineData("3269 ASN-IBSNAZ Telecom Italia, IT", 3269, "ASN-IBSNAZ Telecom Italia", "IT")]
    [InlineData("64512 SENZA-PAESE", 64512, "SENZA-PAESE", null)]
    public void ParseAsName_reads_number_name_and_country(string line, int asn, string name, string? cc)
    {
        var r = AsnDatabase.ParseAsName(line)!.Value;
        Assert.Equal(asn, r.Asn);
        Assert.Equal(name, r.Name);
        Assert.Equal(cc, r.Country);
    }

    [Fact]
    public void Path_groups_hops_by_network_and_skips_silent_ones()
    {
        var db = AsnDatabase.Build(Ip2Asn, AsNames, Delegated);
        (int, string?, AsnHit?) Hop(int ttl, string? ip) => (ttl, ip, ip is null ? null : db.Lookup(IPAddress.Parse(ip)));
        var segments = AsnPath.Summarize([
            Hop(1, "192.168.1.1"), Hop(2, "100.64.12.1"), Hop(3, "93.63.100.141"), Hop(4, null), Hop(5, "93.32.0.9"),
            Hop(6, "8.8.4.4"), Hop(7, "1.0.0.1"),
        ]);
        Assert.Equal(4, segments.Count);
        Assert.True(segments[0].Private);
        Assert.Equal((1, 2), (segments[0].FirstTtl, segments[0].LastTtl));
        Assert.Equal(3269, segments[1].Asn);
        Assert.Equal((3, 5), (segments[1].FirstTtl, segments[1].LastTtl));
        Assert.Equal("AS3269 ASN-IBSNAZ · IT", segments[1].Label);
        Assert.Equal("rete sconosciuta", segments[2].Label);
        Assert.Equal(13335, segments[3].Asn);
        Assert.Equal(2, AsnPath.Networks(segments));
    }
}

public class ListFreshnessTests
{
    [Fact]
    public void Stale_after_seven_days_or_never_downloaded()
    {
        var now = new DateTimeOffset(2026, 12, 12, 14, 0, 0, TimeSpan.FromHours(1));
        Assert.True(ListFreshness.IsStale(null, now));
        Assert.False(ListFreshness.IsStale(now.AddDays(-6), now));
        Assert.True(ListFreshness.IsStale(now.AddDays(-8), now));
        Assert.Equal("mai", ListFreshness.Age(null, now));
        Assert.Equal("oggi", ListFreshness.Age(now.AddHours(-1), now));
        Assert.Equal("9 giorni fa", ListFreshness.Age(now.AddDays(-9), now));
    }

    [Fact]
    public void Blacklist_sources_have_no_automatic_interval() =>
        Assert.DoesNotContain(typeof(BlacklistSource).GetProperties(), p => p.PropertyType == typeof(TimeSpan));
}

public class RirQueryTargetTests
{
    [Theory]
    [InlineData("AS13335", RirQueryKind.Asn, "AS13335")]
    [InlineData(" as3269 ", RirQueryKind.Asn, "AS3269")]
    [InlineData("13335", RirQueryKind.Asn, "AS13335")]
    [InlineData("8.8.8.8", RirQueryKind.Ip, "8.8.8.8")]
    [InlineData("2a00:1450::1", RirQueryKind.Ip, "2a00:1450::1")]
    [InlineData("1.1.1.7/24", RirQueryKind.Prefix, "1.1.1.0/24")]
    [InlineData("2a00:1450::/32", RirQueryKind.Prefix, "2a00:1450::/32")]
    public void Parse_recognises_ip_prefix_and_asn(string text, RirQueryKind kind, string resource)
    {
        var t = RirQueryTarget.Parse(text, out var error);
        Assert.Null(error);
        Assert.Equal(kind, t!.Kind);
        Assert.Equal(resource, t.Resource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.10")]     // di casa: non esce dal PC
    [InlineData("10.0.0.0/8")]
    [InlineData("100.64.1.1")]       // CGNAT
    [InlineData("AS64512")]          // ASN privato
    [InlineData("AS0")]
    [InlineData("8.8.8.8/4")]
    [InlineData("example.com")]
    [InlineData("1.2.3")]
    public void Parse_rejects_private_or_invalid(string text)
    {
        Assert.Null(RirQueryTarget.Parse(text, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class RirParsersTests
{
    [Fact]
    public void Reads_ripe_stat_answers()
    {
        var (prefix, asns) = RirParsers.NetworkInfo("""{"data":{"asns":["13335"],"prefix":"1.1.1.0/24"},"status":"ok"}""");
        Assert.Equal("1.1.1.0/24", prefix);
        Assert.Equal([13335], asns);

        var (announced, origins, block) = RirParsers.PrefixOverview(
            """{"data":{"announced":true,"asns":[{"asn":13335,"holder":"CLOUDFLARENET - Cloudflare, Inc."}],"block":{"resource":"1.0.0.0/8","desc":"APNIC (Asia Pacific)","name":"IANA"}}}""");
        Assert.True(announced);
        Assert.Equal((13335, "Cloudflare, Inc."), origins.Single());
        Assert.Equal("APNIC (Asia Pacific)", block);

        Assert.Equal("RIPE NCC", RirParsers.Rir("""{"data":{"rirs":[{"rir":"RIPE NCC","first_time":"2020-01-01T00:00:00"}]}}"""));
        Assert.Equal("AU", RirParsers.Country("""{"data":{"located_resources":[{"resource":"1.1.1.0/24","location":"au"}]}}"""));

        var (status, roas) = RirParsers.Rpki("""{"data":{"status":"valid","validating_roas":[{"origin":"13335","prefix":"1.1.1.0/24","max_length":24,"validity":"valid"}]}}""");
        Assert.Equal("valid", status);
        Assert.Equal(new RirRoa(13335, "1.1.1.0/24", 24, "valid"), roas.Single());
        Assert.Equal("valido", RirResult.RpkiText(status!));

        var (v4, v6, prefixes) = RirParsers.AnnouncedPrefixes("""
            {"data":{"prefixes":[
              {"prefix":"2606:4700::/32","timelines":[{"starttime":"2026-11-28T00:00:00","endtime":"2026-12-12T00:00:00"}]},
              {"prefix":"1.1.1.0/24","timelines":[{"starttime":"2026-11-28T00:00:00","endtime":"2026-12-12T00:00:00"}]}]}}
            """);
        Assert.Equal((1, 1), (v4, v6));
        Assert.Equal("1.1.1.0/24", prefixes[0].Prefix); // IPv4 prima

        var (left, right, neighbours) = RirParsers.Neighbours(
            """{"data":{"neighbour_counts":{"left":312,"right":41},"neighbours":[{"asn":6762,"type":"left","power":50},{"asn":174,"type":"left","power":90}]}}""");
        Assert.Equal((312, 41), (left, right));
        Assert.Equal(174, neighbours[0].Asn); // il più visto per primo
    }

    [Fact]
    public void Routing_history_merges_close_periods_per_origin()
    {
        var history = RirParsers.RoutingHistory("""
            {"data":{"by_origin":[
              {"origin":"13335","prefixes":[{"prefix":"1.1.1.0/24","timelines":[
                 {"starttime":"2018-03-29T00:00:00","endtime":"2024-06-27T10:00:00"},
                 {"starttime":"2024-06-27T20:00:00","endtime":"2026-12-12T00:00:00"}]}]},
              {"origin":"267613","prefixes":[{"prefix":"1.1.1.1/32","timelines":[
                 {"starttime":"2024-06-27T18:00:00","endtime":"2024-06-28T01:00:00"}]}]}]}}
            """);
        Assert.Equal(2, history.Count);
        var cf = history.Single(h => h.Origin == 13335);
        Assert.Equal(2018, cf.Start.Year);
        Assert.Equal(2026, cf.End.Year);
    }

    [Fact]
    public void Reads_rdap_with_nested_abuse_contact()
    {
        var reg = RirParsers.Rdap("""
            {"handle":"1.1.1.0 - 1.1.1.255","name":"APNIC-LABS","startAddress":"1.1.1.0","endAddress":"1.1.1.255","country":"au",
             "status":["active"],"port43":"whois.apnic.net",
             "events":[{"eventAction":"registration","eventDate":"2011-08-10T23:12:35Z"},{"eventAction":"last changed","eventDate":"2023-04-26T22:57:58Z"}],
             "entities":[{"roles":["registrant"],"vcardArray":["vcard",[["version",{},"text","4.0"],["fn",{},"text","APNIC Research and Development"]]],
                          "entities":[{"roles":["abuse"],"vcardArray":["vcard",[["fn",{},"text","IRT"],["email",{},"text","helpdesk@apnic.net"]]]}]}]}
            """);
        Assert.Equal("APNIC-LABS", reg.Name);
        Assert.Equal("1.1.1.0 – 1.1.1.255", reg.Range);
        Assert.Equal("AU", reg.Country);
        Assert.Equal("APNIC Research and Development", reg.Registrant);
        Assert.Equal("helpdesk@apnic.net", reg.AbuseEmail);
        Assert.Equal(2023, reg.LastChanged!.Value.Year);
    }

    [Fact]
    public void Missing_data_does_not_throw()
    {
        var (prefix, asns) = RirParsers.NetworkInfo("""{"status":"error"}""");
        Assert.Null(prefix);
        Assert.Empty(asns);
        Assert.Empty(RirParsers.RoutingHistory("""{"data":{}}"""));
        Assert.Null(RirParsers.Rdap("{}").Name);
    }

    [Fact]
    public void Summary_for_the_registry()
    {
        var r = new RirResult { Query = "1.1.1.1", Kind = RirQueryKind.Ip, Asn = 13335, AsnHolder = "Cloudflare, Inc.", Prefix = "1.1.1.0/24", Rir = "APNIC", Country = "AU", RpkiStatus = "valid" };
        Assert.Equal("AS13335 Cloudflare, Inc. · 1.1.1.0/24 · APNIC AU · RPKI valido", r.Summary);
        Assert.Equal("nessun dato trovato", new RirResult().Summary);
    }

    [Fact]
    public void Rir_entry_survives_the_registry_file()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netops-rir-{Guid.NewGuid():N}.json");
        try
        {
            var log = new NetOpsLog(new NetOpsData());
            log.Add(new NetOpsEntry
            {
                Time = DateTimeOffset.Now, Tool = NetTool.Rir, Target = "AS13335", Summary = "AS13335 Cloudflare",
                Rir = new RirResult { Query = "AS13335", Kind = RirQueryKind.Asn, Asn = 13335, Neighbours = [new RirNeighbour(174, "left", 90, "Cogent")] },
                HopDetails = [new NetOpsHop(1, "1.1.1.1", null, 12, 0, true, "AS13335 Cloudflare · US")],
            });
            log.Save(path);
            var back = NetOpsLog.Load(path).Entries.Single();
            Assert.Equal(NetTool.Rir, back.Tool);
            Assert.Equal("RiR Query", NetOpsLog.ToolName(back.Tool));
            Assert.Equal(174, back.Rir!.Neighbours.Single().Asn);
            Assert.Equal("AS13335 Cloudflare · US", back.HopDetails!.Single().Network);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void I_prefissi_annunciati_escono_in_ordine_di_indirizzo_e_non_di_testo()
    {
        static string P(string prefix) => "{\"prefix\":\"" + prefix + "\",\"timelines\":[]}";
        string[] mixed = ["2a01:8640::/32", "192.106.32.0/19", "2.156.128.0/18", "192.92.126.0/24", "2001:b00::/29", "192.106.0.0/16", "2.156.0.0/18", "31.191.0.0/16", "192.106.0.0/17", "192.104.23.0/24"];
        var (v4, v6, prefixes) = RirParsers.AnnouncedPrefixes("{\"data\":{\"prefixes\":[" + string.Join(",", mixed.Select(P)) + "]}}");
        Assert.Equal((8, 2), (v4, v6));
        Assert.Equal(
            ["2.156.0.0/18", "2.156.128.0/18", "31.191.0.0/16", "192.92.126.0/24", "192.104.23.0/24", "192.106.0.0/16", "192.106.0.0/17", "192.106.32.0/19", "2001:b00::/29", "2a01:8640::/32"],
            prefixes.Select(p => p.Prefix));
    }

    [Fact]
    public void La_chiave_d_ordine_mette_gli_indirizzi_per_numero_e_i_nomi_in_fondo()
    {
        string[] mixed = ["esempio.com", "10.0.0.0/8", "9.0.0.0/8", "::1", "10.0.0.5", "192.168.1.10", "192.168.1.9", "10.1", "Alfa.example"];
        Assert.Equal(["9.0.0.0/8", "10.0.0.0/8", "10.0.0.5", "192.168.1.9", "192.168.1.10", "::1", "10.1", "Alfa.example", "esempio.com"],
            mixed.OrderBy(NetTarget.PrefixKey, StringComparer.Ordinal));
        Assert.Equal(NetTarget.PrefixKey(" 10.0.0.5 "), NetTarget.PrefixKey("10.0.0.5"));
        Assert.StartsWith("z", NetTarget.PrefixKey(null));
    }

    [Fact]
    public void Il_titolare_e_quello_della_registrazione_e_il_registro_solo_come_ripiego()
    {
        static RirResult Ip(RirRegistration? reg, string? block = "RIPE NCC (Status: ALLOCATED)") =>
            new() { Query = "192.0.2.10", Kind = RirQueryKind.Ip, Holder = block, Asn = 64500, AsnHolder = "EXAMPLE-NET", Registration = reg };

        Assert.Equal("Example Telecom S.p.A.", Ip(new RirRegistration { Name = "EXAMPLE-BLOCK", Registrant = "Example Telecom S.p.A." }).HolderShown());
        // Senza un titolare leggibile: il nome della registrazione, non il registro.
        Assert.Equal("EXAMPLE-BLOCK", Ip(new RirRegistration { Name = "EXAMPLE-BLOCK" }).HolderShown());
        Assert.Equal("EXAMPLE-BLOCK", Ip(new RirRegistration { Name = "EXAMPLE-BLOCK", Registrant = "  " }).HolderShown());
        Assert.Equal("EXAMPLE-BLOCK", Ip(new RirRegistration { Name = "EXAMPLE-BLOCK", Registrant = "REDACTED FOR PRIVACY" }).HolderShown());
        Assert.Equal("EXAMPLE-BLOCK", Ip(new RirRegistration { Name = "EXAMPLE-BLOCK", Handle = "ORG-EX1-TEST", Registrant = "ORG-EX1-TEST" }).HolderShown());
        // Nessuna registrazione: il registro, senza lo stato fra parentesi.
        Assert.Equal("RIPE NCC", Ip(null).HolderShown());
        Assert.Equal("RIPE NCC", Ip(new RirRegistration { Name = "---" }).HolderShown());
        Assert.Equal("EXAMPLE-NET", Ip(null, block: null).HolderShown());
        Assert.Null(new RirResult { Kind = RirQueryKind.Ip }.HolderShown());

        // Per un ASN: titolare della registrazione, poi il nome della rete.
        var asn = new RirResult { Query = "AS64500", Kind = RirQueryKind.Asn, Asn = 64500, AsnHolder = "EXAMPLE-NET", Registration = new RirRegistration { Name = "EXAMPLE-AS" } };
        Assert.Equal("EXAMPLE-NET", asn.HolderShown());
        asn.Registration.Registrant = "Example Telecom S.p.A.";
        Assert.Equal("Example Telecom S.p.A.", asn.HolderShown());
    }
}
