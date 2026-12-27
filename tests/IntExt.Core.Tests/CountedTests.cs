using IntExt.Core;

namespace IntExt.Core.Tests;

public class CountedTests
{
    [Theory]
    [InlineData(0, "0 voci")]
    [InlineData(1, "1 voce")]
    [InlineData(2, "2 voci")]
    [InlineData(1240, "1.240 voci")]
    public void Number_with_its_word(long n, string expected) => Assert.Equal(expected, Counted.Of(n, "voce", "voci"));

    [Fact]
    public void Word_alone_for_sentences_that_agree_in_more_than_one_place()
    {
        Assert.Equal("ha risposto", Counted.Word(1, "ha risposto", "hanno risposto"));
        Assert.Equal("hanno risposto", Counted.Word(0, "ha risposto", "hanno risposto"));
        Assert.Equal("hanno risposto", Counted.Word(21, "ha risposto", "hanno risposto"));
    }
}
