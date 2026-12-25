using IntExt.Core.Connections;

namespace IntExt.Core.Tests;

public class ExclusionListTests
{
    [Fact]
    public void Add_accepts_several_addresses_and_skips_duplicates()
    {
        var list = new List<ExclusionEntry>();
        Assert.Equal(3, ExclusionList.Add(list, "127.0.0.1, ::1; 10.0.0.0/8"));
        Assert.Equal(0, ExclusionList.Add(list, "127.0.0.1"));
        Assert.Equal(["127.0.0.1", "::1", "10.0.0.0/8"], list.Select(e => e.Pattern));
    }

    [Fact]
    public void Add_reenables_disabled_entry()
    {
        var list = new List<ExclusionEntry> { new() { Pattern = "8.8.8.8", Enabled = false } };
        Assert.Equal(1, ExclusionList.Add(list, "8.8.8.8"));
        Assert.True(list.Single().Enabled);
    }

    [Fact]
    public void Disabled_entries_do_not_filter()
    {
        var list = ExclusionList.FromLegacy("127.0.0.1, 192.168.");
        list[1].Enabled = false;
        var filter = new ConnectionFilter([], ExclusionList.EnabledPatterns(list));
        Assert.False(filter.Allows("TCP", "ESTABLISHED", "127.0.0.1"));
        Assert.True(filter.Allows("TCP", "ESTABLISHED", "192.168.1.5"));
    }
}
