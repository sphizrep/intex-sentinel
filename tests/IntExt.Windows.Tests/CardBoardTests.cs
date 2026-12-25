using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.App;
using IntExt.Core;

namespace IntExt.Windows.Tests;

/// <summary>
/// Pagine di grafici: mostrano la disposizione della loro pagina (righe e riquadri nascosti scelti in «Personalizza»),
/// la stessa voce che usano le altre pagine. Nella 1.2.5, con le righe salvate, i riquadri di Sentinella e router
/// restavano fuori dalla pagina al riavvio: le prime prove tengono fermo quel caso.
/// </summary>
public class CardBoardTests
{
    private const string Page = "NavTest";

    [Fact]
    public void Saved_rows_of_the_page_are_shown_at_once() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit
        {
            Rows =
            [
                new LayoutRow { Columns = 1, Cards = ["b"] },
                new LayoutRow { Columns = 2, Cards = ["c", "a"] },
            ],
        };
        var (host, cards) = Cards("a", "b", "c");

        var board = new CardBoard(settings, Page, host, 1, cards) { FitContent = true };

        Assert.Equal(["b", "c,a"], Shape(board));
        foreach (var (key, _, card) in cards)
        {
            Assert.True(IsInside(card, host), $"il riquadro «{key}» non è nella pagina");
            Assert.Equal("RowsPanel", VisualTreeHelper.GetParent(card)?.GetType().Name); // nel pannello delle righe, senza cornici in mezzo
            Assert.Equal(Visibility.Visible, card.Visibility);
        }
    });

    [Fact]
    public void Without_a_saved_arrangement_the_cards_fill_the_initial_columns() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c", "d", "e");

        var board = new CardBoard(new UiSettings(), Page, host, 2, cards);

        Assert.Equal(["a,b", "c,d", "e"], Shape(board));
        Assert.All(board.CurrentRows().Rows, row => Assert.Equal(2, row.Columns));
        foreach (var (key, _, card) in cards)
            Assert.True(IsInside(card, host), $"il riquadro «{key}» non è nella pagina");
    });

    [Fact]
    public void A_hidden_card_leaves_the_page_and_keeps_its_place_in_the_rows() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit { Hidden = ["b", "non c'è più"] };
        var (host, cards) = Cards("a", "b", "c");

        var board = new CardBoard(settings, Page, host, 3, cards);

        Assert.False(IsInside(cards[1].Card, host));
        Assert.True(IsInside(cards[0].Card, host));
        Assert.Equal(["a,b,c"], Shape(board));
        Assert.Equal([false, true, false], board.Cards.Select(c => c.Hidden));
    });

    [Fact]
    public void A_page_is_never_empty_even_if_every_card_is_saved_as_hidden() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit { Hidden = ["a", "b"] };
        var (host, cards) = Cards("a", "b");

        var board = new CardBoard(settings, Page, host, 2, cards);

        Assert.All(cards, c => Assert.True(IsInside(c.Card, host)));
        Assert.All(board.Cards, c => Assert.False(c.Hidden));
    });

    [Fact]
    public void Cards_the_saved_rows_do_not_know_go_to_the_end_and_unknown_ones_are_ignored() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit
        {
            Rows = [new LayoutRow { Columns = 2, Cards = ["b", "tolto in una versione nuova", "a"] }],
            Spans = new() { ["tolto in una versione nuova"] = 2 },
        };
        var (host, cards) = Cards("a", "b", "nuovo");

        var board = new CardBoard(settings, Page, host, 2, cards);

        var shape = Shape(board);
        Assert.Equal("b,a", shape[0]);
        Assert.Equal("nuovo", shape[^1]);
        Assert.Empty(board.CurrentRows().Spans);
        Assert.True(IsInside(cards[2].Card, host));
    });

    [Fact]
    public void Applying_another_arrangement_moves_the_cards_and_none_goes_back_to_the_initial_one() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c");
        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        board.Apply(new PageEdit { Hidden = ["c"], Rows = [new LayoutRow { Columns = 1, Cards = ["c"] }, new LayoutRow { Columns = 2, Cards = ["b", "a"] }] });
        Assert.Equal(["c", "b,a"], Shape(board));
        Assert.False(IsInside(cards[2].Card, host));

        board.Apply(null);
        Assert.Equal(["a,b,c"], Shape(board));
        Assert.True(IsInside(cards[2].Card, host));
    });

    [Fact]
    public void Revealing_a_hidden_card_puts_it_back_also_in_the_saved_arrangement() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit { Hidden = ["b"] };
        var (host, cards) = Cards("a", "b");
        var board = new CardBoard(settings, Page, host, 2, cards);

        Assert.True(board.Reveal("b"));

        Assert.True(IsInside(cards[1].Card, host));
        Assert.False(settings.PageEdits.ContainsKey(Page)); // non resta una voce vuota
        Assert.False(board.Reveal("b")); // già visibile: niente da salvare
        Assert.False(board.Reveal("a"));
    });

    private static (Grid Host, (string Key, string Title, FrameworkElement Card)[] Cards) Cards(params string[] keys) =>
        (new Grid(), keys.Select(k => (k, k, (FrameworkElement)new Border())).ToArray());

    /// <summary>Le righe mostrate, ognuna come elenco dei suoi riquadri.</summary>
    private static string[] Shape(CardBoard board) => board.CurrentRows().Rows.Select(r => string.Join(",", r.Cards)).ToArray();

    private static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = LogicalTreeHelper.GetParent(e) ?? VisualTreeHelper.GetParent(e))
            if (ReferenceEquals(e, ancestor)) return true;
        return false;
    }
}
