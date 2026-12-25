using System.Net;
using IntExt.Core.Traffic;

namespace IntExt.Core.Tests;

public class IpNormalizeTests
{
    [Theory]
    [InlineData("8.8.8.8", "8.8.8.8")]
    [InlineData("::ffff:8.8.8.8", "8.8.8.8")]
    [InlineData("fe80::1%12", "fe80::1")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public void Normalizes_without_throwing(string input, string expected) =>
        Assert.Equal(expected, IpNormalize.Normalize(IPAddress.Parse(input)).ToString());
}
