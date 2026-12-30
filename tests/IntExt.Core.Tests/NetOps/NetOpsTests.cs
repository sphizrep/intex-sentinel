using System.Net;
using IntExt.Core.NetOps;

namespace IntExt.Core.Tests.NetOps;

public class NetTargetTests
{
    [Theory]
    [InlineData("192.168.1.1", "192.168.1.1", true)]
    [InlineData(" 8.8.8.8 ", "8.8.8.8", true)]
    [InlineData("http://192.168.1.1/login", "192.168.1.1", true)]
    [InlineData("[fe80::1]", "fe80::1", true)]
    [InlineData("Example.COM.", "example.com", false)]
    [InlineData("router.lan", "router.lan", false)]
    public void Parse_accepts_addresses_and_names(string text, string expected, bool isAddress)
    {
        var t = NetTarget.Parse(text, out var error);
        Assert.Null(error);
        Assert.NotNull(t);
        Assert.Equal(expected, t!.Text);
        Assert.Equal(isAddress, t.IsAddress);
    }

    [Theory]
    [InlineData(0.4, "0,4 ms")]
    [InlineData(8.0, "8,0 ms")]
    [InlineData(17.0, "17,0 ms")]
    [InlineData(104.26, "104,3 ms")]
    public void MsColumn_always_shows_one_decimal(double ms, string expected) => Assert.Equal(expected, NetTarget.MsColumn(ms));

    [Fact]
    public void MsColumn_without_a_value_is_a_dash() => Assert.Equal("—", NetTarget.MsColumn(null));

    [Theory]
    [InlineData("")]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("bad name!")]
    [InlineData("-bad.com")]
    [InlineData("1.2.3")]
    [InlineData("999.1.1.1")]
    public void Parse_rejects_invalid(string text)
    {
        Assert.Null(NetTarget.Parse(text, out var error));
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("127.0.0.1", TargetScope.Loopback)]
    [InlineData("192.168.1.10", TargetScope.Local)]
    [InlineData("10.0.0.1", TargetScope.Local)]
    [InlineData("100.70.1.2", TargetScope.Carrier)]
    [InlineData("8.8.8.8", TargetScope.Public)]
    [InlineData("224.0.0.1", TargetScope.Reserved)]
    [InlineData("fe80::1", TargetScope.Local)]
    [InlineData("fd00::5", TargetScope.Local)]
    [InlineData("2001:4860:4860::8888", TargetScope.Public)]
    public void Scope_of_address(string ip, TargetScope scope) => Assert.Equal(scope, NetTarget.ScopeOf(IPAddress.Parse(ip)));
}

public class PingStatsTests
{
    [Fact]
    public void Stats_count_loss_and_jitter()
    {
        var s = PingStats.Of([10, null, 14, 12]);
        Assert.Equal(4, s.Sent);
        Assert.Equal(3, s.Received);
        Assert.Equal(25, s.LossPercent);
        Assert.Equal(10, s.Min);
        Assert.Equal(14, s.Max);
        Assert.Equal(12, s.Avg);
        Assert.Equal(3, s.Jitter); // |14-10| e |12-14| → media 3
        Assert.Equal(12, s.Last);
    }

    [Fact]
    public void Empty_and_all_lost()
    {
        Assert.Equal(0, PingStats.Of([]).Sent);
        var lost = PingStats.Of([null, null]);
        Assert.Equal(100, lost.LossPercent);
        Assert.Null(lost.Avg);
        Assert.Contains("nessuna risposta", lost.Verdict(TargetScope.Public));
    }

    [Fact]
    public void Verdict_depends_on_scope()
    {
        var s = PingStats.Of([20, 20, 20]);
        Assert.StartsWith("ottimo", s.Verdict(TargetScope.Public));
        Assert.StartsWith("buono", s.Verdict(TargetScope.Local));
    }
}

public class RouteVerdictTests
{
    private static HopStats Hop(int ttl, string? address, params double?[] replies)
    {
        var h = new HopStats(ttl);
        foreach (var r in replies) h.Add(r is null ? null : address, r, false);
        return h;
    }

