using IntExt.Core;

namespace IntExt.Core.Tests;

public class AppIdentityTests
{
    [Theory]
    [InlineData(new[] { "--service" }, true)]
    [InlineData(new[] { "--SERVICE" }, true)]
    [InlineData(new[] { "--foo", "--service" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "service" }, false)]
    public void IsServiceMode_recognises_switch(string[] args, bool expected) =>
        Assert.Equal(expected, AppIdentity.IsServiceMode(args));

    [Theory]
    [InlineData(new[] { "--tray" }, true)]
    [InlineData(new[] { "--TRAY" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "--service" }, false)]
    public void IsTrayMode_recognises_switch(string[] args, bool expected) =>
        Assert.Equal(expected, AppIdentity.IsTrayMode(args));

    [Fact]
    public void FirewallRuleName_starts_with_prefix_and_contains_address()
    {
        var name = AppIdentity.FirewallRuleName("203.0.113.7");
        Assert.StartsWith(AppIdentity.FirewallRulePrefix, name);
        Assert.Contains("203.0.113.7", name);
    }
}
