using System.Net;
using IntExt.Core.Connections;
using IntExt.Core.Traffic;

namespace IntExt.Core.Tests.Traffic;

public class TrafficCountersTests
{
    private static IPEndPoint Ep(string s) => IPEndPoint.Parse(s);

    [Fact]
    public void Sums_sent_and_received_per_connection()
    {
        var t = new TrafficCounters();
        t.Add(TransportProtocol.Tcp, 100, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 500, sent: true);
        t.Add(TransportProtocol.Tcp, 100, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 1500, sent: false);
        t.Add(TransportProtocol.Tcp, 100, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 100, sent: true);
        t.Add(TransportProtocol.Tcp, 200, Ep("192.168.1.10:50001"), Ep("45.9.20.7:443"), 999, sent: true);

        var conn = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), TcpState.Established, 100);
        Assert.Equal((600L, 1500L), t.Lookup(conn));
    }

    [Fact]
    public void Kernel_events_on_the_same_connection_belong_to_its_program()
    {
        var t = new TrafficCounters();
        t.Add(TransportProtocol.Tcp, 100, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 200, sent: true);
        // Ricezione elaborata dal kernel fuori dal programma: PID 0 sulla stessa connessione.
        t.Add(TransportProtocol.Tcp, 0, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 5000, sent: false);
        t.Add(TransportProtocol.Tcp, 0, Ep("192.168.1.10:50001"), Ep("45.9.20.7:443"), 999, sent: false); // altra connessione

        var conn = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), TcpState.Established, 100);
        Assert.Equal((200L, 5000L), t.Lookup(conn));
    }

    [Fact]
    public void Matches_even_with_wrong_pid_or_network_order_ports()
    {
        var t = new TrafficCounters();
        // PID 4 (System) al posto del programma, come capita per alcuni eventi di ricezione.
        t.Add(TransportProtocol.Tcp, 4, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), 700, sent: false);
        // Porte in ordine di rete: 50000 = 0xC350 → 0x50C3 = 20675, 443 = 0x01BB → 0xBB01 = 47873.
        t.Add(TransportProtocol.Tcp, 100, Ep("192.168.1.10:20675"), Ep("45.9.20.7:47873"), 300, sent: true);

        var conn = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:50000"), Ep("45.9.20.7:443"), TcpState.Established, 100);
        Assert.Equal((300L, 700L), t.Lookup(conn));
        Assert.Equal(2, t.EventCount);
    }

    [Fact]
    public void Unknown_connection_returns_minus_one()
    {
        var conn = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:1"), Ep("1.1.1.1:443"), TcpState.Established, 1);
        Assert.Equal((-1L, -1L), new TrafficCounters().Lookup(conn));
    }

    [Fact]
    public void Ipv4_mapped_addresses_match_plain_ipv4()
    {
        var t = new TrafficCounters();
        t.Add(TransportProtocol.Tcp, 1, Ep("[::ffff:192.168.1.10]:5000"), Ep("[::ffff:8.8.8.8]:443"), 10, sent: true);
        var conn = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:5000"), Ep("8.8.8.8:443"), TcpState.Established, 1);
        Assert.Equal((10L, 0L), t.Lookup(conn));
    }

    [Fact]
    public void Udp_flows_expire_and_prune()
    {
        var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
        var t = new TrafficCounters(() => now);
        t.Add(TransportProtocol.Udp, 7, Ep("192.168.1.10:5353"), Ep("8.8.8.8:53"), 60, sent: true);

        var flow = Assert.Single(t.RecentUdpFlows(TimeSpan.FromMinutes(1)));
        Assert.Equal(Ep("8.8.8.8:53"), flow.Remote);
        Assert.Equal(7, flow.ProcessId);

        now = now.AddMinutes(2);
        Assert.Empty(t.RecentUdpFlows(TimeSpan.FromMinutes(1)));
        t.Prune(TimeSpan.FromMinutes(1));
        Assert.Equal(0, t.Count);
    }

    [Fact]
    public void Connect_event_without_data_names_the_program_of_a_closed_connection()
    {
        // Test-NetConnection: connessione aperta e chiusa senza dati, vista dalla tabella solo in TIME_WAIT con PID 0.
        var t = new TrafficCounters();
        t.Touch(TransportProtocol.Tcp, 4321, Ep("192.168.1.10:50123"), Ep("45.9.20.7:443"));
        t.Touch(TransportProtocol.Tcp, 0, Ep("192.168.1.10:50124"), Ep("45.9.20.7:443")); // PID di sistema: ignorato
        var owners = t.Owners();
        Assert.Equal(4321, owners[(TransportProtocol.Tcp, 50123, IPAddress.Parse("45.9.20.7"), 443)]);
        Assert.False(owners.ContainsKey((TransportProtocol.Tcp, 50124, IPAddress.Parse("45.9.20.7"), 443)));
        var closed = new ConnectionInfo(TransportProtocol.Tcp, Ep("192.168.1.10:50123"), Ep("45.9.20.7:443"), TcpState.TimeWait, 4321);
        Assert.Equal((0L, 0L), t.Lookup(closed)); // nessun byte inventato
        Assert.Equal(0, t.EventCount);
    }

    [Fact]
    public void Ignores_empty_events()
    {
        var t = new TrafficCounters();
        t.Add(TransportProtocol.Tcp, 1, Ep("1.2.3.4:1"), Ep("5.6.7.8:2"), 0, sent: true);
        Assert.Equal(0, t.Count);
    }
}

public class HostNameCacheTests
{
    [Fact]
    public void Parses_addresses_and_skips_cname_entries()
    {
        var ips = HostNameCache.ParseAddresses("type:  5 edge.example.net;::ffff:93.184.216.34;2606:2800::1;").ToList();
        Assert.Equal([IPAddress.Parse("93.184.216.34"), IPAddress.Parse("2606:2800::1")], ips);
    }

    [Fact]
    public void Lookup_returns_last_queried_name()
    {
        var c = new HostNameCache();
        c.Record("www.Example.com.", "::ffff:93.184.216.34;");
        Assert.Equal("www.example.com", c.Lookup(IPAddress.Parse("93.184.216.34")));
        Assert.Equal("www.example.com", c.Lookup(IPAddress.Parse("::ffff:93.184.216.34")));
        c.Record("cdn.example.org", "93.184.216.34");
        Assert.Equal("cdn.example.org", c.Lookup(IPAddress.Parse("93.184.216.34")));
        Assert.Null(c.Lookup(IPAddress.Parse("1.1.1.1")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("type:  5 only.cname.net;")]
    [InlineData("garbage;1.2.3;")]
    public void No_addresses(string? results) => Assert.Empty(HostNameCache.ParseAddresses(results));

    [Fact]
    public void Clears_when_full()
    {
        var c = new HostNameCache(capacity: 2);
        c.Record("a", "1.1.1.1;2.2.2.2");
        c.Record("b", "3.3.3.3");
        Assert.Equal(1, c.Count);
        Assert.Equal("b", c.Lookup(IPAddress.Parse("3.3.3.3")));
    }
}
