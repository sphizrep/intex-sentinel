using IntExt.Core.Charts;
using Xunit;

namespace IntExt.Core.Tests;

public class ChartLookTests
{
    [Fact]
    public void New_look_is_default()
    {
        Assert.True(new ChartLook().IsDefault);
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
        try
        {
            ChartLook.GlobalLineWidth = 40;
            Assert.Equal(6, ChartLook.LineWidth());
            ChartLook.GlobalLineWidth = 0.1;
            Assert.Equal(0.5, ChartLook.LineWidth());
        }
        finally
        {
            ChartLook.GlobalLineWidth = 0;
        }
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
        var look = new ChartLook { Style = "Area", Peak = true, HideGrid = true, Hidden = ["Upload"] };
        var json = System.Text.Json.JsonSerializer.Serialize(look);
        var back = System.Text.Json.JsonSerializer.Deserialize<ChartLook>(json)!;
        Assert.Equal("Area", back.Style);
        Assert.True(back.Peak && back.HideGrid);
        Assert.True(back.IsHidden("Upload"));
    }

    /// <summary>
    /// Fino alla 1.2.8 ogni grafico poteva avere uno spessore suo, salvato come "LineWidth": un aspetto salvato allora si
    /// legge ancora, lo spessore non conta più e da solo non tiene in vita la voce.
    /// </summary>
    [Fact]
    public void A_look_saved_with_its_own_line_width_still_loads_without_it()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<ChartLook>("""{"Style":"Bars","LineWidth":3}""")!;
        Assert.Equal("Bars", old.Style);
        Assert.DoesNotContain("LineWidth", System.Text.Json.JsonSerializer.Serialize(old));
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<ChartLook>("""{"LineWidth":3}""")!.IsDefault);
    }

    [Fact]
    public void Global_width_applies_to_every_chart_and_zero_keeps_each_chart_normal()
    {
        try
        {
            ChartLook.GlobalLineWidth = 3;
            Assert.Equal(3, ChartLook.LineWidth());
            Assert.Equal(3, ChartLook.LineWidth(1.5));
            ChartLook.GlobalLineWidth = 0;
            Assert.Equal(2, ChartLook.LineWidth());
            Assert.Equal(1.5, ChartLook.LineWidth(1.5));
        }
        finally
        {
            ChartLook.GlobalLineWidth = 0;
        }
    }
}
