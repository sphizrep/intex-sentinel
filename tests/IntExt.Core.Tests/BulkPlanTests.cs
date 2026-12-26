using IntExt.Core.Tables;

namespace IntExt.Core.Tests;

public class BulkPlanTests
{
    private static readonly string[] Programs = ["chrome", "lsass", "notepad"];

    [Fact]
    public void Plan_SplitsProtectedItemsFromTheRest()
    {
        var plan = BulkPlan<string>.Of(Programs, n => n, n => n == "lsass" ? "processo critico" : null);
        Assert.Equal(["chrome", "notepad"], plan.Todo);
        var skipped = Assert.Single(plan.Skipped);
        Assert.Equal("lsass", skipped.Name);
        Assert.Equal("processo critico", skipped.Reason);
    }

    [Fact]
    public void List_ShortensLongLists()
    {
        var text = BulkText.List(Enumerable.Range(1, 15).Select(i => $"p{i}"), max: 12);
        Assert.Equal(13, text.Split('\n').Length);
        Assert.EndsWith("… e altri 3", text);
        Assert.Equal("", BulkText.List(Array.Empty<string>()));
    }

    private static readonly int[] Numbers = [1, 2];

    [Fact]
    public void SkippedNote_EmptyWhenNothingSkipped()
    {
        Assert.Equal("", BulkText.SkippedNote(BulkPlan<int>.Of(Numbers, i => i.ToString(), _ => null)));
        Assert.Contains("Saltati (1)", BulkText.SkippedNote(BulkPlan<int>.Of(Numbers, i => i.ToString(), i => i == 2 ? "protetto" : null)));
    }

    [Fact]
    public void Summary_NullWhenEverythingWorked_OtherwiseReportsSkippedAndFailed()
    {
        Assert.Null(BulkText.Summary(3, "processi terminati", Array.Empty<(string, string)>(), Array.Empty<(string, string)>()));
        var text = BulkText.Summary(2, "processi terminati", new[] { ("System", "protetto") }, new[] { ("app", "accesso negato") });
        Assert.NotNull(text);
        Assert.StartsWith("2 processi terminati.", text);
        Assert.Contains("• System: protetto", text);
        Assert.Contains("Non riusciti (1)", text);
        Assert.Contains("• app: accesso negato", text);
    }
}
