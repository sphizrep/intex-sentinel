using IntExt.Core;

namespace IntExt.Core.Tests;

public class HistorySpansTests
{
    private static readonly DateTime Saturday = new(2026, 12, 12);

    [Fact]
    public void Only_the_five_long_periods_exist()
    {
        Assert.Equal(["1 giorno", "1 settimana", "2 settimane", "1 mese", "3 mesi"], HistorySpans.All.Select(HistorySpans.Label));
        Assert.Equal([1, 7, 14, 30, 90], HistorySpans.All.Select(HistorySpans.Days));
    }

    [Theory]
    [InlineData(HistorySpan.Day, "2026-12-12", "2026-12-13")]
    [InlineData(HistorySpan.Week, "2026-12-07", "2026-12-14")]
    [InlineData(HistorySpan.TwoWeeks, "2026-11-30", "2026-12-14")]
    [InlineData(HistorySpan.Month, "2026-12-01", "2027-01-01")]
    [InlineData(HistorySpan.ThreeMonths, "2026-10-01", "2027-01-01")]
    public void Calendar_range_contains_the_chosen_day(HistorySpan span, string start, string end)
    {
        var (s, e) = HistorySpans.Range(span, Saturday, rolling: false, now: Saturday);
        Assert.Equal(DateTime.Parse(start), s);
        Assert.Equal(DateTime.Parse(end), e);
        Assert.True(s <= Saturday && Saturday < e);
        Assert.True((e - s).TotalDays <= 92);
    }

    [Fact]
    public void Calendar_move_steps_by_a_whole_period()
    {
        Assert.Equal(new DateTime(2026, 11, 28), HistorySpans.Move(HistorySpan.TwoWeeks, Saturday, -1, false, Saturday));
        Assert.Equal(new DateTime(2026, 9, 12), HistorySpans.Move(HistorySpan.ThreeMonths, Saturday, -1, false, Saturday));
        var (s, _) = HistorySpans.Range(HistorySpan.TwoWeeks, HistorySpans.Move(HistorySpan.TwoWeeks, Saturday, -1, false, Saturday), false, Saturday);
        Assert.Equal(new DateTime(2026, 11, 16), s);
    }

    private static readonly DateTime Now = new(2026, 12, 14, 17, 45, 30);

    [Fact]
    public void Real_intervals_are_on_by_default()
    {
        Assert.True(HistorySpans.Rolling);
    }

    [Theory]
    [InlineData(HistorySpan.Day, 1)]
    [InlineData(HistorySpan.Week, 7)]
    [InlineData(HistorySpan.TwoWeeks, 14)]
    [InlineData(HistorySpan.Month, 30)]
    [InlineData(HistorySpan.ThreeMonths, 90)]
    public void Real_interval_ends_now_and_lasts_the_whole_period(HistorySpan span, int days)
    {
        var (s, e) = HistorySpans.Range(span, Now.Date, rolling: true, now: Now);
        Assert.Equal(new DateTime(2026, 12, 14, 17, 46, 0), e); // il minuto in corso è compreso
        Assert.True(e > Now);
        Assert.Equal(new DateTime(2026, 12, 14, 17, 0, 0).AddDays(-days), s); // inizio all'ora intera
        Assert.True((e - s).TotalDays >= days && (e - s).TotalDays < days + 1 / 24.0);
        // "1 settimana" di lunedì sera comprende anche la settimana prima, non solo il lunedì.
        Assert.True(s < new DateTime(2026, 12, 14));
    }

    [Fact]
    public void Real_interval_week_is_last_seven_days_not_the_week_started_today()
    {
        var (s, _) = HistorySpans.Range(HistorySpan.Week, Now.Date, rolling: true, now: Now);
        var (cs, _) = HistorySpans.Range(HistorySpan.Week, Now.Date, rolling: false, now: Now);
        Assert.Equal(new DateTime(2026, 12, 7, 17, 0, 0), s);
        Assert.Equal(new DateTime(2026, 12, 14), cs); // lunedì: la settimana di calendario è appena cominciata
    }

    [Fact]
    public void Real_intervals_move_back_by_whole_periods_without_gaps_and_never_past_now()
    {
        var (s0, _) = HistorySpans.Range(HistorySpan.Week, Now.Date, true, Now);
        var back = HistorySpans.Move(HistorySpan.Week, Now.Date, -1, true, Now.Date);
        var (s1, e1) = HistorySpans.Range(HistorySpan.Week, back, true, Now);
        Assert.True(e1 >= s0 && e1 - s0 < TimeSpan.FromHours(1)); // nessun buco: la settimana prima arriva dove comincia questa
        Assert.True((e1 - s1).TotalDays >= 7);
        Assert.Equal(Now.Date, HistorySpans.Move(HistorySpan.Week, Now.Date, 1, true, Now.Date));
        Assert.Equal(Now.Date, HistorySpans.Move(HistorySpan.Month, back, 1, true, Now.Date));
    }

    [Fact]
    public void Real_interval_titles()
    {
        var (s, e) = HistorySpans.Range(HistorySpan.Week, Now.Date, true, Now);
        Assert.Equal("ultimi 7 giorni · da lun 7 dic 17:00", HistorySpans.Title(HistorySpan.Week, s, e, true, Now));
        var (ps, pe) = HistorySpans.Range(HistorySpan.Day, Now.Date.AddDays(-1), true, Now);
        Assert.Equal("sab 12 dic 17:00 – dom 13 dic 17:46", HistorySpans.Title(HistorySpan.Day, ps, pe, true, Now));
        Assert.Equal("ultime 24 ore", HistorySpans.RollingLabel(HistorySpan.Day));
    }

    [Fact]
    public void Since_looks_back_from_now_in_both_modes()
    {
        var now = new DateTimeOffset(Now, TimeZoneInfo.Local.GetUtcOffset(Now));
        Assert.Equal(now.AddDays(-30), HistorySpans.Since(HistorySpan.Month, now, rolling: true));
        Assert.Equal(new DateTime(2026, 12, 1), HistorySpans.Since(HistorySpan.Month, now, rolling: false).LocalDateTime);
        Assert.Equal(new DateTime(2026, 12, 14), HistorySpans.Since(HistorySpan.Week, now, rolling: false).LocalDateTime);
        Assert.Equal("ultimi 30 giorni", HistorySpans.SinceLabel(HistorySpan.Month, now, true));
        Assert.Equal("da martedì 1 dicembre", HistorySpans.SinceLabel(HistorySpan.Month, now, false));
    }

    [Theory]
    [InlineData("day", HistorySpan.Day)]
    [InlineData("week", HistorySpan.Week)]
    [InlineData("2weeks", HistorySpan.TwoWeeks)]
    [InlineData("month", HistorySpan.Month)]
    [InlineData("3months", HistorySpan.ThreeMonths)]
    [InlineData("1h", HistorySpan.Day)]
    [InlineData(null, HistorySpan.Day)]
    public void Saved_keys_round_trip_and_unknown_ones_fall_back_to_a_day(string? key, HistorySpan expected)
    {
        Assert.Equal(expected, HistorySpans.Parse(key));
        Assert.Equal(expected, HistorySpans.Parse(HistorySpans.Key(expected)));
    }
}
