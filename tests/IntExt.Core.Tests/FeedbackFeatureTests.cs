using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Connections;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;

namespace IntExt.Core.Tests;

public class IpRangeFormatTests
{
    [Theory]
    [InlineData("1.10.16.0/20", "1.10.16.0/20")]
    [InlineData("1.10.16.5/20", "1.10.16.0/20")]
    [InlineData("8.8.8.8", "8.8.8.8")]
    [InlineData("2001:db8::/32", "2001:db8::/32")]
    [InlineData("0.0.0.0/0", "0.0.0.0/0")]
    public void ToString_gives_cidr(string input, string expected) =>
        Assert.Equal(expected, IpRange.Parse(input).ToString());

    [Fact]
    public void ToString_gives_range_when_not_a_prefix()
    {
        var r = new IpRange(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("10.0.0.5"));
        Assert.Equal("10.0.0.1 – 10.0.0.5", r.ToString());
    }

    [Fact]
    public void Contains_checks_bounds_and_family()
    {
        var r = IpRange.Parse("1.10.16.0/20");
        Assert.True(r.Contains(IPAddress.Parse("1.10.16.1")));
        Assert.True(r.Contains(IPAddress.Parse("1.10.31.255")));
        Assert.False(r.Contains(IPAddress.Parse("1.10.32.0")));
        Assert.False(r.Contains(IPAddress.Parse("::1")));
    }
}

public class BlacklistBrowseTests
{
    private static BlacklistMatcher Matcher()
    {
        var m = new BlacklistMatcher();
        m.SetList("a", "Lista A", new IpRangeSet([IpRange.Parse("1.10.16.0/20"), IpRange.Parse("203.0.113.7")]));
        m.SetList("b", "Lista B", new IpRangeSet([IpRange.Parse("1.10.0.0/16")]));
        return m;
    }

    [Fact]
    public void Ip_query_returns_ranges_containing_it()
    {
        var r = Matcher().Browse("1.10.16.1", 100);
        Assert.Equal(2, r.Total);
        Assert.Contains(r.Entries, e => e.Range == "1.10.16.0/20" && e.ListName == "Lista A");
        Assert.Contains(r.Entries, e => e.Range == "1.10.0.0/16" && e.ListName == "Lista B");
    }

    [Fact]
    public void Text_query_filters_and_limit_caps()
    {
        var m = Matcher();
        Assert.Equal(3, m.Browse("", 100).Total);
        var limited = m.Browse(null, 1);
        Assert.Single(limited.Entries);
        Assert.Equal(3, limited.Total);
        Assert.Single(m.Browse("203.0", 100).Entries);
        Assert.Equal(2, m.Browse("lista a", 100).Total);
    }
}

public class ManualBlacklistTests
{
    [Fact]
    public void Add_validates_and_normalizes()
    {
        var m = new ManualBlacklist();
        Assert.Null(m.Add("45.33.32.9/24", "test", DateTimeOffset.Now));
        Assert.Equal("45.33.32.0/24", m.Entries.Single().Range);
        Assert.NotNull(m.Add("45.33.32.0/24", null, DateTimeOffset.Now)); // doppione
        Assert.NotNull(m.Add("192.168.1.1", null, DateTimeOffset.Now)); // privato
        Assert.NotNull(m.Add("pippo", null, DateTimeOffset.Now));
        Assert.True(m.ToSet().Contains(IPAddress.Parse("45.33.32.200")));
        Assert.True(m.Remove("45.33.32.0/24"));
        Assert.Empty(m.Entries);
    }
}

public class BlockedAttemptLogTests
{
    private static BlockedAttemptDto A(int seconds, int localPort = 50000, string addr = "1.10.16.1") =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(seconds), addr, 443, localPort, null);

    [Fact]
    public void Same_ports_within_window_count_once()
    {
        var log = new BlockedAttemptLog();
        Assert.True(log.Record(A(0)));
        Assert.False(log.Record(A(3) with { Program = "powershell.exe" }));
        Assert.True(log.Record(A(3, localPort: 50001)));
        Assert.True(log.Record(A(30)));
        Assert.Equal(3, log.CountOf("1.10.16.1"));
        Assert.Equal("powershell.exe", log.For("1.10.16.1").Last().Program);
        Assert.Equal(A(30).Time, log.LastOf("1.10.16.1"));
    }

    [Fact]
    public void State_round_trips()
    {
        var log = new BlockedAttemptLog();
        log.Record(A(0));
        log.Record(A(100, addr: "::ffff:203.0.113.7"));
        var copy = new BlockedAttemptLog(log.State);
        Assert.Equal(2, copy.Total);
        Assert.Equal(1, copy.CountOf("203.0.113.7"));
        Assert.Equal(1, copy.Since(A(50).Time));
    }
}

public class ConnectionFilterTests
{
    [Fact]
    public void Hides_states_and_udp()
    {
        var f = new ConnectionFilter(["TIME_WAIT", ConnectionFilter.UdpState]);
        Assert.False(f.Allows("TCP", "TIME_WAIT", "8.8.8.8"));
        Assert.True(f.Allows("TCP", "ESTABLISHED", "8.8.8.8"));
        Assert.False(f.Allows("UDP", "", "8.8.8.8"));
    }

    [Fact]
    public void Excludes_ips_prefixes_and_cidr()
    {
        var f = new ConnectionFilter(null, "127.0.0.1, 192.168. ; 10.0.0.0/8");
        Assert.False(f.Allows("TCP", "ESTABLISHED", "127.0.0.1"));
        Assert.False(f.Allows("TCP", "ESTABLISHED", "192.168.1.20"));
        Assert.False(f.Allows("TCP", "ESTABLISHED", "10.200.1.1"));
        Assert.True(f.Allows("TCP", "ESTABLISHED", "8.8.8.8"));
        Assert.True(new ConnectionFilter().IsEmpty);
    }
}

public class ConnectionHistoryTests
{
    [Fact]
    public void First_sample_is_reference_then_rates()
    {
        var rates = new TrafficRates(10);
        var t = DateTimeOffset.UnixEpoch;
        rates.Add([new ConnectionBytes("k", "p", 1000, 1000)], t);
        rates.Add([new ConnectionBytes("k", "p", 1000, 1000)], t.AddSeconds(2));
        rates.Add([new ConnectionBytes("k", "p", 3000, 1000)], t.AddSeconds(4));
        var (sent, received) = rates.ConnectionHistory("k");
        Assert.Equal([0, 1000], sent);
        Assert.Equal([0, 0], received);
        rates.Add([], t.AddSeconds(6));
        Assert.Empty(rates.ConnectionHistory("k").Sent);
    }
}

public class TrafficLongRangeTests
{
    [Fact]
    public void Long_history_records_one_sample_per_second()
    {
        var rates = new TrafficRates(10);
        var t = DateTimeOffset.UnixEpoch;
        rates.Add([new ConnectionBytes("k", "app", 0, 0)], t);
        rates.Add([new ConnectionBytes("k", "app", 2000, 0)], t.AddSeconds(2));
        Assert.Equal(2, rates.SecondsCollected);
        var range = rates.ProgramRange("app", 60)!.Value;
        Assert.Equal([1000, 1000], range.Sent.Values);
        Assert.Equal(["app"], rates.TopPrograms(5, 60));
        Assert.Null(rates.ProgramRange("altro", 60));
        Assert.Equal(1000, rates.TotalSentLong.Last);
    }
}
