using System.Globalization;
using IntExt.Core;

namespace IntExt.Core.Tests;

public class RowLayoutTests
{
    /// <summary>Righe scritte come «a,b | c»: una riga ogni barra, i riquadri separati da virgole.</summary>
    private static List<LayoutRow> Rows(string text) =>
        text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(r => new LayoutRow { Cards = r.Split(',', StringSplitOptions.TrimEntries).ToList() }).ToList();

    /// <summary>Come <see cref="Rows"/>, più le proporzioni fra parentesi e l'altezza dopo la chiocciola: «a,b(1:2)@300 | c».</summary>
    private static string Show(IEnumerable<LayoutRow> rows) => string.Join(" | ", rows.Select(r =>
        string.Join(",", r.Cards) +
        (r.Weights is { } w ? $"({string.Join(":", w.Select(v => v.ToString("0.###", CultureInfo.InvariantCulture)))})" : "") +
        (r.Height is { } h ? "@" + h.ToString("0.###", CultureInfo.InvariantCulture) : "")));

    private static string Places(IEnumerable<RowPlace> places) => string.Join(" ", places.Select(p =>
        $"{p.Key}={p.Row}.{p.Line}:{p.Index + 1}/{p.Count}x{p.Share.ToString("0.###", CultureInfo.InvariantCulture)}"));

    private static Func<string, bool> Without(params string[] hidden) => k => !hidden.Contains(k);

    // ---- righe valide ----

    [Fact]
    public void Normalize_drops_unknown_and_duplicates_and_appends_new_cards()
    {
        var rows = Rows("a,x,b | a | c");
        var result = RowLayout.Normalize(rows, ["a", "b", "c", "d"]);
        Assert.Equal("a,b | c | d", Show(result));
    }

    [Fact]
    public void Normalize_keeps_valid_weights_and_heights()
    {
        var rows = Rows("a,b");
        rows[0].Weights = [2, 1];
        rows[0].Height = 300;
        Assert.Equal("a,b(2:1)@300", Show(RowLayout.Normalize(rows, ["a", "b"])));
    }

    [Fact]
    public void Normalize_drops_the_weight_of_a_card_that_is_gone()
    {
        var rows = Rows("a,x,b,c");
        rows[0].Weights = [1, 5, 2, 3];
        Assert.Equal("a,b,c(1:2:3)", Show(RowLayout.Normalize(rows, ["a", "b", "c"])));
    }

    [Theory]
    [InlineData(new[] { 1.0 })]                 // non una per riquadro
    [InlineData(new[] { 1.0, 0.0 })]            // zero
    [InlineData(new[] { 1.0, -2.0 })]           // negativa
    [InlineData(new[] { 1.0, double.NaN })]
    [InlineData(new[] { 3.0, 3.0 })]            // tutte uguali: non dicono niente
    public void Normalize_forgets_weights_that_say_nothing(double[] weights)
    {
        var rows = Rows("a,b");
        rows[0].Weights = weights;
        Assert.Null(RowLayout.Normalize(rows, ["a", "b"])[0].Weights);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(double.PositiveInfinity)]
    public void Normalize_forgets_a_height_that_is_not_a_measure(double height)
    {
        var rows = Rows("a");
        rows[0].Height = height;
        Assert.Null(RowLayout.Normalize(rows, ["a"])[0].Height);
    }

    [Fact]
    public void Normalize_survives_what_a_damaged_file_can_hold()
    {
        var rows = new List<LayoutRow> { null!, new() { Cards = null! }, new() { Cards = ["a", null!] } };
        Assert.Equal("a | b", Show(RowLayout.Normalize(rows, ["a", "b"])));
        Assert.Equal("a | b", Show(RowLayout.Normalize(null, ["a", "b"])));
    }

    // ---- posti a schermo ----

    [Fact]
    public void Cards_on_screen_share_the_whole_row()
    {
        Assert.Equal("a=0.0:1/1x1 b=1.0:1/2x0.5 c=1.0:2/2x0.5", Places(RowLayout.Arrange(Rows("a | b,c"))));
    }

    [Fact]
    public void A_hidden_card_leaves_its_room_to_the_others_and_a_row_with_nothing_on_screen_has_no_places()
    {
        var places = RowLayout.Arrange(Rows("a,b,c | d | e"), Without("b", "d"));
        Assert.Equal("a=0.0:1/2x0.5 c=0.0:2/2x0.5 e=2.0:1/1x1", Places(places));
    }

    [Fact]
    public void Weights_give_the_shares_of_the_cards_on_screen()
    {
        var rows = Rows("a,b,c");
        rows[0].Weights = [1, 2, 1];
        Assert.Equal("a=0.0:1/3x0.25 b=0.0:2/3x0.5 c=0.0:3/3x0.25", Places(RowLayout.Arrange(rows)));
        // Nascosto «b», gli altri due tengono il rapporto che avevano fra loro.
        Assert.Equal("a=0.0:1/2x0.5 c=0.0:2/2x0.5", Places(RowLayout.Arrange(rows, Without("b"))));
        Assert.Equal("a=0.0:1/2x0.333 b=0.0:2/2x0.667", Places(RowLayout.Arrange(rows, Without("c"))));
    }

    [Theory]
    [InlineData(4, 3, "2+2")]
    [InlineData(4, 2, "2+2")]
    [InlineData(4, 1, "1+1+1+1")]
    [InlineData(3, 2, "2+1")]
    [InlineData(3, 3, "3")]
    [InlineData(2, 1, "1+1")]
    [InlineData(5, 4, "3+2")] // più di quattro a schermo (un riquadro rimesso dalla pagina): a capo anche a finestra larga
    public void A_narrow_window_wraps_a_row_in_lines_as_even_as_possible(int cards, int perLine, string expected)
    {
        var rows = new List<LayoutRow> { new() { Cards = Enumerable.Range(0, cards).Select(i => "c" + i).ToList(), Weights = Enumerable.Range(1, cards).Select(i => (double)i).ToArray() } };
        var places = RowLayout.Arrange(rows, null, perLine);
        Assert.Equal(expected, string.Join("+", places.GroupBy(p => p.Line).Select(g => g.Count())));
        Assert.All(places.GroupBy(p => p.Line), line => Assert.All(line, p => Assert.Equal(line.Count(), p.Count)));
        // A capo le larghezze sono uguali; in una riga sola valgono le proporzioni.
        if (cards > perLine) Assert.All(places, p => Assert.Equal(1.0 / p.Count, p.Share, 9));
        else Assert.Equal(1.0 / 6, places[0].Share, 9);
    }

    [Fact]
    public void Arrange_never_asks_for_more_than_four_side_by_side()
    {
        var rows = Rows("a,b,c,d,e,f");
        Assert.Equal(3, RowLayout.Arrange(rows, null, 99).Max(p => p.Count));
        Assert.Equal(1, RowLayout.Arrange(rows, null, 0).Max(p => p.Count));
    }

    // ---- accanto a un altro riquadro ----

    [Fact]
    public void Placing_a_card_beside_another_puts_it_in_that_row_and_drops_the_empty_one()
    {
        var rows = Rows("a | b,c");
        Assert.True(RowLayout.PlaceBeside(rows, "a", "c", after: false));
        Assert.Equal("b,a,c", Show(rows));
        Assert.True(RowLayout.PlaceBeside(rows, "b", "c", after: true));
        Assert.Equal("a,c,b", Show(rows));
    }

    [Fact]
    public void Placing_a_card_where_it_already_is_changes_nothing()
    {
        var rows = Rows("a,b,c");
        rows[0].Weights = [1, 2, 3];
        rows[0].Height = 200;
        Assert.False(RowLayout.PlaceBeside(rows, "a", "b", after: false));
        Assert.False(RowLayout.PlaceBeside(rows, "b", "a", after: true));
        Assert.False(RowLayout.PlaceBeside(rows, "a", "a", after: true));
        Assert.False(RowLayout.PlaceBeside(rows, "a", "nope", after: true));
        Assert.False(RowLayout.PlaceBeside(rows, "nope", "a", after: true));
        Assert.Equal("a,b,c(1:2:3)@200", Show(rows));
    }

    [Fact]
    public void A_hidden_card_between_two_cards_does_not_make_a_move()
    {
        // «a» e «c» si vedono vicini: mettere «a» subito prima di «c» non cambia quello che si vede, e non è una mossa.
        var rows = Rows("a,b,c");
        Assert.False(RowLayout.PlaceBeside(rows, "a", "c", after: false, Without("b")));
        Assert.Equal("a,b,c", Show(rows));
        Assert.True(RowLayout.PlaceBeside(rows, "a", "c", after: true, Without("b")));
        Assert.Equal("b,c,a", Show(rows));
    }

    [Fact]
    public void Inside_its_row_a_card_keeps_its_width()
    {
        var rows = Rows("a,b,c");
        rows[0].Weights = [1, 2, 3];
        Assert.True(RowLayout.PlaceBeside(rows, "a", "c", after: true));
        Assert.Equal("b,c,a(2:3:1)", Show(rows));
    }

    [Fact]
    public void Coming_from_another_row_a_card_takes_an_average_part_and_the_others_keep_their_ratio()
    {
        var rows = Rows("a | b,c");
        rows[1].Weights = [1, 3];
        Assert.True(RowLayout.PlaceBeside(rows, "a", "b", after: true));
        Assert.Equal("b,a,c(1:2:3)", Show(rows));
    }

    [Fact]
    public void Leaving_a_row_takes_the_weight_away_and_equal_weights_are_forgotten()
    {
        var rows = Rows("a,b,c | d");
        rows[0].Weights = [2, 2, 5];
        Assert.True(RowLayout.PlaceBeside(rows, "c", "d", after: true));
        Assert.Equal("a,b | d,c", Show(rows));
    }

    [Fact]
    public void A_full_row_sends_the_newcomer_to_a_row_of_its_own_just_below()
    {
        var rows = Rows("a,b,c,d | e | f");
        Assert.True(RowLayout.PlaceBeside(rows, "f", "b", after: true));
        Assert.Equal("a,b,c,d | f | e", Show(rows));
        // Dentro la riga piena, però, i quattro si possono riordinare.
        Assert.True(RowLayout.PlaceBeside(rows, "d", "a", after: false));
        Assert.Equal("d,a,b,c | f | e", Show(rows));
    }

    [Fact]
    public void A_row_is_full_when_four_cards_are_on_screen_not_when_it_holds_four()
    {
        var rows = Rows("a,b,c,d | e");
        Assert.True(RowLayout.PlaceBeside(rows, "e", "a", after: true, Without("d")));
        Assert.Equal("a,e,b,c,d", Show(rows));
    }

    [Fact]
    public void A_row_left_with_only_hidden_cards_stays_so_that_they_come_back_where_they_were()
    {
        var rows = Rows("a,h | b");
        Assert.True(RowLayout.PlaceBeside(rows, "a", "b", after: true, Without("h")));
        Assert.Equal("h | b,a", Show(rows));
    }

    // ---- riga nuova ----

    [Fact]
    public void A_card_dropped_between_rows_opens_a_new_row()
    {
        var rows = Rows("a,b | c");
        Assert.True(RowLayout.MoveToNewRow(rows, "b", 0));
        Assert.Equal("b | a | c", Show(rows));
        Assert.True(RowLayout.MoveToNewRow(rows, "c", 0));
        Assert.Equal("c | b | a", Show(rows));
        Assert.True(RowLayout.MoveToNewRow(rows, "c", 99));
        Assert.Equal("b | a | c", Show(rows));
    }

    [Fact]
    public void A_card_alone_dropped_next_to_itself_changes_nothing()
    {
        var rows = Rows("a | b | c");
        rows[1].Height = 240;
        Assert.False(RowLayout.MoveToNewRow(rows, "b", 1));
        Assert.False(RowLayout.MoveToNewRow(rows, "b", 2));
        Assert.False(RowLayout.MoveToNewRow(rows, "nope", 0));
        Assert.Equal("a | b@240 | c", Show(rows));
    }

    [Fact]
    public void A_card_alone_in_its_row_takes_the_chosen_height_along()
    {
        var rows = Rows("a | b | c,d");
        rows[1].Height = 240;
        rows[2].Height = 300;
        Assert.True(RowLayout.MoveToNewRow(rows, "b", 0));
        Assert.Equal("b@240 | a | c,d@300", Show(rows));
        // Da una riga con altri riquadri a schermo esce invece con l'altezza automatica: quella resta alla riga.
        Assert.True(RowLayout.MoveToNewRow(rows, "d", 0));
        Assert.Equal("d | b@240 | a | c@300", Show(rows));
    }

    // ---- un riquadro nascosto che torna ----

    [Fact]
    public void A_restored_card_stays_where_it_was()
    {
        var rows = Rows("a,h,b | c");
        Assert.False(RowLayout.Restore(rows, "h", Without("h")));
        Assert.Equal("a,h,b | c", Show(rows));
        Assert.False(RowLayout.Restore(rows, "nope"));
    }

    [Fact]
    public void A_restored_card_goes_just_below_when_its_row_already_shows_four()
    {
        var rows = Rows("a,b,h,c,d | e");
        rows[0].Weights = [1, 1, 9, 1, 2];
        Assert.True(RowLayout.Restore(rows, "h", Without("h")));
        Assert.Equal("a,b,c,d(1:1:1:2) | h | e", Show(rows));
    }

    // ---- con la tastiera ----

    [Fact]
    public void Shift_swaps_a_card_with_its_neighbour_on_screen_and_widths_travel_with_the_cards()
    {
        var rows = Rows("a,h,b,c");
        rows[0].Weights = [1, 9, 2, 3];
        Assert.True(RowLayout.Shift(rows, "a", +1, Without("h")));
        Assert.Equal("b,h,a,c(2:9:1:3)", Show(rows));
        Assert.True(RowLayout.Shift(rows, "a", +1, Without("h")));
        Assert.Equal("b,h,c,a(2:9:3:1)", Show(rows));
        Assert.False(RowLayout.Shift(rows, "a", +1, Without("h")));
        Assert.True(RowLayout.Shift(rows, "c", -1, Without("h")));
        Assert.Equal("c,h,b,a(3:9:2:1)", Show(rows));
        Assert.False(RowLayout.Shift(rows, "c", -1, Without("h")));
        Assert.False(RowLayout.Shift(rows, "c", 0, Without("h")));
        Assert.False(RowLayout.Shift(rows, "nope", 1));
    }

    [Fact]
    public void Shift_row_takes_a_card_out_of_its_row_then_into_the_next_one()
    {
        var rows = Rows("a,b | c");
        Assert.True(RowLayout.ShiftRow(rows, "b", +1));
        Assert.Equal("a | b | c", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "b", +1));
        Assert.Equal("a | c,b", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "b", +1));
        Assert.Equal("a | c | b", Show(rows));
        Assert.False(RowLayout.ShiftRow(rows, "b", +1)); // in fondo alla pagina
        Assert.True(RowLayout.ShiftRow(rows, "b", -1));
        Assert.Equal("a | c,b", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "b", -1));
        Assert.Equal("a | b | c", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "b", -1));
        Assert.Equal("a,b | c", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "b", -1));
        Assert.Equal("b | a | c", Show(rows));
        Assert.False(RowLayout.ShiftRow(rows, "b", -1)); // in cima
        Assert.False(RowLayout.ShiftRow(rows, "b", 0));
        Assert.False(RowLayout.ShiftRow(rows, "nope", 1));
    }

    [Fact]
    public void Shift_row_jumps_over_a_full_row_and_over_rows_with_nothing_on_screen()
    {
        var rows = Rows("x | a,b,c,d | h | e");
        Assert.True(RowLayout.ShiftRow(rows, "x", +1, Without("h")));
        Assert.Equal("a,b,c,d | x | h | e", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "x", +1, Without("h")));
        Assert.Equal("a,b,c,d | h | e,x", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "x", -1, Without("h")));
        Assert.Equal("a,b,c,d | h | x | e", Show(rows));
        Assert.True(RowLayout.ShiftRow(rows, "x", -1, Without("h")));
        Assert.Equal("x | a,b,c,d | h | e", Show(rows));
    }

    [Fact]
    public void Every_keyboard_move_can_be_seen()
    {
        // Da qualunque posto, ogni mossa riuscita cambia l'ordine o le righe dei riquadri a schermo.
        var visible = Without("h");
        var rows = Rows("a,h,b | c | d,e,f,g");
        string Seen() => string.Join("|", rows.Select(r => string.Join(",", r.Cards.Where(visible))).Where(r => r.Length > 0));
        foreach (var key in new[] { "a", "b", "c", "g" })
            foreach (var move in new (bool Row, int Delta)[] { (false, 1), (true, 1), (true, 1), (false, -1), (true, -1), (true, -1), (true, -1) })
            {
                var before = Seen();
                var moved = move.Row ? RowLayout.ShiftRow(rows, key, move.Delta, visible) : RowLayout.Shift(rows, key, move.Delta, visible);
                Assert.Equal(moved, Seen() != before);
                Assert.Equal(8, rows.Sum(r => r.Cards.Count));
                Assert.All(rows, r => Assert.True(r.Cards.Count(visible) <= RowLayout.MaxPerRow));
            }
    }

    // ---- larghezze ----

    [Fact]
    public void Resize_moves_width_between_two_cards_within_limits()
    {
        Assert.Equal([300.0, 200.0, 100.0], RowLayout.Resize([250, 250, 100], 0, 300, 100));
        Assert.Equal([400.0, 100.0], RowLayout.Resize([250, 250], 0, 480, 100));
        Assert.Equal([100.0, 400.0], RowLayout.Resize([250, 250], 0, 20, 100));
        Assert.Equal([250.0, 250.0], RowLayout.Resize([250, 250], 1, 300, 100)); // l'ultimo: nessun bordo da spostare
        Assert.Equal([60.0, 60.0], RowLayout.Resize([60, 60], 0, 10, 100));     // più stretti del minimo: a metà
    }

    [Fact]
    public void Widths_fill_the_row_and_a_one_plus_two_row_lines_up_with_a_row_of_three()
    {
        var three = RowLayout.Widths([1.0 / 3, 1.0 / 3, 1.0 / 3], 1000, 12, 160);
        var two = RowLayout.Widths([1.0 / 3, 2.0 / 3], 1000, 12, 160);
        Assert.Equal(1000 - 2 * 12, three.Sum(), 6);
        Assert.Equal(1000 - 12, two.Sum(), 6);
        Assert.Equal(three[0], two[0], 6);                       // stesso bordo destro del primo riquadro
        Assert.Equal(three[1] + 12 + three[2], two[1], 6);       // il secondo prende due parti e lo spazio fra loro
        Assert.Equal([1000.0], RowLayout.Widths([1], 1000, 12, 160));
        Assert.Empty(RowLayout.Widths([], 1000, 12, 160));
    }

    [Fact]
    public void Widths_never_go_below_the_minimum_while_there_is_room_for_all()
    {
        var widths = RowLayout.Widths([1, 1, 20], 800, 12, 160);
        Assert.Equal([160.0, 160.0, 456.0], widths.Select(w => Math.Round(w, 6)));
        // Due riquadri sotto il minimo in due tempi: il secondo ci scende solo dopo che il primo ha preso il suo.
        widths = RowLayout.Widths([1, 6, 20], 800, 12, 160);
        Assert.Equal(800 - 24, widths.Sum(), 6);
        Assert.All(widths, w => Assert.True(w >= 160 - 1e-6));
        Assert.True(widths[2] > widths[1]);
        // Senza posto per tutti al minimo, parti uguali.
        Assert.Equal([94.0, 94.0, 94.0], RowLayout.Widths([1, 1, 20], 306, 12, 160).Select(w => Math.Round(w, 6)));
        Assert.Equal([0.0, 0.0], RowLayout.Widths([1, 3], 5, 12, 160));
    }

    [Fact]
    public void Set_widths_writes_the_proportions_seen_and_gives_hidden_cards_an_average_part()
    {
        var rows = Rows("a,h,b");
        RowLayout.SetWidths(rows[0], ["a", "b"], [288, 688], 12);
        Assert.Equal("a,h,b(300:500:700)", Show(rows));
        // E tornano le stesse larghezze sullo schermo.
        var shares = RowLayout.Arrange(rows, Without("h")).Select(p => p.Share).ToArray();
        Assert.Equal([288.0, 688.0], RowLayout.Widths(shares, 988, 12, 160).Select(w => Math.Round(w, 6)));
        // Larghezze uguali: nessuna proporzione da ricordare.
        RowLayout.SetWidths(rows[0], ["a", "b"], [400, 400], 12);
        Assert.Equal("a,h,b", Show(rows));
        // Misure che non lo sono lasciano tutto com'è.
        rows[0].Weights = [1, 2, 3];
        RowLayout.SetWidths(rows[0], ["a", "b"], [400, 0], 12);
        RowLayout.SetWidths(rows[0], ["a"], [400, 300], 12);
        RowLayout.SetWidths(rows[0], [], [], 12);
        Assert.Equal("a,h,b(1:2:3)", Show(rows));
    }

    // ---- da una pagina che non era a righe ----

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
        ], 20);
        Assert.Equal("peer,rx(600:420) | chart,history(600:420) | table", Show(rows));
    }

    [Fact]
    public void From_bounds_never_puts_two_stacked_cards_in_one_row()
    {
        // Collegamento col cavo: un riquadro alto a sinistra e tre riquadri uno sopra l'altro a destra. Nella 1.3.0
        // «Personalizza» li metteva tutti e quattro in fila, e gli ultimi tre restavano larghi un quinto della pagina.
        var rows = RowLayout.FromBounds(
        [
            ("wired", 0, 0, 1180, 330),
            ("events", 1200, 0, 360, 70),
            ("networks", 1200, 82, 360, 68),
            ("options", 1200, 162, 360, 360),
        ], 12);
        Assert.Equal("wired,events(1192:372) | networks | options", Show(rows));
    }

    [Fact]
    public void From_bounds_takes_nearly_equal_widths_as_equal()
    {
        var rows = RowLayout.FromBounds([("a", 0, 0, 494, 100), ("b", 506, 0, 500, 100), ("c", 0, 110, 300, 100), ("d", 312, 110, 700, 100)], 12);
        Assert.Equal("a,b | c,d(312:712)", Show(rows));
    }

    [Fact]
    public void From_bounds_keeps_the_page_as_it_looked()
    {
        var rows = RowLayout.FromBounds([("a", 0, 0, 300, 100), ("b", 312, 0, 688, 100)], 12);
        var shares = RowLayout.Arrange(rows).Select(p => p.Share).ToArray();
        Assert.Equal([300.0, 688.0], RowLayout.Widths(shares, 1000, 12, 160).Select(w => Math.Round(w, 6)));
    }

    // ---- disposizione iniziale delle pagine di grafici ----

    [Fact]
    public void From_columns_fills_one_row_at_a_time_and_the_last_card_reaches_the_edge()
    {
        var rows = RowLayout.FromColumns(["a", "b", "c", "d", "e"], 3);
        Assert.Equal("a,b,c | d,e(1:2)", Show(rows));
        // Come si vede: «e» prende i due terzi che restano.
        Assert.Equal(2.0 / 3, RowLayout.Arrange(rows)[4].Share, 9);
    }

    [Fact]
    public void From_columns_gives_a_wide_card_a_row_of_its_own()
    {
        var rows = RowLayout.FromColumns(["a", "b", "c", "d"], 2, new HashSet<string> { "b" });
        Assert.Equal("a | b | c,d", Show(rows));
    }

    [Theory]
    [InlineData(0, "a | b | c")]
    [InlineData(1, "a | b | c")]
    [InlineData(2, "a,b | c")]
    [InlineData(9, "a,b,c(1:1:2)")] // quattro colonne al massimo: il terzo prende le due che restano
    public void From_columns_clamps_the_columns(int columns, string expected)
    {
        Assert.Equal(expected, Show(RowLayout.FromColumns(["a", "b", "c"], columns)));
    }

    [Fact]
    public void From_columns_without_cards_gives_no_rows()
    {
        Assert.Empty(RowLayout.FromColumns([], 2));
    }

    [Fact]
    public void Clone_copies_rows_so_that_a_working_copy_never_touches_the_saved_one()
    {
        var rows = Rows("a,b");
        rows[0].Weights = [1, 2];
        var copy = RowLayout.Clone(rows);
        copy[0].Cards.Add("c");
        copy[0].Weights![0] = 9;
        copy[0].Height = 100;
        Assert.Equal("a,b(1:2)", Show(rows));
    }
}
