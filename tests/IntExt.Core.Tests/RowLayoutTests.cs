using IntExt.Core;

namespace IntExt.Core.Tests;

public class RowLayoutTests
{
    private static List<LayoutRow> Rows(params (int Columns, string[] Cards)[] rows) =>
        rows.Select(r => new LayoutRow { Columns = r.Columns, Cards = r.Cards.ToList() }).ToList();

    private static string Show(List<LayoutRow> rows) => string.Join(" | ", rows.Select(r => $"{r.Columns}:{string.Join(",", r.Cards)}"));

    [Fact]
    public void Normalize_drops_unknown_and_duplicates_and_appends_new_cards()
    {
        var rows = Rows((5, ["a", "x", "b"]), (2, ["a"]), (0, ["c"]));
        rows[0].Weights = [1, 2];
        var result = RowLayout.Normalize(rows, ["a", "b", "c", "d"]);
        Assert.Equal("4:a,b | 1:c | 1:d", Show(result));
        Assert.Null(result[0].Weights); // una proporzione per colonna, altrimenti nessuna
    }

    [Fact]
    public void Normalize_keeps_valid_weights_and_heights()
    {
        var rows = Rows((2, ["a", "b"]));
        rows[0].Weights = [2, 1];
        rows[0].Height = 300;
        var result = RowLayout.Normalize(rows, ["a", "b"]);
        Assert.Equal([2.0, 1.0], result[0].Weights!);
        Assert.Equal(300, result[0].Height);
    }

    [Fact]
    public void Arrange_wraps_when_the_row_is_full_and_respects_spans()
    {
        var rows = Rows((3, ["a", "b", "c", "d"]), (1, ["e"]));
        var places = RowLayout.Arrange(rows, new Dictionary<string, int> { ["b"] = 2, ["c"] = 2, ["e"] = 3 });
        Assert.Equal(
            [new("a", 0, 0, 0, 1), new("b", 0, 0, 1, 2), new("c", 0, 1, 0, 2), new("d", 0, 1, 2, 1), new("e", 1, 0, 0, 1)],
            places);
    }

    [Fact]
    public void Arrange_skips_hidden_cards()
    {
        var places = RowLayout.Arrange(Rows((2, ["a", "b", "c"])), null, k => k != "b");
        Assert.Equal([new("a", 0, 0, 0, 1), new("c", 0, 0, 1, 1)], places);
    }

    [Fact]
    public void Move_between_rows_and_drop_empty_row()
    {
        var rows = Rows((1, ["a"]), (2, ["b", "c"]));
        RowLayout.Move(rows, "a", 1, 1);
        Assert.Equal("2:b,a,c", Show(rows));
    }

    [Fact]
    public void Move_inside_the_same_row_accounts_for_removed_position()
    {
        var rows = Rows((3, ["a", "b", "c"]));
        RowLayout.Move(rows, "a", 0, 2); // prima di "c"
        Assert.Equal("3:b,a,c", Show(rows));
        RowLayout.Move(rows, "c", 0, 0);
        Assert.Equal("3:c,b,a", Show(rows));
        RowLayout.Move(rows, "c", 0, 99);
        Assert.Equal("3:b,a,c", Show(rows));
    }

    [Fact]
    public void Move_to_new_row_above_and_below()
    {
        var rows = Rows((2, ["a", "b"]), (1, ["c"]));
        RowLayout.MoveToNewRow(rows, "b", 0);
        Assert.Equal("1:b | 2:a | 1:c", Show(rows));
        RowLayout.MoveToNewRow(rows, "c", 0);
        Assert.Equal("1:c | 1:b | 2:a", Show(rows));
        RowLayout.MoveToNewRow(rows, "a", 3);
        Assert.Equal("1:c | 1:b | 1:a", Show(rows));
    }

    [Fact]
    public void Move_to_new_row_next_to_itself_when_alone_makes_it_full_width()
    {
        var rows = Rows((3, ["a"]), (1, ["b"]));
        RowLayout.MoveToNewRow(rows, "a", 1);
        Assert.Equal("1:a | 1:b", Show(rows));
    }

