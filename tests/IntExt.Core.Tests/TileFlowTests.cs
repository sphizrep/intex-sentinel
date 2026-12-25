using IntExt.Core;

namespace IntExt.Core.Tests;

public class TileFlowTests
{
    private const double Column = 100, Gap = 14, Thickness = 4, RowHeight = 200;

    /// <summary>
    /// Riquadri come stanno a schermo in una griglia larga 1200: ognuno largo le sue colonne meno lo spazio, alto quanto
    /// dice <paramref name="heights"/> (o 186), una riga ogni 200 px.
    /// </summary>
    private static (List<TileBox> Boxes, List<int> Rows) Screen(int[] spans, double[]? heights = null)
    {
        var places = TileFlow.Arrange(spans);
        var boxes = places.Select((p, i) => new TileBox(p.Column * Column, p.Row * RowHeight, p.Span * Column - Gap, heights?[i] ?? RowHeight - Gap)).ToList();
        return (boxes, places.Select(p => p.Row).ToList());
    }

    private static string Show(IEnumerable<TilePlace> places) => string.Join(" ", places.Select(p => $"{p.Row}:{p.Column}+{p.Span}"));

    /// <summary>L'elenco dopo aver lasciato il riquadro nel punto dato; «=» se non c'è linea.</summary>
    private static string Drop(int[] spans, int dragged, double x, double y)
    {
        var (boxes, rows) = Screen(spans);
        if (TileFlow.DropAt(boxes, rows, dragged, x, y, Gap, Thickness) is not { } drop) return "=";
        var names = Enumerable.Range(0, spans.Length).Select(i => ((char)('A' + i)).ToString()).ToList();
        Assert.True(TileFlow.Move(names, dragged, drop.Index));
        return string.Concat(names);
    }

    // ---- posti ----

    [Fact]
    public void Arrange_fills_a_row_and_wraps_when_the_next_does_not_fit()
    {
        Assert.Equal("0:0+4 0:4+4 0:8+4 1:0+4", Show(TileFlow.Arrange([4, 4, 4, 4])));
        Assert.Equal("0:0+6 0:6+4 1:0+6", Show(TileFlow.Arrange([6, 4, 6])));
        Assert.Equal("0:0+3 1:0+12 2:0+3", Show(TileFlow.Arrange([3, 12, 3])));
    }

    [Fact]
    public void Arrange_keeps_spans_inside_the_grid()
    {
        Assert.Equal("0:0+12 1:0+1", Show(TileFlow.Arrange([40, 0])));
        Assert.Empty(TileFlow.Arrange([]));
    }

    // ---- larghezza in colonne ----

    [Theory]
    [InlineData(400, 4)]
    [InlineData(449, 4)]
    [InlineData(451, 5)]
    [InlineData(20, 2)]
    [InlineData(5000, 12)]
    public void SpanFor_snaps_to_columns_between_two_and_twelve(double width, int expected) =>
        Assert.Equal(expected, TileFlow.SpanFor(width, 1200));

    [Fact]
    public void SpanFor_without_a_grid_width_is_the_minimum()
    {
        Assert.Equal(TileFlow.MinSpan, TileFlow.SpanFor(400, 0));
        Assert.Equal(TileFlow.MinSpan, TileFlow.SpanFor(double.NaN, 1200));
    }

    // ---- lasciare un riquadro ----

    [Fact]
    public void Drop_on_the_left_half_goes_before_and_on_the_right_half_after()
    {
        // A B C / D E F, larghi 4 colonne: B è fra 400 e 786.
        Assert.Equal("AEBCDF", Drop([4, 4, 4, 4, 4, 4], 4, 420, 100)); // E prima di B
        Assert.Equal("ABECDF", Drop([4, 4, 4, 4, 4, 4], 4, 700, 100)); // E dopo B
    }

    [Fact]
    public void Drop_where_the_tile_already_is_shows_no_line()
    {
        var spans = new[] { 4, 4, 4, 4, 4, 4 };
        Assert.Equal("=", Drop(spans, 1, 420, 100)); // B sulla sua metà sinistra
        Assert.Equal("=", Drop(spans, 1, 700, 100)); // B sulla sua metà destra
        Assert.Equal("=", Drop(spans, 1, 300, 100)); // B dopo A: è già lì
        Assert.Equal("=", Drop(spans, 1, 820, 100)); // B prima di C: è già lì
    }

    [Fact]
    public void Drop_past_the_last_tile_of_a_row_goes_after_it()
    {
        // A B / C: la prima riga finisce a 800, il resto è vuoto.
        Assert.Equal("=", Drop([4, 4, 12], 2, 1100, 100));   // C dopo B: è già lì
        Assert.Equal("BCA", Drop([4, 4, 12], 0, 1100, 300)); // A in fondo
        Assert.Equal("BAC", Drop([4, 4, 12], 0, 1100, 100)); // A dopo B, nello spazio vuoto della prima riga
    }

    [Fact]
    public void Drop_chooses_the_row_by_the_middle_of_the_space_between_rows()
    {
        var spans = new[] { 4, 4, 4, 4, 4, 4 };
        // La prima riga finisce a 186, la seconda comincia a 200: il confine è a 193.
        Assert.Equal("BACDEF", Drop(spans, 0, 700, 192)); // riga sopra: A dopo B
        Assert.Equal("BCDEAF", Drop(spans, 0, 700, 194)); // riga sotto: A dopo E
    }

