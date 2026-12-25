using IntExt.Core;

namespace IntExt.Core.Tests;

public class HistoryTests
{
    [Fact]
    public void Keeps_last_values_in_order()
    {
        var h = new History(3);
        Assert.Empty(h.ToArray());
        h.Add(1); h.Add(2);
        Assert.Equal([1.0, 2.0], h.ToArray());
        h.Add(3); h.Add(4); h.Add(5);
        Assert.Equal([3.0, 4.0, 5.0], h.ToArray());
        Assert.Equal(5, h.Max);
        Assert.Equal(3, h.Count);
    }
}
