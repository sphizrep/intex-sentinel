using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class TrayPanelItemsTests
{
    [Fact]
    public void Default_is_known_and_within_max()
    {
        Assert.All(TrayPanelItems.Default, id => Assert.True(TrayPanelItems.IsKnown(id)));
        Assert.True(TrayPanelItems.Default.Count <= TrayPanelItems.Max);
        Assert.Equal(TrayPanelItems.All.Count, TrayPanelItems.All.Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public void Effective_cleans_and_falls_back_to_default()
    {
        Assert.Equal(TrayPanelItems.Default, TrayPanelItems.Effective(null));
        Assert.Equal(TrayPanelItems.Default, TrayPanelItems.Effective(["pippo"]));
        Assert.Equal(["sys.cpu", "net.now"], TrayPanelItems.Effective(["sys.cpu", "pippo", "sys.cpu", "net.now"]));
        var many = TrayPanelItems.All.Select(i => i.Id).ToList();
        Assert.Equal(TrayPanelItems.Max, TrayPanelItems.Effective(many).Count);
    }

    [Fact]
    public void Toggle_respects_max_and_keeps_one()
    {
        Assert.Null(TrayPanelItems.Toggle(TrayPanelItems.Default, "sys.disk", on: true)); // già 6
        var fewer = TrayPanelItems.Toggle(TrayPanelItems.Default, "sys.temp", on: false)!;
        Assert.DoesNotContain("sys.temp", fewer);
        var more = TrayPanelItems.Toggle(fewer, "sys.disk", on: true)!;
        Assert.Equal("sys.disk", more[^1]);
        Assert.Null(TrayPanelItems.Toggle(["sys.cpu"], "sys.cpu", on: false));
    }
}