    [Fact]
    public void Loss_only_on_middle_hop_is_ignored()
    {
        var hops = new List<HopStats> { Hop(1, "192.168.1.1", 1, 1, 1, 1), Hop(2, "100.64.0.1", null, null, 5, 5), Hop(3, "8.8.8.8", 9, 9, 9, 9) };
        Assert.Null(RouteVerdict.LossStart(hops));
    }

    [Fact]
    public void Loss_that_continues_to_the_end_is_located()
    {
        var hops = new List<HopStats> { Hop(1, "192.168.1.1", 1, 1, 1, 1), Hop(2, "100.64.0.1", null, 5, 5, null), Hop(3, "8.8.8.8", 9, null, 9, null) };
        Assert.Equal(2, RouteVerdict.LossStart(hops));
        Assert.Contains("operatore", RouteVerdict.Explain(hops, a => NetTarget.ScopeOf(IPAddress.Parse(a))));
    }

    [Fact]
    public void Loss_in_home_network()
    {
        var hops = new List<HopStats> { Hop(1, "192.168.1.1", 1, null, 1, null), Hop(2, "8.8.8.8", 9, null, 9, null) };
        Assert.Equal(1, RouteVerdict.LossStart(hops));
        Assert.Contains("rete di casa", RouteVerdict.Explain(hops, a => NetTarget.ScopeOf(IPAddress.Parse(a))));
    }

    [Fact]
    public void Loss_level_is_low_under_half_and_high_from_half()
    {
        var hops = new List<HopStats>
        {
            Hop(1, "192.168.1.1", 1, 1, 1, 1), Hop(2, "100.64.0.1", null, 5, 5), Hop(3, "100.64.0.2", null, 5, 5, null),
            Hop(4, "100.64.0.3", null, null, 5), Hop(5, "8.8.8.8", 9, null, 9),
        };
        Assert.Equal(HopLossLevel.None, RouteVerdict.LossLevel(hops, 0));
        Assert.Equal(HopLossLevel.Low, RouteVerdict.LossLevel(hops, 1));
        Assert.Equal(HopLossLevel.High, RouteVerdict.LossLevel(hops, 2));
        Assert.Equal(HopLossLevel.High, RouteVerdict.LossLevel(hops, 3));
        Assert.Equal(HopLossLevel.Low, RouteVerdict.LossLevel(hops, 4));
    }

    [Fact]
    public void Silent_middle_hop_has_no_loss_level()
    {
        var hops = new List<HopStats> { Hop(1, "192.168.1.1", 1, 1, 1), Hop(2, null, null, null, null), Hop(3, "8.8.8.8", 9, 9, 9) };
        Assert.Equal(HopLossLevel.None, RouteVerdict.LossLevel(hops, 1));
    }

    [Fact]
    public void Silent_end_of_route_is_high_loss()
    {
        var hops = new List<HopStats> { Hop(1, "192.168.1.1", 1, 1, 1), Hop(2, null, null, null, null), Hop(3, null, null, null, null) };
        Assert.Equal(HopLossLevel.High, RouteVerdict.LossLevel(hops, 1));
        Assert.Equal(HopLossLevel.High, RouteVerdict.LossLevel(hops, 2));
    }

    [Fact]
    public void Hop_remembers_all_addresses()
    {
        var h = new HopStats(3);
        h.Add("1.1.1.1", 5, false);
        h.Add(null, null, false);
        h.Add("1.0.0.1", 6, true);
        Assert.Equal(["1.1.1.1", "1.0.0.1"], h.Addresses);
        Assert.Equal("1.0.0.1", h.Address);
        Assert.True(h.IsDestination);
        Assert.Equal(1, h.Stats.Lost);
    }
}

