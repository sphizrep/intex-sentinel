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

    [Theory]
    [InlineData(2, "i")]
    [InlineData(7, "i")]
    [InlineData(8, "gli")]      // otto
    [InlineData(9, "i")]
    [InlineData(10, "i")]
    [InlineData(11, "gli")]     // undici
    [InlineData(12, "i")]
    [InlineData(18, "i")]       // diciotto
    [InlineData(80, "gli")]     // ottanta
    [InlineData(88, "gli")]
    [InlineData(90, "i")]
    [InlineData(108, "i")]      // centootto
    [InlineData(800, "gli")]    // ottocento
    [InlineData(811, "gli")]
    [InlineData(1800, "i")]     // milleottocento
    [InlineData(8000, "gli")]   // ottomila
    [InlineData(11200, "gli")]  // undicimila…
    [InlineData(80000, "gli")]  // ottantamila
    [InlineData(18000, "i")]    // diciottomila
    public void Article_before_a_number(long n, string expected) => Assert.Equal(expected, Counted.The(n));

    [Fact]
    public void Preposition_before_a_number()
    {
        Assert.Equal("sui", Counted.OnThe(5));
        Assert.Equal("sugli", Counted.OnThe(8));
        Assert.Equal("sugli", Counted.OnThe(11));
    }
}
