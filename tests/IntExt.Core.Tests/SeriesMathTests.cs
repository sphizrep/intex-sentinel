using IntExt.Core;

namespace IntExt.Core.Tests;

public class SeriesMathTests
{
    [Fact]
    public void MaxAligned_takes_the_highest_value_at_each_point()
    {
        var max = SeriesMath.MaxAligned([[40, 50, 60], [45, 48, 70]]);
        Assert.Equal([45, 50, 70], max);
    }

    [Fact]
    public void MaxAligned_aligns_shorter_series_to_the_most_recent_point()
    {
        var max = SeriesMath.MaxAligned([[10, 20, 30, 40], [99, 35]]);
        Assert.Equal([10, 20, 99, 40], max);
    }

    [Fact]
    public void MaxAligned_of_nothing_is_empty()
    {
        Assert.Empty(SeriesMath.MaxAligned([]));
        Assert.Empty(SeriesMath.MaxAligned([[]]));
    }

    [Fact]
    public void HourlyIncrease_splits_a_growing_counter_into_hours_most_recent_last()
    {
        // 121 campioni al minuto: fermo a 0 per la prima ora, poi sale di 1 al minuto nella seconda.
        var counter = Enumerable.Range(0, 121).Select(i => (double)Math.Max(0, i - 60)).ToArray();
        var hours = SeriesMath.HourlyIncrease(counter, 4);
        Assert.Equal([0, 0, 0, 60], hours);
    }

    [Fact]
    public void HourlyIncrease_with_a_partial_hour_and_no_data()
    {
        Assert.Equal([0, 0, 7], SeriesMath.HourlyIncrease([3, 5, 10], 3));
        Assert.Equal([0, 0], SeriesMath.HourlyIncrease([], 2));
        Assert.Equal([0, 0], SeriesMath.HourlyIncrease([4], 2));
    }

    [Fact]
    public void Constant_has_at_least_two_points()
    {
        Assert.Equal([90, 90], SeriesMath.Constant(90, 1));
        Assert.Equal(5, SeriesMath.Constant(65, 5).Length);
    }
}