    [Fact]
    public void Swap_across_rows()
    {
        var rows = Rows((2, ["a", "b"]), (1, ["c"]));
        RowLayout.Swap(rows, "a", "c");
        Assert.Equal("2:c,b | 1:a", Show(rows));
    }

    [Fact]
    public void Set_columns_clamps_and_resets_weights()
    {
        var rows = Rows((2, ["a", "b"]));
        rows[0].Weights = [1, 3];
        RowLayout.SetColumns(rows, 0, 9);
        Assert.Equal(4, rows[0].Columns);
        Assert.Null(rows[0].Weights);
    }

    [Fact]
    public void Move_and_remove_rows()
    {
        var rows = Rows((1, ["a"]), (2, ["b", "c"]), (1, ["d"]));
        RowLayout.MoveRow(rows, 2, -1);
        Assert.Equal("1:a | 1:d | 2:b,c", Show(rows));
        RowLayout.MoveRow(rows, 0, -1); // già in cima
        Assert.Equal("1:a | 1:d | 2:b,c", Show(rows));
        RowLayout.RemoveRow(rows, 2);
        Assert.Equal("1:a | 1:d,b,c", Show(rows));
        RowLayout.RemoveRow(rows, 0);
        Assert.Equal("1:a,d,b,c", Show(rows));
        RowLayout.RemoveRow(rows, 0); // l'unica riga resta
        Assert.Single(rows);
    }

    [Fact]
    public void Resize_moves_width_between_two_columns_within_limits()
    {
        Assert.Equal([300.0, 200.0, 100.0], RowLayout.Resize([250, 250, 100], 0, 300, 100));
        Assert.Equal([400.0, 100.0], RowLayout.Resize([250, 250], 0, 480, 100));
        Assert.Equal([250.0, 250.0], RowLayout.Resize([250, 250], 1, 300, 100)); // ultima colonna: nessun bordo da spostare
    }

    [Fact]
    public void From_bounds_groups_side_by_side_cards()
    {
        var rows = RowLayout.FromBounds(
        [
            ("table", 0, 420, 1000, 300),
            ("rx", 600, 0, 400, 180),
            ("peer", 0, 0, 580, 200),
            ("history", 600, 210, 400, 190),
            ("chart", 0, 220, 580, 180),
        ]);
        Assert.Equal("2:peer,rx | 2:chart,history | 1:table", Show(rows));
    }

    [Fact]
    public void From_columns_fills_one_row_at_a_time_and_the_last_card_reaches_the_edge()
    {
        var (rows, spans) = RowLayout.FromColumns(["a", "b", "c", "d", "e"], 3);
        Assert.Equal("3:a,b,c | 3:d,e", Show(rows));
        Assert.Equal(new Dictionary<string, int> { ["e"] = 2 }, spans);
        // Come si vede: «e» occupa le due colonne che restano.
        Assert.Equal(new RowPlace("e", 1, 0, 1, 2), RowLayout.Arrange(rows, spans)[4]);
    }

    [Fact]
    public void From_columns_gives_a_wide_card_a_row_of_its_own()
    {
        var (rows, spans) = RowLayout.FromColumns(["a", "b", "c", "d"], 2, new HashSet<string> { "b" });
        Assert.Equal("2:a | 1:b | 2:c,d", Show(rows));
        // «a» resta sola nella sua riga e arriva fino al bordo; «b» è già a tutta larghezza.
        Assert.Equal(new Dictionary<string, int> { ["a"] = 2 }, spans);
    }

    [Theory]
    [InlineData(0, "1:a | 1:b | 1:c")]
    [InlineData(1, "1:a | 1:b | 1:c")]
    [InlineData(9, "4:a,b,c")]
    public void From_columns_clamps_the_columns(int columns, string expected)
    {
        var (rows, _) = RowLayout.FromColumns(["a", "b", "c"], columns);
        Assert.Equal(expected, Show(rows));
    }

    [Fact]
    public void From_columns_without_cards_gives_no_rows()
    {
        var (rows, spans) = RowLayout.FromColumns([], 2);
        Assert.Empty(rows);
        Assert.Empty(spans);
    }
}
