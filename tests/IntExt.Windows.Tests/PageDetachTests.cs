using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using IntExt.App;

namespace IntExt.Windows.Tests;

/// <summary>
/// «Apri in una finestra a parte»: la pagina deve tornare nella finestra principale anche dopo che lo sfondo comune
/// ha avvolto il contenuto della finestra (nella 1.2.4 il ritorno falliva per ogni pagina e restava l'avviso).
/// </summary>
public class PageDetachTests
{
    [Fact]
    public void Page_returns_after_the_backdrop_wrapped_the_window_content() => OnSta(() =>
    {
        var content = new TextBlock { Text = "pagina" };
        var page = new ContentControl { Content = content };
        var placeholder = new StackPanel();

        var frame = PageDetach.Take(page, content, placeholder);
        Assert.Same(placeholder, page.Content);
        var window = new Window { Content = frame };
        Assert.True(Backdrop.Wrap(window));
        Assert.IsNotType<Border>(window.Content); // la condizione che faceva fallire il vecchio codice

        PageDetach.Return(frame, page, content);

        Assert.Same(content, page.Content);
        Assert.Null(frame.Child);
    });

    [Fact]
    public void Page_returns_when_the_window_content_was_never_wrapped() => OnSta(() =>
    {
        var content = new TextBlock();
        var page = new ContentControl { Content = content };
        var frame = PageDetach.Take(page, content, new StackPanel());
        _ = new Window { Content = frame };

        PageDetach.Return(frame, page, content);

        Assert.Same(content, page.Content);
    });

    [Fact]
    public void Page_returns_even_if_the_content_was_moved_to_another_container() => OnSta(() =>
    {
        var content = new TextBlock();
        var page = new ContentControl { Content = content };
        var frame = PageDetach.Take(page, content, new StackPanel());
        frame.Child = null;
        var elsewhere = new Grid();
        elsewhere.Children.Add(content);

        PageDetach.Return(frame, page, content);

        Assert.Same(content, page.Content);
        Assert.Empty(elsewhere.Children);
    });

    [Fact]
    public void Backdrop_wraps_a_window_only_once() => OnSta(() =>
    {
        var window = new Window { Content = new Border() };
        Assert.True(Backdrop.Wrap(window));
        Assert.False(Backdrop.Wrap(window));
    });

    /// <summary>Gli elementi di WPF vogliono un thread STA; le prove di xUnit girano su thread MTA.</summary>
    private static void OnSta(Action test)
    {
        if (!OperatingSystem.IsWindows()) return;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

/// <summary>Sezioni in una finestra a parte: righe e pagine tornano nei loro pannelli nello stesso ordine.</summary>
public class ElementMoveTests
{
    [Fact]
    public void Elements_come_back_in_their_original_order() => Sta.Run(() =>
    {
        var panel = new Grid();
        var items = Enumerable.Range(0, 6).Select(i => new Border { Tag = i }).ToList();
        foreach (var item in items) panel.Children.Add(item);

        // Tolti in ordine sparso, come le pagine di una sezione in mezzo alle altre.
        var moves = ElementMove.TakeAll([items[4], items[1], items[3]]);
        Assert.Equal(new object[] { 0, 2, 5 }, panel.Children.OfType<Border>().Select(b => b.Tag));
        var elsewhere = new StackPanel();
        foreach (var move in moves) elsewhere.Children.Add(move.Element);

        ElementMove.RestoreAll(moves);

        Assert.Equal(new object[] { 0, 1, 2, 3, 4, 5 }, panel.Children.OfType<Border>().Select(b => b.Tag));
        Assert.Empty(elsewhere.Children);
    });

    [Fact]
    public void Elements_from_different_panels_go_back_to_their_own_panel() => Sta.Run(() =>
    {
        var rows = new StackPanel();
        var pages = new Grid();
        var row = new StackPanel();
        var before = new Border();
        var page = new Border();
        rows.Children.Add(before);
        rows.Children.Add(row);
        pages.Children.Add(page);

        var moves = ElementMove.TakeAll([row, page]);
        Assert.Single(rows.Children);
        Assert.Empty(pages.Children);
        var window = new Window { Content = new Grid { Children = { row, page } } };
        Assert.True(Backdrop.Wrap(window));

        ElementMove.RestoreAll(moves);

        Assert.Same(row, rows.Children[1]);
        Assert.Same(page, pages.Children[0]);
    });

    [Fact]
    public void An_element_outside_a_panel_is_left_where_it_is() => Sta.Run(() =>
    {
        var content = new Border();
        var holder = new ContentControl { Content = content };

        Assert.Empty(ElementMove.TakeAll([content]));
        Assert.Same(content, holder.Content);
    });

    [Fact]
    public void Restoring_twice_changes_nothing() => Sta.Run(() =>
    {
        var panel = new StackPanel();
        var a = new Border();
        var b = new Border();
        panel.Children.Add(a);
        panel.Children.Add(b);
        var moves = ElementMove.TakeAll([a]);

        ElementMove.RestoreAll(moves);
        ElementMove.RestoreAll(moves);

        Assert.Equal(new UIElement[] { a, b }, panel.Children.OfType<UIElement>());
    });
}

/// <summary>Gli elementi di WPF vogliono un thread STA; le prove di xUnit girano su thread MTA.</summary>
internal static class Sta
{
    public static void Run(Action test)
    {
        if (!OperatingSystem.IsWindows()) return;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