    [Fact]
    public void Drop_above_everything_and_below_everything_uses_the_first_and_the_last_row()
    {
        var spans = new[] { 4, 4, 4, 4, 4, 4 };
        Assert.Equal("FABCDE", Drop(spans, 5, 10, -500));
        Assert.Equal("BCDEFA", Drop(spans, 0, 1190, 5000));
    }

    [Fact]
    public void Drop_mark_is_a_vertical_line_in_the_space_beside_the_tile_as_tall_as_the_row()
    {
        var (boxes, rows) = Screen([4, 4, 4, 4], [186, 120, 150, 90]);
        var after = TileFlow.DropAt(boxes, rows, 3, 700, 50, Gap, Thickness)!.Value;   // D dopo B
        Assert.Equal(2, after.Index);
        Assert.Equal(new TileBox(786 + 7 - 2, 0, 4, 186), after.Mark);
        var before = TileFlow.DropAt(boxes, rows, 3, 10, 50, Gap, Thickness)!.Value;   // D prima di A: la linea resta dentro la griglia
        Assert.Equal(0, before.Index);
        Assert.Equal(new TileBox(0, 0, 4, 186), before.Mark);
    }

    [Fact]
    public void Drop_needs_two_tiles_and_matching_rows()
    {
        Assert.Null(TileFlow.DropAt([new TileBox(0, 0, 100, 100)], [0], 0, 10, 10, Gap, Thickness));
        Assert.Null(TileFlow.DropAt([new TileBox(0, 0, 100, 100), new TileBox(114, 0, 100, 100)], [0], 0, 10, 10, Gap, Thickness));
        Assert.Null(TileFlow.DropAt([new TileBox(0, 0, 100, 100), new TileBox(114, 0, 100, 100)], [0, 0], 5, 10, 10, Gap, Thickness));
    }

    // ---- frecce ----

    [Fact]
    public void Step_left_and_right_follow_the_list_and_stop_at_its_ends()
    {
        var (boxes, rows) = Screen([4, 4, 4, 4, 4, 4]);
        Assert.Null(TileFlow.Step(boxes, rows, 0, TileArrow.Left));
        Assert.Equal(2, TileFlow.Step(boxes, rows, 3, TileArrow.Left));  // dal primo della seconda riga all'ultimo della prima
        Assert.Equal(3, TileFlow.Step(boxes, rows, 2, TileArrow.Right));
        Assert.Null(TileFlow.Step(boxes, rows, 5, TileArrow.Right));
    }

    [Fact]
    public void Step_up_and_down_keep_the_column()
    {
        var spans = new[] { 4, 4, 4, 4, 4, 4 };
        var (boxes, rows) = Screen(spans);
        var names = "ABCDEF".Select(c => c.ToString()).ToList();
        var down = TileFlow.Step(boxes, rows, 1, TileArrow.Down);
        Assert.Equal(4, down);
        TileFlow.Move(names, 1, down!.Value);
        Assert.Equal("ACDEBF", string.Concat(names)); // B è al centro della seconda riga
        var up = TileFlow.Step(boxes, rows, 4, TileArrow.Up);
        Assert.Equal(1, up);
        TileFlow.Move(names, 4, up!.Value);
        Assert.Equal("ABCDEF", string.Concat(names));
    }

    [Fact]
    public void Step_up_and_down_stop_at_the_first_and_the_last_row()
    {
        var (boxes, rows) = Screen([4, 4, 4, 4]);
        Assert.Null(TileFlow.Step(boxes, rows, 1, TileArrow.Up));
        Assert.Null(TileFlow.Step(boxes, rows, 3, TileArrow.Down));
    }

    [Fact]
    public void Step_down_into_a_shorter_row_takes_the_nearest_tile()
    {
        // A B C / D: sotto C non c'è niente, il più vicino è D.
        var (boxes, rows) = Screen([4, 4, 4, 4]);
        Assert.Equal(3, TileFlow.Step(boxes, rows, 2, TileArrow.Down));
        // A(6) B(6) / C(4) D(4) E(4): sotto B, che ha il centro a 893, c'è E; sotto A, centro a 293, c'è C.
        (boxes, rows) = Screen([6, 6, 4, 4, 4]);
        Assert.Equal(4, TileFlow.Step(boxes, rows, 1, TileArrow.Down));
        Assert.Equal(2, TileFlow.Step(boxes, rows, 0, TileArrow.Down));
        // E(4), che sta fra 800 e 1186, sotto B: salendo prende il posto di B.
        Assert.Equal(1, TileFlow.Step(boxes, rows, 4, TileArrow.Up));
    }

    // ---- spostare nell'elenco ----

    [Fact]
    public void Move_counts_the_place_without_the_moved_item()
    {
        var list = new List<string> { "a", "b", "c", "d" };
        Assert.True(TileFlow.Move(list, 0, 2));
        Assert.Equal("bcad", string.Concat(list));
        Assert.True(TileFlow.Move(list, 3, 0));
        Assert.Equal("dbca", string.Concat(list));
        Assert.True(TileFlow.Move(list, 0, 99));
        Assert.Equal("bcad", string.Concat(list));
        Assert.False(TileFlow.Move(list, 1, 1));
        Assert.False(TileFlow.Move(list, 9, 0));
    }
}
