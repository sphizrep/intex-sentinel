using IntExt.Core.Preferences;

namespace IntExt.Core.Tests;

public class TableSortTextTests
{
    [Theory]
    [InlineData("Cpu|desc", "Cpu", true)]
    [InlineData("Name|asc", "Name", false)]
    public void Sort_text_parses(string text, string property, bool descending)
    {
        Assert.Equal((property, descending), TableSortText.Parse(text)!.Value);
        Assert.Equal(text, TableSortText.Format(property, descending));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Cpu")]
    [InlineData("Cpu|up")]
    [InlineData("|asc")]
    public void Bad_sort_text_is_ignored(string? text) => Assert.Null(TableSortText.Parse(text));
}
