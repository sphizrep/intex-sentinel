using IntExt.Core.Connections;

namespace IntExt.Core.Tests;

public class EndpointTextTests
{
    [Theory]
    [InlineData("160.79.104.10", 443, "160.79.104.10:443")]
    [InlineData("2001:db8::1", 443, "[2001:db8::1]:443")]
    [InlineData("fe80::1%12", 5353, "[fe80::1%12]:5353")]
    [InlineData("[2001:db8::1]", 443, "[2001:db8::1]:443")] // già fra parentesi: non si raddoppiano
    [InlineData("esempio.it", 80, "esempio.it:80")]
    public void An_address_with_its_port_reads_without_doubt(string address, int port, string expected) =>
        Assert.Equal(expected, EndpointText.Of(address, port));

    [Theory]
    [InlineData("10.0.0.1", "10.0.0.1")]
    [InlineData("::1", "[::1]")]
    public void Only_ipv6_takes_brackets(string address, string expected) =>
        Assert.Equal(expected, EndpointText.Host(address));
}
