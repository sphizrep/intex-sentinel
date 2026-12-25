using IntExt.Core.Resources;
using Xunit;

namespace IntExt.Core.Tests.Resources;

public class HistoryViewportTests
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(1), "t", "t");
    private static DateTimeOffset T(int d, int h, int m = 0) => new(2026, 12, d, h, m, 0, TimeSpan.FromHours(1));

    [Fact]
    public void BucketFor_MatchesPeriodsAndGoesDownToAMinute()
    {
        Assert.Equal(300, HistoryViewport.BucketFor(TimeSpan.FromDays(1)));
        Assert.Equal(3600, HistoryViewport.BucketFor(TimeSpan.FromDays(7)));
        Assert.Equal(7200, HistoryViewport.BucketFor(TimeSpan.FromDays(14)));
        Assert.Equal(10800, HistoryViewport.BucketFor(TimeSpan.FromDays(31)));
        Assert.Equal(43200, HistoryViewport.BucketFor(TimeSpan.FromDays(92)));
        Assert.Equal(60, HistoryViewport.BucketFor(TimeSpan.FromHours(3)));
        Assert.Equal(60, HistoryViewport.BucketFor(TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void Fit_GoesFromFirstDataToNow_InsideThePeriod()
    {
        // Settimana 7-14 dicembre, dati venerdì 11 dalle 19 e sabato 12 dalle 13:20; adesso sabato 13:55.
        var from = T(7, 0);
        var to = T(14, 0);
        var points = Enumerable.Range(0, 168).Select(i => (from.AddHours(i), i is >= 4 * 24 + 19 and < 5 * 24 + 3 || i == 5 * 24 + 13)).ToList();
        var now = T(12, 13, 55);
        var fit = HistoryViewport.Fit(from, to, points, 3600, now)!.Value;
        Assert.True(fit.From < T(11, 19) && fit.From > T(11, 17));
        Assert.True(fit.To > now && fit.To < now.AddHours(2));
    }

    [Fact]
    public void Fit_PastPeriod_EndsAfterTheLastData_AndNoDataGivesNull()
    {
        var from = T(1, 0);
        var to = T(2, 0);
        var points = Enumerable.Range(0, 288).Select(i => (from.AddMinutes(5 * i), i is >= 100 and < 120)).ToList();
        var fit = HistoryViewport.Fit(from, to, points, 300, T(12, 10))!.Value;
        Assert.True(fit.From < from.AddMinutes(500) && fit.From >= from);
        Assert.True(fit.To > from.AddMinutes(600) && fit.To < from.AddMinutes(660));
        Assert.Null(HistoryViewport.Fit(from, to, points.Select(p => (p.Item1, false)).ToList(), 300, T(12, 10)));
    }

    [Fact]
    public void Clamp_KeepsAtLeastTenMinutes_InsideLimits()
    {
        var (a, b) = HistoryViewport.Clamp(T(12, 10, 0), T(12, 10, 2), T(12, 0), T(13, 0));
        Assert.Equal(TimeSpan.FromMinutes(10), b - a);
        var (c, d) = HistoryViewport.Clamp(T(12, 23, 58), T(12, 23, 59), T(12, 0), T(13, 0));
        Assert.Equal(T(13, 0), d);
        Assert.Equal(TimeSpan.FromMinutes(10), d - c);
    }

    [Fact]
    public void Request_AlignsOnLocalClock()
    {
        var (from, to, bucket) = HistoryViewport.Request(T(11, 18, 37), T(12, 14, 10), Rome);
        Assert.Equal(300, bucket);
        Assert.Equal(T(11, 18, 35), from);
        Assert.True(to >= T(12, 14, 10) && (to - from).TotalSeconds % bucket == 0);
        Assert.Equal(T(12, 3), HistoryViewport.AlignDown(T(12, 5, 30), 10800, Rome));
    }
}
