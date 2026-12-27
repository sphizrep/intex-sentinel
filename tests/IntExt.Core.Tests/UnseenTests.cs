using IntExt.Core.Alerts;

namespace IntExt.Core.Tests;

/// <summary>Pallini rossi di Rete e Sistema: i nuovi avvisi si contano dall'ultimo visto, non dall'ora del PC.</summary>
public class UnseenTests
{
    private sealed record Row(DateTimeOffset Time, string Title);

    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 17, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Everything_is_new_until_something_has_been_seen()
    {
        Assert.Equal(0, Unseen.Count<Row>(null, null));
        Assert.Equal(0, Unseen.Count<Row>([], null));
        Assert.Equal(2, Unseen.Count([new Row(T0.AddMinutes(1), "b"), new Row(T0, "a")], null));
    }

    [Fact]
    public void Only_the_alerts_above_the_last_seen_one_are_new()
    {
        var seen = new Row(T0, "a");
        var list = new List<Row> { seen };
        Assert.Equal(0, Unseen.Count(list, seen));
        list.Insert(0, new Row(T0.AddMinutes(5), "b"));
        list.Insert(0, new Row(T0.AddMinutes(9), "c"));
        Assert.Equal(2, Unseen.Count(list, seen));
    }

    [Fact]
    public void An_alert_stamped_earlier_than_the_last_seen_one_is_still_new()
    {
        // L'orologio del PC è stato portato indietro di un'ora dopo aver guardato gli avvisi.
        var seen = new Row(T0, "visto alle 17:00");
        var list = new List<Row> { seen };
        list.Insert(0, new Row(T0.AddMinutes(-55), "arrivato dopo, ma con l'ora corretta"));
        Assert.Equal(1, Unseen.Count(list, seen));
    }

    [Fact]
    public void Two_alerts_with_the_same_words_and_time_are_still_two_alerts()
    {
        var seen = new Row(T0, "a");
        var twin = new Row(T0, "a");
        Assert.Equal(1, Unseen.Count([twin, seen], seen));
    }

    [Fact]
    public void If_the_seen_alert_has_left_the_list_all_the_alerts_are_new()
    {
        var gone = new Row(T0, "a");
        Assert.Equal(2, Unseen.Count([new Row(T0.AddMinutes(2), "c"), new Row(T0.AddMinutes(1), "b")], gone));
    }
}
