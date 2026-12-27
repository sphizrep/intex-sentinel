using IntExt.Core.Charts;

namespace IntExt.Core.Tests;

public class LatencyScaleTests
{
    [Fact]
    public void IsolatedPeaksDoNotSquashTheAxis()
    {
        // Ping a 1.1.1.1 di solito fra 12 e 16 ms, due prove storte a 130 e 95 ms.
        var avgs = Enumerable.Range(0, 120).Select(i => 12.0 + i % 5).Concat([130.0, 95.0]).ToList();
        var top = LatencyScale.RobustTop(avgs);
        Assert.InRange(top, 20, 40);
    }

    [Fact]
    public void WithoutOutliersTheTopIsTheRealMaximum()
    {
        var avgs = new[] { 10.0, 11, 12, 13, 14, 15, 16, 17, 18, 19 };
        Assert.InRange(LatencyScale.RobustTop(avgs), 19, 19 * 1.05 + 1e-9);
        Assert.Equal(19 * 1.05, LatencyScale.RobustTop([5.0, 19]), 6);
        Assert.Equal(1, LatencyScale.RobustTop([]));
        Assert.InRange(LatencyScale.RobustBottom(avgs), 10, 11);
    }

    [Fact]
    public void TrendFollowsTheData()
    {
        double[] x = [0, 1, 2, 3, 4];
        double[] y = [10, 12, 14, 16, 18];
        var t = LatencyScale.WeightedTrend(x, y)!.Value;
        Assert.Equal(2, t.Slope, 6);
        Assert.Equal(10, t.Intercept, 6);
        Assert.Null(LatencyScale.WeightedTrend([0, 1], [1, 2]));
        Assert.Null(LatencyScale.WeightedTrend([3, 3, 3], [1, 2, 3]));
    }

    [Fact]
    public void HighJitterTestsWeighLess()
    {
        // Flat at 10 ms with low jitter; the last test is high (40 ms) but very irregular (spread 120 ms).
        double[] x = [0, 1, 2, 3, 4, 5];
        double[] y = [10, 10, 10, 10, 10, 40];
        double?[] spread = [2, 2, 2, 2, 2, 120];
        var weighted = LatencyScale.WeightedTrend(x, y, spread)!.Value;
        var plain = LatencyScale.WeightedTrend(x, y)!.Value;
        Assert.True(weighted.Slope < plain.Slope / 10, $"{weighted.Slope} vs {plain.Slope}");
    }

    [Fact]
    public void TheLowWeightedMeanStaysNearTheBestTimes()
    {
        // Di solito 14-16 ms, un'ora disturbata a 34-41 ms: la media semplice sale a 22, quella pesata resta vicina ai tempi buoni.
        double[] values = [15, 14, 16, 15, 34, 41, 29, 15, 14, 16];
        var usual = LatencyScale.LowWeightedMean(values)!.Value;
        Assert.InRange(usual, 14, 17);
        Assert.True(usual < values.Average() - 4);
        Assert.True(usual >= values.Min());
    }

    [Fact]
    public void TheLowWeightedMeanOfEqualTimesIsThatTime()
    {
        Assert.Equal(12, LatencyScale.LowWeightedMean([12.0, 12, 12])!.Value, 9);
        Assert.Equal(7, LatencyScale.LowWeightedMean([7.0])!.Value, 9);
        Assert.Null(LatencyScale.LowWeightedMean([]));
        Assert.Null(LatencyScale.LowWeightedMean([double.NaN]));
        // Con uno zero non c'è un rapporto da fare: media semplice.
        Assert.Equal(5, LatencyScale.LowWeightedMean([0.0, 10])!.Value, 9);
    }
}
