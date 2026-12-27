namespace IntExt.Core.Tests;

/// <summary>Il tempo usato per durate e pause degli avvisi non deve seguire le correzioni dell'orologio del PC.</summary>
public class SteadyClockTests
{
    [Fact]
    public void It_starts_from_the_given_time_and_advances_only_with_the_stopwatch()
    {
        var start = new DateTimeOffset(2026, 12, 27, 17, 19, 0, TimeSpan.FromHours(1));
        var elapsed = TimeSpan.Zero;
        var clock = new SteadyClock(start, () => elapsed);

        Assert.Equal(start, clock.Now);
        elapsed = TimeSpan.FromSeconds(6);
        Assert.Equal(start.AddSeconds(6), clock.Now);
        // Nessuna lettura dell'orologio del PC dopo la partenza: un'ora spostata non può entrare nel conto.
        elapsed = TimeSpan.FromSeconds(12);
        Assert.Equal(start.AddSeconds(12), clock.Now);
    }

    [Fact]
    public void The_real_one_starts_near_the_pc_time_and_never_goes_back()
    {
        var clock = new SteadyClock();
        var first = clock.Now;
        Assert.InRange((DateTimeOffset.Now - first).Duration(), TimeSpan.Zero, TimeSpan.FromSeconds(5));
        var later = clock.Now;
        Assert.True(later >= first);
    }
}
