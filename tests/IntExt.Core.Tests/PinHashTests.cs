using IntExt.Core.Security;

namespace IntExt.Core.Tests;

public class PinHashTests
{
    [Fact]
    public void Verifies_only_the_right_pin()
    {
        var h = PinHash.Create("2580", iterations: 1000);
        Assert.True(h.Verify("2580"));
        Assert.False(h.Verify("2581"));
        Assert.False(h.Verify(""));
        Assert.False(h.Verify(null));
    }

    [Fact]
    public void Same_pin_gets_different_salt() =>
        Assert.NotEqual(PinHash.Create("1234", 1000).Hash, PinHash.Create("1234", 1000).Hash);

    [Theory]
    [InlineData("123", false)]
    [InlineData("1234", true)]
    [InlineData("123456789012", true)]
    [InlineData("1234567890123", false)]
    [InlineData("12a4", false)]
    [InlineData("١٢٣٤", false)]
    public void Pin_rules(string pin, bool valid) => Assert.Equal(valid, PinHash.IsValidPin(pin));

    [Fact]
    public void Corrupted_hash_never_verifies() =>
        Assert.False(new PinHash("not base64!", "x", 1000).Verify("1234"));
}
