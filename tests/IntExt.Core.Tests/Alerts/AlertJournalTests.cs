using IntExt.Core.Alerts;

namespace IntExt.Core.Tests.Alerts;

public class AlertJournalTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.Now.AddHours(-2);

    [Fact]
    public void Newest_first_and_no_duplicates_by_key()
    {
        var j = new AlertJournal();
        Assert.NotNull(j.Add(T0, AlertCategory.Blacklist, "a", "x", key: "alert-1"));
        Assert.NotNull(j.Add(T0.AddMinutes(5), AlertCategory.Traffic, "b", "y"));
        Assert.Null(j.Add(T0.AddMinutes(9), AlertCategory.Blacklist, "a", "x", key: "alert-1"));
        Assert.NotNull(j.Add(T0.AddMinutes(1), AlertCategory.Sensor, "c", "z"));
        Assert.Equal(["b", "c", "a"], j.Entries.Select(e => e.Title));
    }

    [Fact]
    public void Old_entries_are_pruned_after_90_days()
    {
        var j = new AlertJournal();
        j.Add(DateTimeOffset.Now.AddDays(-91), AlertCategory.Disk, "old", "");
        j.Add(DateTimeOffset.Now.AddDays(-1), AlertCategory.Disk, "new", "");
        Assert.Equal(["new"], j.Entries.Select(e => e.Title));
    }

    [Fact]
    public void Repeated_events_of_the_same_group_close_in_time_become_one_row()
    {
        var j = new AlertJournal();
        for (var i = 0; i < 5; i++) j.Add(T0.AddMinutes(i * 7), AlertCategory.Wifi, "Cambio di access point", "", group: "wifi.ap");
        j.Add(T0.AddMinutes(40), AlertCategory.Traffic, "Traffico", "");
        j.Add(T0.AddMinutes(41), AlertCategory.Wifi, "Cambio di access point", "", group: "wifi.ap");
        var rows = AlertJournal.Grouped(j.Entries);
        Assert.Equal(3, rows.Count);
        Assert.Equal(1, rows[0].Count); // dopo il traffico: riga a parte
        Assert.Equal(5, rows[2].Count);
        Assert.Equal(T0, rows[2].First);
        Assert.StartsWith("5 volte:", rows[2].Title);
    }

    [Fact]
    public void Count_since_counts_only_newer_entries()
    {
        var j = new AlertJournal();
        j.Add(T0, AlertCategory.Quota, "a", "");
        j.Add(T0.AddMinutes(10), AlertCategory.Quota, "b", "");
        Assert.Equal(1, j.CountSince(T0.AddMinutes(1)));
        Assert.Equal(2, j.CountSince(DateTimeOffset.MinValue));
    }

    [Fact]
    public void Save_and_load_round_trip()
    {
        var path = Path.Combine(Path.GetTempPath(), $"alerts-{Guid.NewGuid():N}.json");
        try
        {
            var j = new AlertJournal();
            j.Add(T0, AlertCategory.HomeNetwork, "Nuovo dispositivo", "Laptop", key: "lan-1", address: "192.168.1.9");
            j.Save(path);
            var loaded = AlertJournal.Load(path);
            var e = Assert.Single(loaded.Entries);
            Assert.Equal(AlertCategory.HomeNetwork, e.Category);
            Assert.Equal("192.168.1.9", e.Address);
            Assert.Null(loaded.Add(T0, AlertCategory.HomeNetwork, "x", "", key: "lan-1"));
            Assert.Equal(2, loaded.Add(T0, AlertCategory.Disk, "y", "")!.Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Broken_file_gives_an_empty_journal()
    {
        var path = Path.Combine(Path.GetTempPath(), $"alerts-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ not json");
        try
        {
            Assert.Empty(AlertJournal.Load(path).Entries);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