public class PortCatalogTests
{
    [Fact]
    public void Quick_is_about_a_hundred_and_full_about_a_thousand()
    {
        Assert.InRange(PortCatalog.Quick.Count, 90, 140);
        Assert.InRange(PortCatalog.Full.Count, 1000, 1200);
        Assert.Equal(PortCatalog.Full.Count, PortCatalog.Full.Distinct().Count());
        Assert.All(PortCatalog.Quick, p => Assert.Contains(p, PortCatalog.Full));
        Assert.All(PortCatalog.Full, p => Assert.InRange(p, 1, 65535));
    }

    [Fact]
    public void Describe_known_and_unknown()
    {
        Assert.Equal("Desktop remoto", PortCatalog.Describe(3389).Service);
        Assert.Equal("sconosciuto", PortCatalog.Describe(1023).Service);
    }
}

public class WakeOnLanTests
{
    [Fact]
    public void Magic_packet_has_header_and_16_copies()
    {
        var p = WakeOnLan.MagicPacket("aa-bb-cc-dd-ee-ff")!;
        Assert.Equal(102, p.Length);
        Assert.All(p.Take(6), b => Assert.Equal(0xFF, b));
        for (var i = 0; i < 16; i++) Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF }, p.Skip(6 + i * 6).Take(6));
    }

    [Fact]
    public void Invalid_mac_gives_null() => Assert.Null(WakeOnLan.MagicPacket("not a mac"));
}

public class UpnpGatewayTests
{
    private const string Description = """
        <?xml version="1.0"?>
        <root xmlns="urn:schemas-upnp-org:device-1-0">
          <device>
            <deviceType>urn:schemas-upnp-org:device:InternetGatewayDevice:1</deviceType>
            <friendlyName>Router di casa</friendlyName>
            <manufacturer>TP-Link</manufacturer>
            <modelName>Archer</modelName>
            <deviceList><device><deviceType>urn:schemas-upnp-org:device:WANDevice:1</deviceType>
              <serviceList><service>
                <serviceType>urn:schemas-upnp-org:service:WANCommonInterfaceConfig:1</serviceType>
                <controlURL>/upnp/control/WANCommonIFC1</controlURL>
              </service></serviceList>
              <deviceList><device><deviceType>urn:schemas-upnp-org:device:WANConnectionDevice:1</deviceType>
                <serviceList><service>
                  <serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType>
                  <controlURL>/upnp/control/WANIPConn1</controlURL>
                </service>
                <service>
                  <serviceType>urn:schemas-upnp-org:service:Evil:1</serviceType>
                  <controlURL>http://203.0.113.5/steal</controlURL>
                </service></serviceList>
              </device></deviceList>
            </device></deviceList>
          </device>
        </root>
        """;

    [Fact]
    public void Services_are_resolved_and_foreign_hosts_dropped()
    {
        var services = UpnpGateway.Services(Description, new Uri("http://192.168.1.1:1900/igd.xml"));
        Assert.Equal(2, services.Count);
        var conn = UpnpGateway.Connection(services)!;
        Assert.Equal("http://192.168.1.1:1900/upnp/control/WANIPConn1", conn.ControlUrl.ToString());
        Assert.EndsWith(":WANIPConnection:1", conn.ServiceType);
        Assert.NotNull(UpnpGateway.CommonInterface(services));
    }

    [Fact]
    public void Soap_body_only_for_read_only_actions()
    {
        var body = UpnpGateway.SoapBody("urn:schemas-upnp-org:service:WANIPConnection:1", "GetGenericPortMappingEntry", [("NewPortMappingIndex", "0")]);
        Assert.Contains("<u:GetGenericPortMappingEntry xmlns:u=\"urn:schemas-upnp-org:service:WANIPConnection:1\">", body);
        Assert.Contains("<NewPortMappingIndex>0</NewPortMappingIndex>", body);
        Assert.Throws<ArgumentException>(() => UpnpGateway.SoapBody("x", "DeletePortMapping"));
        Assert.Throws<ArgumentException>(() => UpnpGateway.SoapBody("x", "AddPortMapping"));
    }

