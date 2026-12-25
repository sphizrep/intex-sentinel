using IntExt.Core.Connections;

namespace IntExt.Core.Tests;

public class RemoteAddressesTests
{
    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.16.4.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("169.254.10.10", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("::ffff:192.168.1.3", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("*", false)]
    public void IsLocal_riconosce_la_rete_di_casa(string address, bool expected) =>
        Assert.Equal(expected, RemoteAddresses.IsLocal(address));

    [Theory]
    [InlineData("*", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("192.168.1.1", true)]
    public void HasDestination_esclude_le_porte_in_ascolto(string address, bool expected) =>
        Assert.Equal(expected, RemoteAddresses.HasDestination(address));
}
