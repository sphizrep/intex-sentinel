using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class TabRowResetTests
{
    private static readonly string[] Res = ["NavSystem", "NavCpu", "NavGpu"];

    [Fact]
    public void Reset_touches_only_the_tabs_of_that_row()
    {
        var names = new Dictionary<string, string> { ["NavVetted"] = "Quarantena", ["NavCpu"] = "CPU" };
        var origins = new Dictionary<string, string> { ["NavVetted"] = "Destinazioni vagliate", ["NavCpu"] = "Processore" };
        var hidden = new List<string> { "NavGpu", "NavStartup" };
        var order = new Dictionary<string, List<string>> { ["ResTabs"] = ["NavGpu", "NavCpu", "NavSystem"], ["SysTabs"] = ["NavDisks"] };

        Assert.True(TabRowReset.HasCustom(names, hidden, order, "ResTabs", Res));
        Assert.True(TabRowReset.Apply(names, origins, hidden, order, "ResTabs", Res));

        Assert.Equal("Quarantena", names["NavVetted"]);
        Assert.Equal("Destinazioni vagliate", origins["NavVetted"]);
        Assert.False(names.ContainsKey("NavCpu"));
        Assert.False(origins.ContainsKey("NavCpu"));
        Assert.Equal(["NavStartup"], hidden);
        Assert.False(order.ContainsKey("ResTabs"));
        Assert.True(order.ContainsKey("SysTabs"));
        Assert.False(TabRowReset.HasCustom(names, hidden, order, "ResTabs", Res));
        Assert.False(TabRowReset.Apply(names, origins, hidden, order, "ResTabs", Res));
    }

    [Fact]
    public void Last_visible_tab_of_a_row_cannot_be_hidden()
    {
        var hidden = new List<string>();
        Assert.True(TabRowReset.SetVisible(hidden, Res, "NavGpu", false));
        Assert.False(TabRowReset.SetVisible(hidden, Res, "NavGpu", false));
        Assert.True(TabRowReset.SetVisible(hidden, Res, "NavCpu", false));
        Assert.False(TabRowReset.SetVisible(hidden, Res, "NavSystem", false));
        Assert.Equal(["NavGpu", "NavCpu"], hidden);
        Assert.True(TabRowReset.SetVisible(hidden, Res, "NavGpu", true));
        Assert.False(TabRowReset.SetVisible(hidden, Res, "NavGpu", true));
        Assert.Equal(["NavCpu"], hidden);
    }

    [Fact]
    public void Unknown_tab_is_never_hidden()
    {
        var hidden = new List<string>();
        Assert.False(TabRowReset.SetVisible(hidden, Res, "NavNope", false));
        Assert.Empty(hidden);
    }
}
