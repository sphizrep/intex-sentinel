using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.App;
using IntExt.Core;

namespace IntExt.Windows.Tests;

/// <summary>
/// Pagine di riquadri "secondo il contenuto" (Sentinella e router) con le righe scelte in Modalità modifica: nella 1.2.5,
/// al riavvio, i riquadri restavano fuori dalle loro cornici e la pagina mostrava solo le frecce.
/// </summary>
public class CardBoardTests
{
    [Fact]
    public void Cards_are_inside_the_page_when_fit_content_is_set_on_saved_rows() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        settings.Boards["test.fit"] = new BoardLayout
        {
            Columns = 1,
            Order = ["a", "b", "c"],
            Rows =
            [
                new LayoutRow { Columns = 1, Cards = ["b"] },
                new LayoutRow { Columns = 2, Cards = ["c", "a"] },
            ],
        };
        var host = new Grid();
        var cards = new[] { "a", "b", "c" }.Select(k => (k, k, (FrameworkElement)new Border())).ToArray();

        var board = new CardBoard(settings, new LayoutStore(settings), "test.fit", host, 1, cards);
        board.FitContent = true;

        Assert.True(board.RowsMode);
        foreach (var (key, _, card) in cards)
        {
            Assert.True(IsInside(card, host), $"il riquadro «{key}» non è nella pagina");
            Assert.False(card.Parent?.GetType().Name == "RowsPanel", $"il riquadro «{key}» è rimasto fuori dalla sua cornice");
            Assert.Equal(Visibility.Visible, card.Visibility);
        }
    });

    [Fact]
    public void Cards_are_inside_the_page_when_fit_content_is_set_without_rows() => Sta.Run(() =>
    {
        var settings = new UiSettings();
        var host = new Grid();
        var cards = new[] { "a", "b" }.Select(k => (k, k, (FrameworkElement)new Border())).ToArray();

        var board = new CardBoard(settings, new LayoutStore(settings), "test.fit2", host, 1, cards);
        board.FitContent = true;

        foreach (var (key, _, card) in cards)
            Assert.True(IsInside(card, host), $"il riquadro «{key}» non è nella pagina");
    });

    private static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = LogicalTreeHelper.GetParent(e) ?? VisualTreeHelper.GetParent(e))
            if (ReferenceEquals(e, ancestor)) return true;
        return false;
    }
}
