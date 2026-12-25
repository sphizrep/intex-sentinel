using IntExt.Core.Charts;
using Xunit;

namespace IntExt.Core.Tests;

public class ChartAxisTests
{
    private static double Nice(double v) => Math.Ceiling(v / 50) * 50;

    [Fact]
    public void Default_axis_starts_at_zero_as_before()
    {
        Assert.Equal((0, 150), ChartAxis.Range(new ChartLook(), [12, 104, 15], Nice));
        Assert.Equal((0, 100), ChartAxis.Range(new ChartLook(), [3, 4], Nice, fixedMax: 100));
    }

    [Fact]
    public void Fit_axis_hugs_low_latency_values()
    {
        var (min, max) = ChartAxis.Range(new ChartLook { Axis = ChartAxis.Fit }, [15, 18, 25, 21], Nice);
        Assert.True(min <= 15 && min >= 10, $"min {min}");
        Assert.True(max >= 25 && max <= 30, $"max {max}");
        Assert.Equal(0, (max - min) / 4 % ChartAxis.Step((max - min) / 4), 6);
    }

    [Fact]
    public void Fit_axis_never_goes_below_zero_for_positive_data()
    {
        var (min, _) = ChartAxis.Tight(0.5, 3);
        Assert.Equal(0, min);
    }

    [Fact]
    public void Fit_axis_with_flat_data_still_has_a_range()
    {
        var (min, max) = ChartAxis.Tight(20, 20);
        Assert.True(min < 20 && max > 20);
    }

    [Fact]
    public void Manual_axis_uses_saved_bounds_and_ignores_invalid_ones()
    {
        Assert.Equal((10, 30), ChartAxis.Range(new ChartLook { Axis = ChartAxis.Manual, AxisMin = 10, AxisMax = 30 }, [12, 104], Nice));
        Assert.Equal((0, 150), ChartAxis.Range(new ChartLook { Axis = ChartAxis.Manual, AxisMin = 40, AxisMax = 30 }, [12, 104], Nice));
    }

    [Fact]
    public void Axis_choice_is_not_default_and_is_cloned()
    {
        var look = new ChartLook { Axis = ChartAxis.Manual, AxisMin = 1, AxisMax = 2 };
        Assert.False(look.IsDefault);
        var copy = look.Clone();
        Assert.Equal((ChartAxis.Manual, 1.0, 2.0), (copy.Axis, copy.AxisMin!.Value, copy.AxisMax!.Value));
    }

    [Fact]
    public void Zoom_keeps_value_under_cursor_in_place()
    {
        var (min, max) = ChartAxis.Zoom((0, 200), 20, 0.5);
        Assert.Equal(10, min, 6);
        Assert.Equal(110, max, 6);
        Assert.Equal(0, ChartAxis.Zoom((0, 100), 5, 3).Min);
    }

    [Theory]
    [InlineData(0.3, 0.5)]
    [InlineData(1.1, 2)]
    [InlineData(2.2, 5)]
    [InlineData(37, 50)]
    public void Step_is_round(double raw, double expected) => Assert.Equal(expected, ChartAxis.Step(raw), 9);
}
