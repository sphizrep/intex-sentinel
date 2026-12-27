using System.Globalization;
using IntExt.Core.Charts;
using IntExt.Core.NetOps;
using Xunit;

namespace IntExt.Core.Tests;

/// <summary>
/// Numeri dell'asse dei grafici. Nella 1.3.0 l'asse era sempre diviso in quattro e ogni valore arrotondato per conto suo:
/// «50, 38, 25, 13, 0», «1, 1, 1, 0, 0», «5%, 3,8%, 2,5%, 1,3%, 0%», «1,0, 0,8, 0,5, 0,3, 0,0 ms».
/// </summary>
public class AxisTicksTests
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private static string Whole(double v) => v.ToString("0", It);
    private static string Pct(double v) => v.ToString("0.#", It) + "%";
    private static string Rate(double v) => ByteFormat.Format((long)v) + "/s";
    private static string Ms(double v) => NetTarget.Ms(v);

    private static string[] Labels(double min, double max, Func<double, string> format, int most = 5) =>
        AxisTicks.Pick(min, max, format, most).Select(t => t.Label).ToArray();

    [Theory]
    [InlineData(50, "0 10 20 30 40 50")]   // era «50, 38, 25, 13, 0»
    [InlineData(1, "0 1")]                 // era «1, 1, 1, 0, 0»
    [InlineData(2, "0 1 2")]
    [InlineData(4, "0 1 2 3 4")]
    [InlineData(5, "0 1 2 3 4 5")]
    [InlineData(10, "0 2 4 6 8 10")]
    [InlineData(20, "0 5 10 15 20")]
    [InlineData(100, "0 25 50 75 100")]    // l'aspetto di sempre resta, quando torna
    [InlineData(250, "0 50 100 150 200 250")]
    public void Whole_numbers_get_lines_they_can_name(double max, string expected) =>
        Assert.Equal(expected, string.Join(" ", Labels(0, max, Whole)));

    [Fact]
    public void Percent_axis_of_five_counts_by_one() =>
        Assert.Equal(["0%", "1%", "2%", "3%", "4%", "5%"], Labels(0, 5, Pct));

    [Fact]
    public void Labels_of_one_axis_share_their_decimals() =>
        Assert.Equal(["0%", "0,5%", "1,0%", "1,5%", "2,0%", "2,5%"], Labels(0, 2.5, Pct));

    [Fact]
    public void Empty_latency_chart_counts_by_fifths() =>
        Assert.Equal(["0 ms", "0,2 ms", "0,4 ms", "0,6 ms", "0,8 ms", "1,0 ms"], Labels(0, 1, Ms));

    [Fact]
    public void Zero_is_written_like_its_neighbours() =>
        Assert.Equal(["0 ms", "50 ms", "100 ms", "150 ms", "200 ms"], Labels(0, 200, Ms)); // era «0,0 ms» sotto «50»

    [Fact]
    public void Decimals_that_are_all_zero_go_away()
    {
        Assert.Equal(["0 MB/s", "5 MB/s", "10 MB/s", "15 MB/s", "20 MB/s"], Labels(0, 20 * ByteFormat.MB, Rate)); // era «5,0 MB/s», «0 B/s»
        Assert.Equal(["0 ms", "2,5 ms", "5,0 ms", "7,5 ms", "10,0 ms"], Labels(0, 10, Ms));
    }

    [Fact]
    public void Byte_axis_may_mix_units_when_every_label_is_exact()
    {
        Assert.Equal(["0 KB/s", "256 KB/s", "512 KB/s", "768 KB/s", "1 MB/s"], Labels(0, ByteFormat.MB, Rate));
        Assert.Equal(["0 KB/s", "1 KB/s", "2 KB/s", "3 KB/s", "4 KB/s", "5 KB/s"], Labels(0, 5 * 1024, Rate));
        Assert.Equal(["0 MB/s", "10 MB/s", "20 MB/s", "30 MB/s", "40 MB/s", "50 MB/s"], Labels(0, 50 * ByteFormat.MB, Rate));
    }

    [Fact]
    public void Empty_byte_chart_shows_only_its_ends() =>
        Assert.Equal(["0 B/s", "1 B/s"], Labels(0, 1, Rate)); // era «1 B, 0 B, 0 B, 0 B, 0 B»

    [Theory]
    [InlineData(5, "0 25 50 75 100")]
    [InlineData(4, "0 25 50 75 100")]
    [InlineData(3, "0 50 100")]      // tre divisioni darebbero «33, 67»
    [InlineData(2, "0 50 100")]
    [InlineData(1, "0 100")]
    [InlineData(0, "0 100")]
    public void A_low_chart_gets_fewer_lines(int most, string expected) =>
        Assert.Equal(expected, string.Join(" ", Labels(0, 100, Whole, most)));

    [Fact]
    public void Lines_sit_at_equal_distances_from_bottom_to_top()
    {
        var ticks = AxisTicks.Pick(0, 50, Whole);
        Assert.Equal([0, 0.2, 0.4, 0.6, 0.8, 1], ticks.Select(t => t.Fraction));
        Assert.Equal([0, 10, 20, 30, 40, 50], ticks.Select(t => t.Value));
    }

    [Fact]
    public void Axis_that_does_not_start_at_zero()
    {
        Assert.Equal(["10", "15", "20", "25", "30"], Labels(10, 30, Whole));
        Assert.Equal(["-90 dBm", "-75 dBm", "-60 dBm", "-45 dBm", "-30 dBm"], Labels(-90, -30, v => Whole(v) + " dBm"));
    }

    [Fact]
    public void Fahrenheit_labels_are_judged_by_their_own_steps()
    {
        static string F(double celsius) => (celsius * 9 / 5 + 32).ToString("0", It) + " °F";
        Assert.Equal(["32 °F", "77 °F", "122 °F", "167 °F", "212 °F"], Labels(0, 100, F));
        Assert.Equal(["32 °F", "50 °F", "68 °F", "86 °F", "104 °F", "122 °F"], Labels(0, 50, F)); // quattro darebbero 54,5 e 99,5
    }

    [Fact]
    public void Frequency_keeps_its_two_decimals() =>
        Assert.Equal(["0 GHz", "1,25 GHz", "2,50 GHz", "3,75 GHz", "5,00 GHz"], Labels(0, 5000, v => (v / 1000).ToString("0.00", It) + " GHz"));

    [Fact]
    public void A_label_without_a_number_leaves_only_the_ends() =>
        Assert.Equal(["—", "—"], Labels(0, 100, _ => "—"));

    [Fact]
    public void A_flat_axis_has_one_line() =>
        Assert.Equal(["7"], Labels(7, 7, Whole));

    [Theory]
    [InlineData(200, 16, 5)]
    [InlineData(64, 16, 4)]
    [InlineData(40, 16, 2)]
    [InlineData(10, 16, 1)]
    [InlineData(0, 16, 1)]
    public void Lines_that_fit_follow_the_height(double height, double label, int expected) =>
        Assert.Equal(expected, AxisTicks.Most(height, label));
}