    [Fact]
    public void Responses_are_read()
    {
        const string ok = """
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body>
            <u:GetExternalIPAddressResponse xmlns:u="urn:schemas-upnp-org:service:WANIPConnection:1">
            <NewExternalIPAddress>100.72.3.4</NewExternalIPAddress></u:GetExternalIPAddressResponse></s:Body></s:Envelope>
            """;
        var v = UpnpGateway.ParseResponse(ok)!;
        Assert.Equal(IPAddress.Parse("100.72.3.4"), UpnpGateway.ExternalAddress(v));

        const string fault = """
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><s:Fault><detail>
            <UPnPError xmlns="urn:schemas-upnp-org:control-1-0"><errorCode>713</errorCode></UPnPError></detail></s:Fault></s:Body></s:Envelope>
            """;
        Assert.Null(UpnpGateway.ParseResponse(fault));
        Assert.Equal(713, UpnpGateway.FaultCode(fault));
    }

    [Fact]
    public void Mapping_and_status_values()
    {
        var m = UpnpGateway.Mapping(new Dictionary<string, string>
        {
            ["NewProtocol"] = "tcp", ["NewExternalPort"] = "3074", ["NewInternalClient"] = "192.168.1.20",
            ["NewInternalPort"] = "3074", ["NewPortMappingDescription"] = "Xbox", ["NewEnabled"] = "1",
        })!;
        Assert.Equal(new PortMapping("TCP", 3074, "192.168.1.20", 3074, "Xbox", true), m);
        Assert.Null(UpnpGateway.Mapping(new Dictionary<string, string> { ["NewExternalPort"] = "0" }));
        var (status, up) = UpnpGateway.Status(new Dictionary<string, string> { ["NewConnectionStatus"] = "Connected", ["NewUptime"] = "3700" });
        Assert.Equal("Connected", status);
        Assert.Equal(TimeSpan.FromSeconds(3700), up);
    }

    [Fact]
    public void Dtd_is_refused() =>
        Assert.Empty(UpnpGateway.Services("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/x\">]><root>&e;</root>", new Uri("http://192.168.1.1/")));
}

