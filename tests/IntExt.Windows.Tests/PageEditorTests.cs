using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.App;
using IntExt.Core;

namespace IntExt.Windows.Tests;

/// <summary>
/// Riquadri nascosti con la × nelle pagine senza grafici. Chi nasconde è l'utente, ma anche la pagina mostra e toglie i
/// suoi riquadri per conto suo (l'altra vista di una scheda, un dato che arriva): le due cose non si devono pestare i piedi.
/// Un riquadro tolto con la × resta tolto, e quando si rimette torna come lo vuole la pagina in quel momento.
/// </summary>
public class PageEditorTests
{
    [Fact]
    public void A_card_hidden_with_the_cross_stays_hidden_when_its_page_would_show_it() => Sta.Run(() =>
    {
        var (page, a, b) = Page();
        b.ShowCard(false); // la pagina parte sulla prima vista

        PageEditor.Apply(page, new PageEdit { Hidden = ["b"] });
        b.ShowCard(true); // e passa alla seconda

        Assert.Equal(Visibility.Collapsed, b.Visibility);
        Assert.Equal(Visibility.Visible, a.Visibility);
    });

    [Fact]
    public void A_card_put_back_returns_as_its_page_wants_it_now_and_not_as_it_was_when_hidden() => Sta.Run(() =>
    {
        var (page, _, b) = Page();

        // Nascosto mentre la pagina lo mostrava; intanto la pagina passa all'altra vista.
        b.ShowCard(true);
        PageEditor.Apply(page, new PageEdit { Hidden = ["b"] });
        b.ShowCard(false);
        PageEditor.Apply(page, new PageEdit());
        Assert.Equal(Visibility.Collapsed, b.Visibility); // non ricompare nella vista sbagliata
        b.ShowCard(true);
        Assert.Equal(Visibility.Visible, b.Visibility);

        // Al contrario: nascosto mentre la pagina non lo mostrava, rimesso quando lo mostra.
        b.ShowCard(false);
        PageEditor.Apply(page, new PageEdit { Hidden = ["b"] });
        b.ShowCard(true);
        Assert.Equal(Visibility.Collapsed, b.Visibility);
        PageEditor.Apply(page, new PageEdit());
        Assert.Equal(Visibility.Visible, b.Visibility); // non resta nascosto nella vista giusta
    });

    [Fact]
    public void A_card_that_follows_its_style_or_a_binding_follows_it_again_once_put_back() => Sta.Run(() =>
    {
        var (page, a, b) = Page();
        // «a» si chiude da solo, per stile, quando non ha niente dentro (come le schede delle liste senza liste).
        var style = new Style(typeof(Border));
        var empty = new Trigger { Property = FrameworkElement.TagProperty, Value = null };
        empty.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        style.Triggers.Add(empty);
        a.Style = style;
        a.Tag = "pieno";
        // «b» ha la visibilità collegata a un dato.
        var data = new Border();
        b.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(UIElement.Visibility)) { Source = data });

        PageEditor.Apply(page, new PageEdit { Hidden = ["a", "b"] });
        Assert.Equal(Visibility.Collapsed, a.Visibility);
        Assert.Equal(Visibility.Collapsed, b.Visibility);
        PageEditor.Apply(page, new PageEdit());

        Assert.Equal(Visibility.Visible, a.Visibility);
        a.Tag = null;
        Assert.Equal(Visibility.Collapsed, a.Visibility); // decide di nuovo lo stile
        Assert.Equal(Visibility.Visible, b.Visibility);
        data.Visibility = Visibility.Collapsed;
        Assert.Equal(Visibility.Collapsed, b.Visibility); // il collegamento c'è ancora
    });

    [Fact]
    public void A_grid_row_closes_for_a_card_hidden_with_the_cross_and_not_for_one_its_page_took_away() => Sta.Run(() =>
    {
        var (page, _, b) = Page();
        var row = page.RowDefinitions[1];

        PageEditor.Apply(page, new PageEdit { Hidden = ["b"] });
        Assert.Equal(new GridLength(0), row.Height); // niente buco dove stava il riquadro

        PageEditor.Apply(page, new PageEdit());
        Assert.True(row.Height.IsStar);

        // Una riga che la pagina svuota da sola resta sua: quando la riempie di nuovo nessuno passerebbe a riaprirla.
        b.ShowCard(false);
        PageEditor.Apply(page, new PageEdit());
        Assert.True(row.Height.IsStar);
    });

    [Fact]
    public void A_container_with_a_name_is_one_card_with_everything_inside() => Sta.Run(() =>
    {
        // Come i dischi: i riquadri dentro nascono e spariscono a ogni lettura, il blocco resta lo stesso.
        var block = new StackPanel().CardId("disks", "Dischi");
        block.Children.Add(new Border().CardId("dentro"));
        var page = new StackPanel();
        page.Children.Add(block);
        page.Children.Add(new Border().CardId("alerts"));

        var regions = PageEditor.Regions(page);

        Assert.Equal(["disks", "alerts"], regions.Select(r => r.Key));
        Assert.Equal("Dischi", regions[0].Title);

        PageEditor.Apply(page, new PageEdit { Hidden = ["disks"] });
        block.Children.Clear();
        block.Children.Add(new Border()); // una nuova lettura rifà i riquadri dentro
        Assert.Equal(Visibility.Collapsed, block.Visibility);
    });

    [Fact]
    public void Chart_pages_of_another_thread_are_left_alone()
    {
        // Come quando le prove girano insieme: ognuna ha il suo thread, e le pagine di grafici delle altre sono ancora vive.
        // Guardarne gli elementi da qui farebbe fallire la ricerca dei riquadri (successo alla prima build su Windows).
        CardBoard? other = null;
        Sta.Run(() => other = new CardBoard(new UiSettings(), "NavTest", new Grid(), 1, ("x", "x", new Border())));
        Sta.Run(() =>
        {
            var (page, _, _) = Page();

            Assert.Equal(["a", "b"], PageEditor.Regions(page).Select(r => r.Key));
            Assert.DoesNotContain(other, CardBoard.Live());
        });
        GC.KeepAlive(other);
    }

    /// <summary>Una pagina a griglia con due riquadri, uno per riga: «a» sopra, «b» sotto.</summary>
    private static (Grid Page, Border A, Border B) Page()
    {
        var page = new Grid();
        page.RowDefinitions.Add(new RowDefinition());
        page.RowDefinitions.Add(new RowDefinition());
        var a = new Border().CardId("a");
        var b = new Border().CardId("b");
        Grid.SetRow(b, 1);
        page.Children.Add(a);
        page.Children.Add(b);
        return (page, a, b);
    }
}
