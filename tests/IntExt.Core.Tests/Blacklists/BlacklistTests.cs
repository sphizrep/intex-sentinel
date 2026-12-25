using System.Net;
using IntExt.Core.Blacklists;

namespace IntExt.Core.Tests.Blacklists;

public class IpRangeTests
{
    [Theory]
    [InlineData("1.10.16.0/20", "1.10.16.0", "1.10.31.255")]
    [InlineData("1.10.17.5/20", "1.10.16.0", "1.10.31.255")]
    [InlineData("8.8.8.8", "8.8.8.8", "8.8.8.8")]
    [InlineData("0.0.0.0/0", "0.0.0.0", "255.255.255.255")]
    [InlineData("2001:db8::/32", "2001:db8::", "2001:db8:ffff:ffff:ffff:ffff:ffff:ffff")]
    public void Parse_computes_bounds(string text, string first, string last)
    {
        var r = IpRange.Parse(text);
        Assert.Equal(IPAddress.Parse(first), r.First);
        Assert.Equal(IPAddress.Parse(last), r.Last);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1.2.3")]
    [InlineData("1.2.3.4/33")]
    [InlineData("1.2.3.4/-1")]
    [InlineData("abc")]
    public void TryParse_rejects_garbage(string text) => Assert.False(IpRange.TryParse(text, out _));
}

public class IpRangeSetTests
{
    private static IpRangeSet Set(params string[] cidrs) => new(cidrs.Select(IpRange.Parse));

    [Fact]
    public void Contains_finds_addresses_inside_ranges_only()
    {
        var set = Set("1.10.16.0/20", "45.9.20.0/24", "2a0b:4340::/32");
        Assert.True(set.Contains(IPAddress.Parse("1.10.16.0")));
        Assert.True(set.Contains(IPAddress.Parse("1.10.31.255")));
        Assert.False(set.Contains(IPAddress.Parse("1.10.32.0")));
        Assert.False(set.Contains(IPAddress.Parse("1.10.15.255")));
        Assert.True(set.Contains(IPAddress.Parse("45.9.20.77")));
        Assert.True(set.Contains(IPAddress.Parse("2a0b:4340:1::5")));
        Assert.False(set.Contains(IPAddress.Parse("2a0b:4341::1")));
    }

    [Fact]
    public void Overlapping_and_adjacent_ranges_are_merged()
    {
        var set = Set("10.0.0.0/24", "10.0.0.128/25", "10.0.0.5");
        Assert.Equal(1, set.Count);
    }

    [Fact]
    public void Ipv4_mapped_ipv6_is_matched_as_ipv4() =>
        Assert.True(Set("45.9.20.0/24").Contains(IPAddress.Parse("::ffff:45.9.20.1")));

    [Fact]
    public void Empty_set_contains_nothing() =>
        Assert.False(Set().Contains(IPAddress.Parse("1.2.3.4")));
}

public class IpClassifierTests
{
    [Theory]
    [InlineData("10.1.2.3", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.10.10", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("224.0.0.251", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd12:3456::1", false)]
    [InlineData("ff02::fb", false)]
    [InlineData("2606:4700::6810:84e5", true)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    public void IsPublic(string ip, bool expected) =>
        Assert.Equal(expected, IpClassifier.IsPublic(IPAddress.Parse(ip)));
}

public class BlacklistParserTests
{
    [Fact]
    public void Plain_text_skips_comments_and_garbage()
    {
        const string content = """
            #
            # firehol_level1
            #
            0.0.0.0/8
            1.10.16.0/20 ; SBL256894
              45.9.20.0/24
            not an ip
            8.8.8.8 # commento in coda

            """;
        var ranges = BlacklistParser.Parse(content, BlacklistFormat.PlainText);
        Assert.Equal(4, ranges.Count);
        Assert.Contains(IpRange.Parse("1.10.16.0/20"), ranges);
        Assert.Contains(IpRange.Parse("8.8.8.8"), ranges);
    }

    [Fact]
    public void Json_lines_reads_cidr_and_skips_metadata()
    {
        const string content = """
            {"cidr":"1.10.16.0/20","sblid":"SBL256894","rir":"apnic"}
            {"cidr":"2a0b:4340::/32","sblid":"SBL1","rir":"ripencc"}
            {"broken json
            {"type":"metadata","timestamp":1700000000,"size":2,"records":2}
            """;
        var ranges = BlacklistParser.Parse(content, BlacklistFormat.JsonLines);
        Assert.Equal([IpRange.Parse("1.10.16.0/20"), IpRange.Parse("2a0b:4340::/32")], ranges);
    }

    [Fact]
    public void Handles_windows_line_endings() =>
        Assert.Equal(2, BlacklistParser.Parse("1.2.3.4\r\n5.6.7.8\r\n", BlacklistFormat.PlainText).Count);
}

public class BlacklistMatcherTests
{
    [Fact]
    public void Reports_every_list_that_contains_the_address()
    {
        var m = new BlacklistMatcher();
        m.SetList("a", "Lista A", new IpRangeSet([IpRange.Parse("45.9.20.0/24")]));
        m.SetList("b", "Lista B", new IpRangeSet([IpRange.Parse("45.9.20.7")]));

        Assert.Equal(["Lista A", "Lista B"], m.Match(IPAddress.Parse("45.9.20.7")));
        Assert.Equal(["Lista A"], m.Match(IPAddress.Parse("45.9.20.8")));
        Assert.Empty(m.Match(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void Private_addresses_never_match_even_if_listed()
    {
        var m = new BlacklistMatcher();
        m.SetList("firehol", "FireHOL level1", new IpRangeSet([IpRange.Parse("192.168.0.0/16"), IpRange.Parse("10.0.0.0/8")]));
        Assert.Empty(m.Match(IPAddress.Parse("192.168.1.1")));
        Assert.Empty(m.Match(IPAddress.Parse("10.0.0.1")));
    }

    [Fact]
    public void Replacing_a_list_updates_results()
    {
        var m = new BlacklistMatcher();
        m.SetList("a", "Lista A", new IpRangeSet([IpRange.Parse("45.9.20.7")]));
        m.SetList("a", "Lista A", new IpRangeSet([]));
        Assert.Empty(m.Match(IPAddress.Parse("45.9.20.7")));
    }
}
