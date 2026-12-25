using IntExt.Core.Processes;
using IntExt.Core.Resources;

namespace IntExt.Core.Tests.Resources;

public class HistorySeedTests
{
    private static readonly DateTimeOffset Live = new(2026, 12, 13, 12, 0, 30, TimeSpan.Zero);

    private static DateTimeOffset Minute(int minutesBeforeLive) =>
        DateTimeOffset.FromUnixTimeSeconds(Live.ToUnixTimeSeconds() / 60 * 60 - minutesBeforeLive * 60L);

    [Fact]
    public void Prepended_minutes_fill_the_24h_view_before_live_samples()
    {
        var h = new MetricHistory();
        for (var i = 0; i < 30; i++) h.Add(50);
        var avg = Enumerable.Repeat(10.0, 600).ToArray();
        var max = Enumerable.Repeat(20.0, 600).ToArray();
        h.Prepend(avg, avg, max);

        var day = h.Range(24 * 3600);
        Assert.Equal(300, day.StepSeconds);
        Assert.Equal(120, day.Values.Length); // 600 minuti salvati = 120 punti da 5 min (il minuto in corso non è ancora completo)
        Assert.Equal(10, day.Values[0], 6);
        Assert.Equal(20, day.Max![0], 6);
        Assert.Equal(50, h.Last);
        Assert.Equal(600, h.PrependedMinutes);

        var hour = h.Range(3600);
        Assert.Equal(15, hour.StepSeconds);
        Assert.Equal(10, hour.Values[0], 6);
        Assert.Equal(50, hour.Values[^1], 6);

        // Una seconda volta non cambia niente.
        h.Prepend(avg, avg, max);
        Assert.Equal(600, h.PrependedMinutes);
    }

    [Fact]
    public void Prepend_on_empty_history_sets_last_value()
    {
        var h = new MetricHistory();
        h.Prepend([1, 2, 3], [1, 2, 3], [1, 2, 3]);
        Assert.Equal(3, h.Last);
        Assert.Equal(3, h.Range(3 * 3600).Values.Length); // passo di 1 minuto: un punto per minuto
        Assert.Equal(2, h.Range(24 * 3600).Values[0], 6); // passo di 5 minuti: la media dei tre
    }

    [Fact]
    public void Build_fills_gaps_with_zero_skips_leading_and_short_tail_gaps()
    {
        // Dati 10, 9, (buco 8-6), 5, 4 minuti prima; ultimo minuto salvato 4 minuti fa → buco finale 3 minuti, tollerato.
        int[] before = [10, 9, 5, 4];
        var starts = before.Select(Minute).ToList();
        var s = HistorySeed.Build(starts, [1, 1, 1, 1], [1.0, 2, 3, 4], [5.0, 6, 7, 8], Live);
        Assert.Equal([1.0, 2, 0, 0, 0, 3, 4], s.Avg);
        Assert.Equal([5.0, 6, 0, 0, 0, 7, 8], s.Max);
        Assert.Equal(s.Avg, s.Min);
    }

    [Fact]
    public void Build_keeps_long_tail_gap_as_zeros_up_to_live_start()
    {
        // PC spento: ultimo minuto salvato 10 minuti fa → zeri fino all'avvio, il tempo resta allineato.
        var s = HistorySeed.Build([Minute(12), Minute(11)], [1, 1], [7.0, 8], [7.0, 8], Live);
        Assert.Equal(12, s.Count);
        Assert.Equal(7, s.Avg[0]);
        Assert.All(s.Avg[2..], v => Assert.Equal(0, v));
    }

    [Fact]
    public void Build_ignores_unrecorded_and_out_of_window_points()
    {
        var s = HistorySeed.Build([Minute(5000), Minute(3), Minute(2)], [1, 0, 1], [9.0, 9, 4], [9.0, 9, 4], Live);
        Assert.Equal([4.0], s.Avg);
        Assert.Equal(0, HistorySeed.Build([], [], [], [], Live).Count);
    }

    [Fact]
    public void App_series_are_zero_where_app_was_not_among_the_most_active()
    {
        var starts = new[] { Minute(3), Minute(2), Minute(1) };
        var points = new List<AppPointDto> { new(Minute(2), 1, 12, 0, 0, 0, 0) };
        var s = HistorySeed.FromApp(points, starts, [1, 1, 1], p => p.Cpu, Live);
        Assert.Equal([0.0, 12, 0], s.Avg);
    }

    [Fact]
    public void App_history_prepend_keeps_new_apps_aligned_with_live_seconds()
    {
        var h = new AppUsageHistory();
        h.Add([new AppUsage("a", "a", null, 1, 5, 0, 0, 0)], 10);
        var seed = new MinuteSeries([3.0, 4], [3.0, 4], [3.0, 4]);
        var all = Enum.GetValues<UsageMetric>().ToDictionary(m => m, _ => seed);
        h.Prepend("b", "b", null, all, 1);
        h.MarkSeeded(2);

        Assert.Equal(130, h.SecondsCollected);
        var b = h.Range("b", UsageMetric.Cpu, 3600)!;
        Assert.Equal(3, b.Values[0], 6);
        Assert.Equal(0, b.Values[^1], 6); // b non gira da quando l'app è aperta
    }
}
