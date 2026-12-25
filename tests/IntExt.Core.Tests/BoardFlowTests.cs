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

    [Fact]
    public void MergeOrder_keeps_saved_order_drops_unknown_and_appends_new()
    {
        Assert.Equal(["c", "a", "b", "d"], BoardFlow.MergeOrder(["c", "x", "a", "c"], ["a", "b", "c", "d"]));
        Assert.Equal(["a", "b"], BoardFlow.MergeOrder(null, ["a", "b"]));
    }

    [Fact]
    public void NeededHeight_keeps_fixed_parts_and_a_floor_for_each_table()
    {
        // Sentinella vuota: 190 px di numeri e note + tabella alta 140 che non scende sotto 130.
        Assert.Equal(320, BoardFlow.NeededHeight(330, [(140, 130)], 90));
        // Tabella lunga: può cedere tutto tranne il suo minimo.
        Assert.Equal(320, BoardFlow.NeededHeight(190 + 2000, [(2000, 130)], 90));
        // Una parte scorrevole già più bassa del minimo (un campo di testo) non cede nulla.
        Assert.Equal(200, BoardFlow.NeededHeight(200, [(22, 110)], 90));
        // Mai sotto il minimo della riga, nemmeno con stime sbagliate per eccesso.
        Assert.Equal(90, BoardFlow.NeededHeight(300, [(250, 0), (250, 0)], 90));
        Assert.Equal(150, BoardFlow.NeededHeight(150, [], 90));
    }

    [Theory]
    [InlineData(4, 2560, 4)]
    [InlineData(4, 1156, 4)] // 4 × 280 + 3 × 12
    [InlineData(4, 1155, 3)]
    [InlineData(4, 600, 2)]
    [InlineData(4, 300, 1)]
    [InlineData(4, 100, 1)]
    [InlineData(2, 2560, 2)] // mai più di quelle scelte
    [InlineData(3, 0, 3)]    // larghezza non ancora nota
    public void Columns_drop_when_cards_would_get_narrower_than_the_minimum(int wanted, double width, int expected) =>
        Assert.Equal(expected, BoardFlow.FitColumns(wanted, width, 280, 12));
}
