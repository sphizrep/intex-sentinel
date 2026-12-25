using IntExt.Core.Tables;

namespace IntExt.Core.Tests;

public class RefreshPacingTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 22, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FirstFillAlwaysPasses_EvenPausedOrManual()
    {
        Assert.True(RefreshPacing.Due(0, paused: false, null, T0));
        Assert.True(RefreshPacing.Due(5, paused: true, null, T0));
    }

    [Fact]
    public void PausedOrManual_NeverPassesAfterFirstFill()
    {
        Assert.False(RefreshPacing.Due(2, paused: true, T0, T0.AddMinutes(10)));
        Assert.False(RefreshPacing.Due(0, paused: false, T0, T0.AddMinutes(10)));
    }

    [Fact]
    public void FastestInterval_PassesAtEveryArrival()
    {
        Assert.True(RefreshPacing.Due(2, paused: false, T0, T0.AddSeconds(1.9)));
    }

    [Theory]
    [InlineData(5, 2.0, false)]
    [InlineData(5, 4.0, false)]
    [InlineData(5, 4.6, true)]
    [InlineData(5, 6.0, true)]
    [InlineData(10, 8.0, false)]
    [InlineData(10, 9.9, true)]
    public void LongerIntervals_WaitForTheirTime(int seconds, double elapsed, bool expected)
    {
        Assert.Equal(expected, RefreshPacing.Due(seconds, paused: false, T0, T0.AddSeconds(elapsed)));
    }

    [Fact]
    public void Valid_FallsBackToFastest()
    {
        Assert.Equal(2, RefreshPacing.Valid(7));
        Assert.Equal(0, RefreshPacing.Valid(0));
        Assert.Equal(10, RefreshPacing.Valid(10));
    }
}