public class NetOpsLogTests
{
    [Fact]
    public void Log_is_capped_newest_first_and_recent_deduplicated()
    {
        var log = new NetOpsLog(new NetOpsData());
        var start = DateTimeOffset.Now;
        for (var i = 0; i < NetOpsLog.MaxEntries + 10; i++)
            log.Add(new NetOpsEntry { Time = start.AddSeconds(i), Tool = NetTool.Ping, Target = "t" + (i % 20), AvgMs = i });
        Assert.Equal(NetOpsLog.MaxEntries, log.Entries.Count);
        Assert.Equal(NetOpsLog.MaxEntries + 9, log.Entries[0].AvgMs);
        Assert.Equal(NetOpsLog.MaxRecent, log.Data.Recent.Count);
        log.Remember("T9");
        Assert.Equal("T9", log.Data.Recent[0]);
        Assert.Single(log.Data.Recent, r => r.Equals("t9", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Ping_history_is_per_target_oldest_first()
    {
        var log = new NetOpsLog(new NetOpsData());
        var now = DateTimeOffset.Now;
        log.Add(new NetOpsEntry { Time = now, Tool = NetTool.Ping, Target = "8.8.8.8", AvgMs = 10 });
        log.Add(new NetOpsEntry { Time = now.AddMinutes(1), Tool = NetTool.Trace, Target = "8.8.8.8" });
        log.Add(new NetOpsEntry { Time = now.AddMinutes(2), Tool = NetTool.Ping, Target = "8.8.8.8", AvgMs = 20 });
        log.Add(new NetOpsEntry { Time = now.AddMinutes(3), Tool = NetTool.Ping, Target = "1.1.1.1", AvgMs = 5 });
        Assert.Equal([10.0, 20.0], log.PingHistory("8.8.8.8").Select(e => e.AvgMs!.Value));
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), "netops-" + Guid.NewGuid() + ".json");
        try
        {
            var log = new NetOpsLog(new NetOpsData());
            log.Add(new NetOpsEntry { Time = DateTimeOffset.Now, Tool = NetTool.Dns, Target = "example.com", Summary = "ok" });
            log.Remember("example.com");
            log.Save(path);
            var loaded = NetOpsLog.Load(path);
            Assert.Equal("example.com", loaded.Entries[0].Target);
            Assert.Equal(["example.com"], loaded.Data.Recent);
            File.WriteAllText(path, "{ not json");
            Assert.Empty(NetOpsLog.Load(path).Entries);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Entries_older_than_90_days_are_dropped()
    {
        var now = DateTimeOffset.Now;
        var log = new NetOpsLog(new NetOpsData());
        log.Add(new NetOpsEntry { Time = now.AddDays(-100), Tool = NetTool.Ping, Target = "a", AvgMs = 1 });
        log.Add(new NetOpsEntry { Time = now.AddDays(-89), Tool = NetTool.Ping, Target = "a", AvgMs = 2 });
        log.Add(new NetOpsEntry { Time = now, Tool = NetTool.Ping, Target = "a", AvgMs = 3 });
        Assert.Equal([3.0, 2.0], log.Entries.Select(e => e.AvgMs!.Value));
    }

    [Fact]
    public void Latency_history_mixes_ping_and_trace_and_lists_targets()
    {
        var now = DateTimeOffset.Now;
        var log = new NetOpsLog(new NetOpsData());
        log.Add(new NetOpsEntry { Time = now.AddDays(-40), Tool = NetTool.Ping, Target = "8.8.8.8", AvgMs = 30 });
        log.Add(new NetOpsEntry { Time = now.AddDays(-2), Tool = NetTool.Ping, Target = "8.8.8.8", AvgMs = 12, MinMs = 10, MaxMs = 20, LossPercent = 0 });
        log.Add(new NetOpsEntry { Time = now.AddDays(-1), Tool = NetTool.Trace, Target = "8.8.8.8", AvgMs = 14, Hops = 9,
            HopDetails = [new NetOpsHop(1, "192.168.1.1", null, 1, 0, false), new NetOpsHop(9, "8.8.8.8", "dns.google", 14, 0, true)] });
        log.Add(new NetOpsEntry { Time = now.AddDays(-1), Tool = NetTool.Trace, Target = "8.8.8.8", Summary = "destinazione muta" }); // senza latenza
        log.Add(new NetOpsEntry { Time = now, Tool = NetTool.Ports, Target = "192.168.1.5" });
        log.Add(new NetOpsEntry { Time = now, Tool = NetTool.Ping, Target = "1.1.1.1", AvgMs = 5 });

        Assert.Equal([12.0, 14.0], log.LatencyHistory("8.8.8.8", now.AddDays(-30)).Select(e => e.AvgMs!.Value));
        Assert.Equal(3, log.LatencyHistory("8.8.8.8", now.AddDays(-90)).Count);
        var targets = log.LatencyTargets(now.AddDays(-30));
        Assert.Equal(["8.8.8.8", "1.1.1.1"], targets.Select(t => t.Target));
        Assert.Equal(2, targets[0].Count);
    }

    [Fact]
    public void Hops_survive_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), "netops-" + Guid.NewGuid() + ".json");
        try
        {
            var log = new NetOpsLog(new NetOpsData());
            log.Add(new NetOpsEntry { Time = DateTimeOffset.Now, Tool = NetTool.Trace, Target = "x", AvgMs = 3, Hops = 1,
                HopDetails = [new NetOpsHop(1, "1.2.3.4", "a.b", 3, 0, true)] });
            log.Save(path);
            Assert.DoesNotContain("HasLatency", File.ReadAllText(path));
            var hop = NetOpsLog.Load(path).Entries[0].HopDetails![0];
            Assert.Equal(("1.2.3.4", "a.b", true), (hop.Address, hop.HostName, hop.Destination));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class PublicIpTraceTests
{
    [Fact]
    public void Reads_the_ip_line()
    {
        const string body = "fl=123\nh=1.1.1.1\nip=93.184.216.34\nts=1700000000.1\nvisit_scheme=https\nloc=IT\n";
        Assert.Equal("93.184.216.34", PublicIpTrace.ParseIp(body)!.ToString());
        Assert.Equal("2001:4860:4860::8888", PublicIpTrace.ParseIp("ip=2001:4860:4860::8888\n")!.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fl=1\nh=x\n")]                 // nessuna riga ip=
    [InlineData("ip=192.168.1.10\n")]           // privato: non può essere quello visto da Internet
    [InlineData("ip=100.64.0.1\n")]             // condiviso dell'operatore
    [InlineData("ip=127.0.0.1\n")]
    [InlineData("ip=<script>\n")]
    [InlineData("ip=1.2.3.4.5\n")]
    public void Rejects_anything_else(string? body) => Assert.Null(PublicIpTrace.ParseIp(body));

    [Fact]
    public void Rejects_oversized_answers() =>
        Assert.Null(PublicIpTrace.ParseIp("ip=93.184.216.34\n" + new string('x', PublicIpTrace.MaxBytes)));
}

public class InternetActivityTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Line_is_active_while_bytes_from_internet_grow()
    {
        var a = new InternetActivity();
        Assert.Null(a.Active(T0));
        a.Observe(T0, [("c1", "93.184.216.34", 1000), ("lan", "192.168.1.5", 500)]);
        Assert.False(a.Active(T0)); // prima fotografia: non si sa da quando ci sono quei byte
        a.Observe(T0.AddSeconds(2), [("c1", "93.184.216.34", 1500)]);
        Assert.True(a.Active(T0.AddSeconds(2)));
        Assert.Equal(T0.AddSeconds(2), a.Since);
        a.Observe(T0.AddMinutes(2), [("c1", "93.184.216.34", 1600)]); // pausa breve: stesso periodo
        Assert.Equal(T0.AddSeconds(2), a.Since);
        Assert.False(a.Active(T0.AddMinutes(10)));
        a.Observe(T0.AddMinutes(10), [("c2", "8.8.8.8", 10)]); // connessione nuova con byte: nuovo periodo
        Assert.Equal(T0.AddMinutes(10), a.Since);
    }

    [Fact]
    public void Home_network_traffic_does_not_count()
    {
        var a = new InternetActivity();
        a.Observe(T0, [("lan", "192.168.1.5", 1)]);
        a.Observe(T0.AddSeconds(2), [("lan", "192.168.1.5", 999_999), ("cgnat", "100.64.1.1", 50)]);
        Assert.False(a.Active(T0.AddSeconds(2)));
        Assert.Null(a.LastSeen);
    }
}

public class PublicIpArchiveTests
{
    [Fact]
    public void AddPublicIp_ReturnsPrevious_PrunesAfter90Days_AndSurvivesSave()
    {
        var log = new IntExt.Core.NetOps.NetOpsLog(new IntExt.Core.NetOps.NetOpsData());
        var now = DateTimeOffset.Now;
        Assert.Null(log.AddPublicIp(new(now.AddDays(-100), "203.0.113.1")));
        var previous = log.AddPublicIp(new(now.AddDays(-1), "203.0.113.2", "Casa"));
        Assert.Equal("203.0.113.1", previous!.Ip); // confrontata, poi tolta: ha più di 90 giorni
        Assert.Equal("203.0.113.2", log.AddPublicIp(new(now, "198.51.100.7"))!.Ip);
        Assert.Equal(["198.51.100.7", "203.0.113.2"], log.PublicIps.Select(r => r.Ip));
        var path = Path.Combine(Path.GetTempPath(), $"netops-{Guid.NewGuid():N}.json");
        try
        {
            log.Save(path);
            var loaded = IntExt.Core.NetOps.NetOpsLog.Load(path);
            Assert.Equal(2, loaded.PublicIps.Count);
            Assert.Equal("Casa", loaded.PublicIps[1].Network);
            Assert.Equal("IP pubblico", IntExt.Core.NetOps.NetOpsLog.ToolName(IntExt.Core.NetOps.NetTool.PublicIp));
        }
        finally { File.Delete(path); }
    }
}
