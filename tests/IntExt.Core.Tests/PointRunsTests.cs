using IntExt.Core.Charts;
using Xunit;

namespace IntExt.Core.Tests;

/// <summary>
/// Che cosa unisce con una linea un grafico a punti nel tempo. Nella 1.3.0 due gruppi di ping lontani dodici giorni erano
/// uniti da una linea con la sua fascia: sembrava una latenza salita piano per due settimane.
/// </summary>
public class PointRunsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset[] At(params double[] minutes) => minutes.Select(m => Start.AddMinutes(m)).ToArray();

    private static double?[] Answered(int count) => Enumerable.Repeat<double?>(12, count).ToArray();

    private static string Text(List<List<int>> runs) => string.Join(" | ", runs.Select(r => string.Join(",", r)));

    [Fact]
    public void Tests_at_a_regular_pace_make_one_run()
    {
        var times = At(0, 30, 60, 90, 120);
        Assert.Equal("0,1,2,3,4", Text(PointRuns.Split(times, Answered(5))));
    }

    [Fact]
    public void Two_groups_days_apart_are_not_joined()
    {
        const double day = 24 * 60;
        var times = At(0, 2, 5, 12 * day, 12 * day + 3, 12 * day + 4, 12 * day + 9);
        Assert.Equal("0,1,2 | 3,4,5,6", Text(PointRuns.Split(times, Answered(7))));
    }

    [Fact]
    public void A_test_without_answer_still_breaks_the_run()
    {
        var times = At(0, 30, 60, 90);
        Assert.Equal("0,1 | 3", Text(PointRuns.Split(times, [10, 11, null, 12])));
    }

    [Fact]
    public void A_pause_within_eight_usual_steps_is_joined_and_a_longer_one_is_not()
    {
        Assert.Equal("0,1,2,3", Text(PointRuns.Split(At(0, 5, 10, 50), Answered(4))));
        Assert.Equal("0,1,2 | 3", Text(PointRuns.Split(At(0, 5, 10, 51), Answered(4))));
    }

    [Fact]
    public void Two_tests_alone_are_always_joined()
    {
        Assert.Equal("0,1", Text(PointRuns.Split(At(0, 20000), Answered(2))));
    }

    [Fact]
    public void Two_tests_made_one_after_the_other_do_not_break_a_regular_series()
    {
        Assert.Equal("0,1,2,3,4,5", Text(PointRuns.Split(At(0, 5, 10, 10.1, 15, 20), Answered(6))));
    }

    [Fact]
    public void A_slower_series_after_many_close_tests_keeps_its_line()
    {
        var times = At(0, 0.2, 0.4, 0.6, 0.8, 1.0, 1.2, 6.2, 11.2, 16.2);
        Assert.Equal("0,1,2,3,4,5,6 | 7,8,9", Text(PointRuns.Split(times, Answered(10))));
    }

    [Fact]
    public void A_single_test_between_two_long_pauses_stays_alone()
    {
        const double day = 24 * 60;
        var times = At(0, 3, 6, 6 * day, 12 * day, 12 * day + 3, 12 * day + 6);
        Assert.Equal("0,1,2 | 3 | 4,5,6", Text(PointRuns.Split(times, Answered(7))));
    }

    [Fact]
    public void A_test_without_answer_right_after_a_long_pause_does_not_join_the_two_sides()
    {
        const double day = 24 * 60;
        var times = At(0, 3, 6, 12 * day, 12 * day + 3, 12 * day + 6);
        Assert.Equal("0,1,2 | 4,5", Text(PointRuns.Split(times, [10, 11, 12, null, 13, 14])));
    }

    [Fact]
    public void Three_tests_with_one_far_away_leave_it_alone()
    {
        Assert.Equal("0,1 | 2", Text(PointRuns.Split(At(0, 5, 17280), Answered(3))));
    }

    [Fact]
    public void Arrays_of_different_length_stop_at_the_shorter_one()
    {
        Assert.Equal("0,1", Text(PointRuns.Split(At(0, 5, 10), Answered(2))));
        Assert.Empty(PointRuns.Split([], []));
    }

    [Fact]
    public void A_long_pause_between_two_groups_is_a_gap_to_bridge()
    {
        const double day = 24 * 60;
        var times = At(0, 2, 5, 12 * day, 12 * day + 3, 12 * day + 4, 20 * day, 20 * day + 2, 20 * day + 5);
        Assert.Equal([(2, 3), (5, 6)], PointRuns.Pauses(times, Answered(9)));
    }

    [Fact]
    public void A_test_without_answer_is_not_a_gap_to_bridge()
    {
        Assert.Empty(PointRuns.Pauses(At(0, 30, 60, 90), [10, 11, null, 12]));
        // Pausa lunga, ma con una prova senza risposta subito prima: lì la linea era già caduta, il vuoto resta vuoto.
        const double day = 24 * 60;
        Assert.Empty(PointRuns.Pauses(At(0, 2, 5, 7, 12 * day, 12 * day + 3, 12 * day + 4), [10, 11, 12, null, 12, 11, 10]));
    }

    [Fact]
    public void A_regular_series_has_no_gaps_to_bridge()
    {
        Assert.Empty(PointRuns.Pauses(At(0, 30, 60, 90, 120), Answered(5)));
        Assert.Empty(PointRuns.Pauses(At(0, 20000), Answered(2)));
    }
}
