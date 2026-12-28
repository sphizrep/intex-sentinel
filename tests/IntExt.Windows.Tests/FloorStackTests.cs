using System.Windows;
using System.Windows.Controls;
using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>
/// Una pagina con una tabella in fondo: quando sopra compare un riquadro a finestra ferma, la pagina deve cominciare a
/// scorrere. Nella 1.5.0 il risultato della prova di Internet spingeva lo storico fuori dalla finestra, senza barra.
/// </summary>
public class FloorStackTests
{
    [Fact]
    public void The_page_scrolls_when_a_card_appears_and_stops_when_it_goes() => Sta.Run(() =>
    {
        var card = new Border { Height = 400, Visibility = Visibility.Collapsed };
        var cards = new Grid { Children = { card } };
        var table = new Border { MinHeight = 200 };
        var scroll = new LowWindowScroll(new FloorStack(new Border { Height = 100 }, cards, table), 0);
        var size = new Size(800, 500);
        scroll.Measure(size);
        scroll.Arrange(new Rect(size));
        scroll.UpdateLayout();
        Assert.Equal(0, scroll.ScrollableHeight, 1);
        Assert.Equal(400, table.ActualHeight, 1); // la tabella riempie quello che resta

        card.Visibility = Visibility.Visible;
        scroll.UpdateLayout();
        Assert.Equal(200, scroll.ScrollableHeight, 1); // 100 + 400 + 200 in una finestra di 500
        Assert.Equal(200, table.ActualHeight, 1);

        card.Visibility = Visibility.Collapsed;
        scroll.UpdateLayout();
        Assert.Equal(0, scroll.ScrollableHeight, 1);
        Assert.Equal(400, table.ActualHeight, 1);
    });
}
