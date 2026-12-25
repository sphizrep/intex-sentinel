using IntExt.Core.Tables;

namespace IntExt.Core.Tests;

public class ColumnFiltersTests
{
    private static readonly Dictionary<string, (string?, bool)> Firefox = new()
    {
        ["Program"] = ("firefox.exe", false),
        ["ProcessId"] = ("4120", true),
        ["RemoteAddress"] = ("192.168.1.20", false),
        ["RemotePort"] = ("443", true),
    };

    private static ColumnFilterResult Run(params ColumnRule[] rules) => new ColumnFilters(rules).Evaluate(c => Firefox[c]);

    [Fact]
    public void Terms_SplitOnCommaAndSemicolon_TrimAndDropEmpty()
    {
        Assert.Equal(["a", "b c", "d"], ColumnFilters.Terms(" a, b c ;; d ,"));
        Assert.Empty(ColumnFilters.Terms("   "));
        Assert.Empty(ColumnFilters.Terms(null));
    }

    [Fact]
    public void NoRules_EverythingVisible_NothingHighlighted()
    {
        Assert.Equal(new ColumnFilterResult(true, false), Run());
        Assert.Equal(0, new ColumnFilters([new ColumnRule { Column = "Program" }]).ActiveColumns);
    }

    [Fact]
    public void Include_TextMatchesByPart_IgnoringCase_AnyOfTheValues()
    {
        Assert.True(Run(new ColumnRule { Column = "Program", Include = "chrome, FIRE" }).Visible);
        Assert.False(Run(new ColumnRule { Column = "Program", Include = "chrome, edge" }).Visible);
    }

    [Fact]
    public void NumericColumns_NeedTheExactValue()
    {
        Assert.False(Run(new ColumnRule { Column = "RemotePort", Include = "44" }).Visible);
        Assert.True(Run(new ColumnRule { Column = "RemotePort", Include = "80, 443" }).Visible);
        Assert.True(Run(new ColumnRule { Column = "ProcessId", Exclude = "412" }).Visible);
        Assert.False(Run(new ColumnRule { Column = "ProcessId", Exclude = "4120" }).Visible);
    }

    [Fact]
    public void Exclude_HidesMatchingRows()
    {
        Assert.False(Run(new ColumnRule { Column = "RemoteAddress", Exclude = "192.168." }).Visible);
        Assert.True(Run(new ColumnRule { Column = "RemoteAddress", Exclude = "10.0." }).Visible);
    }

    [Fact]
    public void Wildcards_StartAndEnd()
    {
        Assert.True(Run(new ColumnRule { Column = "RemoteAddress", Include = "192.168.*" }).Visible);
        Assert.False(Run(new ColumnRule { Column = "RemoteAddress", Include = "168.*" }).Visible);
        Assert.True(Run(new ColumnRule { Column = "Program", Include = "*.exe" }).Visible);
        Assert.False(Run(new ColumnRule { Column = "Program", Include = "*fire" }).Visible);
        Assert.True(Run(new ColumnRule { Column = "RemotePort", Include = "44*" }).Visible);
        Assert.True(Run(new ColumnRule { Column = "Program", Include = "*" }).Visible is false);
    }

    [Fact]
    public void RulesOnDifferentColumns_MustAllHold()
    {
        Assert.True(Run(new ColumnRule { Column = "Program", Include = "firefox" }, new ColumnRule { Column = "RemotePort", Include = "443" }).Visible);
        Assert.False(Run(new ColumnRule { Column = "Program", Include = "firefox" }, new ColumnRule { Column = "RemotePort", Include = "80" }).Visible);
    }

    [Fact]
    public void Highlight_ColoursWithoutHiding()
    {
        var hit = Run(new ColumnRule { Column = "RemotePort", Highlight = "443" });
        Assert.Equal(new ColumnFilterResult(true, true), hit);
        var miss = Run(new ColumnRule { Column = "RemotePort", Highlight = "22" });
        Assert.Equal(new ColumnFilterResult(true, false), miss);
    }

    [Fact]
    public void HiddenRows_AreNotHighlighted_AndFlagsDescribeTheSet()
    {
        var set = new ColumnFilters([new ColumnRule { Column = "Program", Exclude = "firefox", Highlight = "fire" }]);
        Assert.Equal(new ColumnFilterResult(false, false), set.Evaluate(c => Firefox[c]));
        Assert.True(set.HasHighlights);
        Assert.True(set.HidesRows);
        Assert.Equal(1, set.ActiveColumns);
        Assert.False(new ColumnFilters([new ColumnRule { Column = "Program", Highlight = "x" }]).HidesRows);
    }
}
