using IntExt.Core;

namespace IntExt.Core.Tests;

public class HistoryAnchorTests
{
    private static readonly DateTime Saturday = new(2026, 12, 26);
    private static readonly DateTime Sunday = new(2026, 12, 27);

    [Fact]
    public void A_page_never_browsed_follows_the_current_day_past_midnight()
    {
        var anchor = new HistoryAnchor();
        Assert.True(anchor.FollowsToday);
        Assert.Equal(Saturday, anchor.DayAt(Saturday.AddHours(23)));
        Assert.Equal(Sunday, anchor.DayAt(Sunday.AddMinutes(14)));

        // Il difetto: alle 00:14 di domenica «1 giorno» finiva alle 00:15 di sabato, con tutto a zero.
        var now = Sunday.AddMinutes(14);
        var (start, end) = HistorySpans.Range(HistorySpan.Day, anchor.DayAt(now), rolling: true, now);
        Assert.Equal(Sunday.AddMinutes(15), end);
        Assert.Equal(Saturday, start);
        var (calendarStart, _) = HistorySpans.Range(HistorySpan.Day, anchor.DayAt(now), rolling: false, now);
        Assert.Equal(Sunday, calendarStart);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Browsing_back_keeps_the_chosen_day_and_forward_returns_to_today(bool rolling)
    {
        var anchor = new HistoryAnchor();
        anchor.Move(HistorySpan.Week, -1, rolling, Saturday);
        Assert.False(anchor.FollowsToday);
        Assert.Equal(Saturday.AddDays(-7), anchor.DayAt(Saturday));
        // Chi ha scelto un giorno passato resta lì anche dopo la mezzanotte.
        Assert.Equal(Saturday.AddDays(-7), anchor.DayAt(Sunday));

        anchor.Move(HistorySpan.Week, 1, rolling, Saturday);
        Assert.True(anchor.FollowsToday);
        Assert.Equal(Sunday, anchor.DayAt(Sunday));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Forward_never_goes_past_today(bool rolling)
    {
        var anchor = new HistoryAnchor();
        anchor.Move(HistorySpan.Month, 1, rolling, Saturday);
        Assert.True(anchor.FollowsToday);
        Assert.Equal(Saturday, anchor.DayAt(Saturday));
    }

    [Fact]
    public void A_calendar_month_reached_again_from_a_shorter_month_follows_today()
    {
        // 31 marzo, un mese indietro = 28 febbraio, un mese avanti = 28 marzo: è di nuovo il mese in corso.
        var today = new DateTime(2027, 3, 31);
        var anchor = new HistoryAnchor();
        anchor.Move(HistorySpan.Month, -1, rolling: false, today);
        Assert.Equal(new DateTime(2027, 2, 28), anchor.DayAt(today));
        anchor.Move(HistorySpan.Month, 1, rolling: false, today);
        Assert.True(anchor.FollowsToday);
        Assert.Equal(new DateTime(2027, 4, 1), anchor.DayAt(new DateTime(2027, 4, 1, 0, 5, 0)));
    }

    [Fact]
    public void Today_returns_to_following_the_current_day()
    {
        var anchor = new HistoryAnchor();
        anchor.Move(HistorySpan.Day, -1, rolling: true, Saturday);
        Assert.Equal(Saturday.AddDays(-1), anchor.DayAt(Saturday));
        anchor.Today();
        Assert.True(anchor.FollowsToday);
        Assert.Equal(Sunday, anchor.DayAt(Sunday));
    }

    [Fact]
    public void A_detail_window_opened_on_today_follows_today_and_one_opened_on_a_past_day_stays_there()
    {
        Assert.True(new HistoryAnchor(Saturday, Saturday).FollowsToday);
        var past = new HistoryAnchor(Saturday.AddDays(-3), Saturday);
        Assert.False(past.FollowsToday);
        Assert.Equal(Saturday.AddDays(-3), past.DayAt(Sunday));
    }
}
