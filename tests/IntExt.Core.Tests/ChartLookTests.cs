using IntExt.Core.Charts;
using Xunit;

namespace IntExt.Core.Tests;

public class ChartLookTests
{
    [Fact]
    public void New_look_is_default()
    {
        Assert.True(new ChartLook().IsDefault);
        Assert.Equal(2, new ChartLook().Width());
    }

    [Fact]
    public void Cannot_hide_the_last_visible_series()
    {
        var look = new ChartLook();
        string[] all = ["Download", "Upload"];
        Assert.True(look.SetHidden("Upload", true, all));
        Assert.False(look.SetHidden("Download", true, all));
        Assert.True(look.IsHidden("upload"));
        Assert.False(look.IsHidden("Download"));
        Assert.True(look.SetHidden("Upload", false, all));
        Assert.True(look.IsDefault);
    }

    [Fact]
    public void Hiding_twice_changes_nothing()
    {
        var look = new ChartLook();
        string[] all = ["A", "B", "C"];
        Assert.True(look.SetHidden("A", true, all));
        Assert.False(look.SetHidden("a", true, all));
        Assert.Single(look.Hidden);
    }

    [Fact]
    public void Width_is_clamped()
    {
        Assert.Equal(6, new ChartLook { LineWidth = 40 }.Width());
        Assert.Equal(1, new ChartLook { LineWidth = 1 }.Width());
    }

    [Fact]
    public void Stats_ignore_nan_and_handle_empty()
    {
        Assert.Null(ChartLook.Stats([]));
        Assert.Null(ChartLook.Stats([double.NaN]));
        var s = ChartLook.Stats([1, double.NaN, 3, 8]);
        Assert.NotNull(s);
        Assert.Equal(4, s.Value.Average, 6);
        Assert.Equal(8, s.Value.Peak);
    }

    [Fact]
    public void Clone_is_independent()
    {
        var look = new ChartLook { Style = "Bars", Average = true, Hidden = ["X"] };
        var copy = look.Clone();
        copy.Hidden.Add("Y");
        Assert.Single(look.Hidden);
        Assert.Equal("Bars", copy.Style);
        Assert.True(copy.Average);
    }

    [Fact]
    public void Look_round_trips_through_json()
    {
        var look = new ChartLook { Style = "Area", Peak = true, HideGrid = true, LineWidth = 3, Hidden = ["Upload"] };
        var json = System.Text.Json.JsonSerializer.Serialize(look);
        var back = System.Text.Json.JsonSerializer.Deserialize<ChartLook>(json)!;
        Assert.Equal("Area", back.Style);
        Assert.True(back.Peak && back.HideGrid);
        Assert.Equal(3, back.LineWidth);
        Assert.True(back.IsHidden("Upload"));
    }

    [Fact]
    public void Global_width_applies_only_to_charts_without_their_own()
    {
        try
        {
            ChartLook.GlobalLineWidth = 3;
            Assert.Equal(3, new ChartLook().Width());
            Assert.Equal(1, new ChartLook { LineWidth = 1 }.Width());
            ChartLook.GlobalLineWidth = 0;
            Assert.Equal(1.5, new ChartLook().Width(1.5));
        }
        finally
        {
            ChartLook.GlobalLineWidth = 0;
        }
    }
}
