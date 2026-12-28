using IntExt.Core.Charts;

namespace IntExt.Core.Tests;

public class SpeedScaleTests
{
    [Fact]
    public void EveryStopIsAtTheSameDistanceFromTheNext()
    {
        for (var i = 0; i < SpeedScale.Stops.Count; i++)
            Assert.Equal(i / (SpeedScale.Stops.Count - 1.0), SpeedScale.Fraction(SpeedScale.Stops[i].Mbps), 9);
    }

    [Fact]
    public void AFasterLineIsAlwaysFurther()
    {
        var last = -1.0;
        for (double v = 0; v <= 10_000; v += 7)
        {
            var now = SpeedScale.Fraction(v);
            Assert.True(now > last, $"{v} Mbit/s");
            last = now;
        }
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(25_000, 1)]
    [InlineData(double.PositiveInfinity, 1)]
    public void OutsideTheScaleItStaysAtTheEdge(double mbps, double expected) => Assert.Equal(expected, SpeedScale.Fraction(mbps));
}
