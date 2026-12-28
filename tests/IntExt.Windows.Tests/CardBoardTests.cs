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
                new LayoutRow { Cards = ["b"] },
                new LayoutRow { Cards = ["c", "a"] },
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
        Assert.All(board.CurrentRows(), row => Assert.Null(row.Weights)); // larghezze uguali; «e», da solo, riempie la sua riga
        foreach (var (key, _, card) in cards)
            Assert.True(IsInside(card, host), $"il riquadro «{key}» non è nella pagina");
    });

    [Fact]
    public void The_last_card_of_an_incomplete_initial_row_reaches_the_edge() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c", "d", "e");

        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        Assert.Equal(["a,b,c", "d,e"], Shape(board));
        Assert.Equal([1.0, 2.0], board.CurrentRows()[1].Weights!);
        // A schermo: il bordo fra «d» ed «e» è allineato con quello fra «a» e «b», ed «e» finisce dove finisce «c».
        Lay(host, 1000, 600);
        Close(Left(cards[1].Card, host), Left(cards[4].Card, host));
        Close(Right(cards[0].Card, host), Right(cards[3].Card, host));
        Close(Right(cards[2].Card, host), Right(cards[4].Card, host));
    });

    [Fact]
    public void The_cards_on_screen_share_the_whole_row_and_a_hidden_one_leaves_them_its_room() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c");
        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        Lay(host, 1000, 600);
        var width = PanelWidth(cards[0].Card);
        Assert.InRange(width, 900, 1000);
        foreach (var (_, _, card) in cards) Close((width - 2 * Gap) / 3, card.ActualWidth);
        Close(width, Right(cards[2].Card, host) - Left(cards[0].Card, host));

        board.Apply(new PageEdit { Hidden = ["b"] });
        Lay(host, 1000, 600);
        Close((width - Gap) / 2, cards[0].Card.ActualWidth);
        Close((width - Gap) / 2, cards[2].Card.ActualWidth);
        Close(width, Right(cards[2].Card, host) - Left(cards[0].Card, host));
        Close(Gap, Left(cards[2].Card, host) - Right(cards[0].Card, host));
    });

    [Fact]
    public void Chosen_widths_and_heights_of_a_row_are_what_the_page_shows() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit
        {
            Rows = [new LayoutRow { Cards = ["a", "b"], Weights = [1, 3], Height = 220 }, new LayoutRow { Cards = ["c"] }],
        };
        var (host, cards) = Cards("a", "b", "c");
        var board = new CardBoard(settings, Page, host, 1, cards);

        Lay(host, 1000, 600);
        var width = PanelWidth(cards[0].Card);
        Assert.Equal(["a,b", "c"], Shape(board));
        Close((width + Gap) / 4 - Gap, cards[0].Card.ActualWidth);
        Close(3 * (width + Gap) / 4 - Gap, cards[1].Card.ActualWidth);
        Close(220, cards[0].Card.ActualHeight);
        Close(220, cards[1].Card.ActualHeight);
        Close(width, cards[2].Card.ActualWidth);
        Close(220 + Gap, Top(cards[2].Card, host) - Top(cards[0].Card, host));
    });

    [Fact]
    public void In_a_narrow_page_the_cards_of_a_row_go_one_under_the_other() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c");
        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        Lay(host, 500, 900);
        var width = PanelWidth(cards[0].Card);
        Assert.Equal(["a,b,c"], Shape(board)); // le righe scelte restano quelle: è la finestra a essere stretta
        foreach (var (_, _, card) in cards)
        {
            Close(width, card.ActualWidth);
            Close(Left(cards[0].Card, host), Left(card, host));
        }
        Assert.True(Top(cards[0].Card, host) < Top(cards[1].Card, host) && Top(cards[1].Card, host) < Top(cards[2].Card, host));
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
    public void A_card_this_pc_has_nothing_to_show_in_leaves_the_page_without_being_listed_as_hidden() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "npu", "c");
        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        board.SetPresent("npu", false);

        Assert.False(IsInside(cards[1].Card, host));
        Assert.Equal(["a", "c"], board.Cards.Select(c => c.Key)); // «Personalizza» non lo elenca nemmeno fra i nascosti
        Assert.Equal(["a,npu,c"], Shape(board)); // nelle righe tiene il suo posto

        board.SetPresent("npu", true);

        Assert.True(IsInside(cards[1].Card, host));
        Assert.Equal(["a", "npu", "c"], board.Cards.Select(c => c.Key));
    });

    [Fact]
    public void A_page_is_never_empty_even_if_the_only_card_left_out_of_the_hidden_ones_is_missing_on_this_pc() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit { Hidden = ["a"] };
        var (host, cards) = Cards("a", "npu");
        var board = new CardBoard(settings, Page, host, 2, cards);
        Assert.False(IsInside(cards[0].Card, host));

        board.SetPresent("npu", false);

        Assert.True(IsInside(cards[0].Card, host));
        Assert.All(board.Cards, c => Assert.False(c.Hidden));
    });

    [Fact]
    public void Cards_the_saved_rows_do_not_know_go_to_the_end_and_unknown_ones_are_ignored() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.PageEdits[Page] = new PageEdit
        {
            Rows = [new LayoutRow { Cards = ["b", "tolto in una versione nuova", "a"], Weights = [1, 5, 2] }],
        };
        var (host, cards) = Cards("a", "b", "nuovo");

        var board = new CardBoard(settings, Page, host, 2, cards);

        var shape = Shape(board);
        Assert.Equal("b,a", shape[0]);
        Assert.Equal("nuovo", shape[^1]);
        Assert.Equal([1.0, 2.0], board.CurrentRows()[0].Weights!); // con il riquadro se ne va anche la sua proporzione
        Assert.True(IsInside(cards[2].Card, host));
    });

    [Fact]
    public void Applying_another_arrangement_moves_the_cards_and_none_goes_back_to_the_initial_one() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b", "c");
        var board = new CardBoard(new UiSettings(), Page, host, 3, cards);

        board.Apply(new PageEdit { Hidden = ["c"], Rows = [new LayoutRow { Cards = ["c"] }, new LayoutRow { Cards = ["b", "a"] }] });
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

    /// <summary>
    /// Un riquadro con un testo scritto a pezzi (i nodi di «Propagazione»: sigla in grassetto e nome della rete): le righe
    /// si misurano lo stesso. Nella 1.5.1 la misura lanciava un'eccezione e «Personalizza» su quella vista chiudeva l'app.
    /// </summary>
    [Fact]
    public void A_card_with_a_text_made_of_pieces_is_laid_out() => Sta.Run(() =>
    {
        var (host, cards) = Cards("a", "b");
        var label = new TextBlock();
        label.Inlines.Add(new System.Windows.Documents.Run("AS64500") { FontWeight = FontWeights.SemiBold });
        label.Inlines.Add(new System.Windows.Documents.Run(" Esempio"));
        ((Border)cards[0].Card).Child = new StackPanel { Children = { label } };

        _ = new CardBoard(new UiSettings(), Page, host, 1, cards) { FitContent = true };
        Lay(host, 800, 600);

        Assert.True(cards[0].Card.ActualHeight > 0);
    });

    private static (Grid Host, (string Key, string Title, FrameworkElement Card)[] Cards) Cards(params string[] keys) =>
        (new Grid(), keys.Select(k => (k, k, (FrameworkElement)new Border())).ToArray());

    /// <summary>Le righe mostrate, ognuna come elenco dei suoi riquadri.</summary>
    private static string[] Shape(CardBoard board) => board.CurrentRows().Select(r => string.Join(",", r.Cards)).ToArray();

    /// <summary>Spazio fra due riquadri e fra due righe (RowsPanel.Gap, che da qui non si vede).</summary>
    private const double Gap = 12;

    /// <summary>Dispone la pagina come farebbe una finestra con quello spazio.</summary>
    private static void Lay(FrameworkElement host, double width, double height)
    {
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
    }

    /// <summary>Larghezza del pannello delle righe in cui sta il riquadro (tolta un'eventuale barra di scorrimento).</summary>
    private static double PanelWidth(FrameworkElement card) => ((FrameworkElement)VisualTreeHelper.GetParent(card)).ActualWidth;

    private static double Left(FrameworkElement card, UIElement host) => card.TranslatePoint(new Point(0, 0), host).X;
    private static double Top(FrameworkElement card, UIElement host) => card.TranslatePoint(new Point(0, 0), host).Y;
    private static double Right(FrameworkElement card, UIElement host) => Left(card, host) + card.ActualWidth;

    private static void Close(double expected, double actual) => Assert.InRange(actual, expected - 1, expected + 1);

    private static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = LogicalTreeHelper.GetParent(e) ?? VisualTreeHelper.GetParent(e))
            if (ReferenceEquals(e, ancestor)) return true;
        return false;
    }
}
