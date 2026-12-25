using IntExt.Core;

namespace IntExt.Core.Tests;

public class MetricHistoryTests
{
    [Fact]
    public void Short_range_returns_last_seconds_as_they_are()
    {
        var h = new MetricHistory();
        for (var i = 1; i <= 100; i++) h.Add(i);

        var r = h.Range(60);
        Assert.Equal(60, r.Capacity);
        Assert.Equal(60, r.Values.Length);
        Assert.Equal(41, r.Values[0]);
        Assert.Equal(100, r.Values[^1]);
        Assert.Equal(100, h.Last);
    }

    [Fact]
    public void Partial_history_keeps_full_capacity()
    {
        var h = new MetricHistory();
        for (var i = 0; i < 10; i++) h.Add(5);

        var r = h.Range(300);
        Assert.Equal(300, r.Capacity);
        Assert.Equal(10, r.Values.Length);
    }

    [Fact]
    public void Long_fine_range_uses_round_step_with_min_and_max()
    {
        var h = new MetricHistory();
        for (var i = 0; i < 900; i++) h.Add(i % 5 == 0 ? 10 : 0); // in ogni gruppo da 5 s: un picco da 10, media 2

        var r = h.Range(900, maxPoints: 300);
        Assert.Equal(5, r.StepSeconds);
        Assert.Equal(180, r.Capacity);
        Assert.Equal(180, r.Values.Length);
        Assert.True(r.HasBand);
        Assert.All(r.Values, v => Assert.Equal(2, v, 6));
        Assert.All(r.Max!, v => Assert.Equal(10, v));
        Assert.All(r.Min!, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Groups_stay_fixed_in_time_as_samples_arrive()
    {
        var h = new MetricHistory();
        for (var i = 0; i < 30; i++) h.Add(i < 15 ? 0 : 100); // 1 h → un punto ogni 15 s
        var before = h.Range(3600);
        Assert.Equal(15, before.StepSeconds);
        Assert.Equal(new double[] { 0, 100 }, before.Values);

        h.Add(100); // nuovo gruppo appena iniziato: i due vecchi non cambiano
        var after = h.Range(3600);
        Assert.Equal(new double[] { 0, 100, 100 }, after.Values);
        Assert.Equal(240, after.Capacity);
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(300, 1)]
    [InlineData(900, 5)]
    [InlineData(3600, 15)]
    [InlineData(4 * 3600, 60)]
    [InlineData(24 * 3600, 300)]
    public void Step_grows_with_the_range(int seconds, int step) => Assert.Equal(step, SampleSteps.For(seconds));

    [Fact]
    public void Day_range_groups_minutes_in_five()
    {
        var h = new MetricHistory();
        for (var m = 0; m < 20; m++)
            for (var s = 0; s < 60; s++) h.Add(m == 7 && s == 0 ? 100 : m);

        var r = h.Range(24 * 3600);
        Assert.Equal(300, r.StepSeconds);
        Assert.Equal(288, r.Capacity);
        Assert.Equal(4, r.Values.Length);
        Assert.Equal(2, r.Values[0], 6); // minuti 0-4
        Assert.Equal(100, r.Max![1]); // il picco di un secondo nel minuto 7 resta visibile
    }

    [Fact]
    public void Ranges_over_one_hour_use_minute_averages()
    {
        var h = new MetricHistory();
        for (var m = 0; m < 120; m++)
            for (var s = 0; s < 60; s++) h.Add(m);

        var r = h.Range(4 * 3600, maxPoints: 300);
        Assert.Equal(240, r.Capacity);
        Assert.Equal(120, r.Values.Length);
        Assert.Equal(0, r.Values[0]);
        Assert.Equal(119, r.Values[^1]);
    }

    [Fact]
    public void Stats_cover_the_requested_range()
    {
        var h = new MetricHistory();
        Assert.Null(h.Stats(60));
        for (var i = 1; i <= 120; i++) h.Add(i);

        var s = h.Stats(60)!.Value;
        Assert.Equal(61, s.Min);
        Assert.Equal(120, s.Max);
        Assert.Equal(90.5, s.Average, 6);

        // Oltre l'ora: dai minuti completi, con il vero minimo e il vero picco.
        var day = h.Stats(24 * 3600)!.Value;
        Assert.Equal(1, day.Min);
        Assert.Equal(120, day.Max);
    }

    [Fact]
    public void Long_range_stats_fall_back_to_seconds_before_first_minute()
    {
        var h = new MetricHistory();
        h.Add(3); h.Add(7);
        var s = h.Stats(4 * 3600)!.Value;
        Assert.Equal(3, s.Min);
        Assert.Equal(7, s.Max);
    }
}
