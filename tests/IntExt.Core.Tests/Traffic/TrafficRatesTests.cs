using IntExt.Core.Traffic;

namespace IntExt.Core.Tests.Traffic;

public class TrafficRatesTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Parse("2026-12-08T16:00:00Z");

    [Fact]
    public void Computes_rates_per_program_and_totals()
    {
        var r = new TrafficRates(10);
        r.Add([new("a", "chrome.exe", 1000, 5000), new("b", "app.exe", 0, 0)], T0);
        r.Add([new("a", "chrome.exe", 3000, 9000), new("b", "app.exe", 200, 400)], T0.AddSeconds(2));

        Assert.Equal([1000.0], r.ProgramHistory("chrome.exe").Sent);
        Assert.Equal([2000.0], r.ProgramHistory("chrome.exe").Received);
        Assert.Equal([1100.0], r.TotalSent.ToArray());
        Assert.Equal([2200.0], r.TotalReceived.ToArray());
        Assert.Equal((3000L, 9000L), r.Totals["chrome.exe"]);
        Assert.Equal(["chrome.exe", "app.exe"], r.TopPrograms(5));
    }

    [Fact]
    public void Closed_connections_do_not_produce_negative_rates()
    {
        var r = new TrafficRates(10);
        r.Add([new("a", "x.exe", 1000, 1000)], T0);
        r.Add([], T0.AddSeconds(2));
        r.Add([new("a", "x.exe", 10, 10)], T0.AddSeconds(4)); // stessa chiave, connessione nuova
        Assert.All(r.ProgramHistory("x.exe").Sent, v => Assert.True(v >= 0));
        Assert.Equal(5.0, r.ProgramHistory("x.exe").Sent[^1]);
    }

    [Fact]
    public void Ignores_unavailable_counters()
    {
        var r = new TrafficRates(10);
        r.Add([new("a", "x.exe", -1, -1)], T0);
        r.Add([new("a", "x.exe", -1, -1)], T0.AddSeconds(2));
        Assert.Equal([0.0], r.TotalSent.ToArray());
        Assert.Empty(r.TopPrograms(5));
    }
}
