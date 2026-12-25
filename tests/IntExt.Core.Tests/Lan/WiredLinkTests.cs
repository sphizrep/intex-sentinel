using IntExt.Core.Lan;
using Xunit;

namespace IntExt.Core.Tests.Lan;

public class WiredLinkTests
{
    [Fact]
    public void Since_SubtractsAndRestartsFromZeroAfterReset()
    {
        var before = new LinkCounters(1000, 500, 100, 50, 2, 0, 5, 1);
        var now = new LinkCounters(3000, 900, 300, 80, 4, 1, 6, 1);
        Assert.Equal(new LinkCounters(2000, 400, 200, 30, 2, 1, 1, 0), now.Since(before));
        var reset = new LinkCounters(10, 10, 3, 2, 0, 0, 0, 0);
        Assert.Equal(reset, reset.Since(now));
    }

    [Theory]
    [InlineData(0, 0, 0, "nessun errore", false)]
    [InlineData(50, 1, 0, "errori sul cavo", true)]
    [InlineData(100_000, 1, 0, "qualche errore", false)]
    [InlineData(100_000, 500, 0, "errori sul cavo", true)]
    [InlineData(100_000, 0, 2_000, "molti pacchetti scartati", true)]
    [InlineData(100_000, 0, 50, "nessun errore", false)]
    public void Health(long packets, long errors, long discarded, string word, bool problem)
    {
        var c = new LinkCounters(0, 0, packets, 0, errors, 0, discarded, 0);
        Assert.Equal((word, problem), WiredLink.Health(c));
    }

    [Fact]
    public void ProblemText_ShowsShareOfPackets()
    {
        Assert.Equal("0 errori", WiredLink.ProblemText(0, 1000, "errore", "errori"));
        Assert.Equal("1 errore (0,1% dei pacchetti)", WiredLink.ProblemText(1, 1000, "errore", "errori"));
        Assert.Equal("3 errori (meno dello 0,01% dei pacchetti)", WiredLink.ProblemText(3, 1_000_000, "errore", "errori"));
    }
}
