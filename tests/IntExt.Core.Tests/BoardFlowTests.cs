using IntExt.Core;

namespace IntExt.Core.Tests;

public class BoardFlowTests
{
    [Fact]
    public void Fills_rows_in_order()
    {
        var places = BoardFlow.Arrange(["a", "b", "c", "d"], 2);
        Assert.Equal([new("a", 0, 0, 1), new("b", 0, 1, 1), new("c", 1, 0, 1), new("d", 1, 1, 1)], places);
    }

    [Fact]
    public void Last_card_of_an_incomplete_row_reaches_the_edge()
    {
        var places = BoardFlow.Arrange(["a", "b", "c", "d", "e"], 3);
        Assert.Equal(new BoardPlace("d", 1, 0, 1), places[3]);
        Assert.Equal(new BoardPlace("e", 1, 1, 2), places[4]);
    }

    [Fact]
    public void Wide_card_takes_a_whole_row()
    {
        var places = BoardFlow.Arrange(["a", "b", "c", "d"], 3, new HashSet<string> { "b" });
        Assert.Equal([new("a", 0, 0, 3), new("b", 1, 0, 3), new("c", 2, 0, 1), new("d", 2, 1, 2)], places);
    }

    [Fact]
    public void Columns_are_clamped()
    {
        Assert.All(BoardFlow.Arrange(["a", "b"], 0), p => Assert.Equal(0, p.Column));
        Assert.Equal(4, BoardFlow.Arrange(["a"], 9)[0].Span);
    }
}
