using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Sposta il contenuto di una pagina in una finestra a parte e lo riporta indietro. Il ritorno non dipende da com'è
/// fatta la finestra in quel momento: lo sfondo comune delle finestre (<see cref="Backdrop.Wrap"/>) ne avvolge il
/// contenuto dopo l'apertura, e cercare la cornice partendo dalla finestra faceva fallire il ritorno (1.2.4).
/// </summary>
public static class PageDetach
{
    /// <summary>Toglie il contenuto dalla pagina, mette l'avviso al suo posto e restituisce la cornice da dare alla finestra.</summary>
    public static Border Take(ContentControl page, UIElement content, UIElement placeholder)
    {
        page.Content = placeholder;
        return new Border { Child = content, Padding = new Thickness(20, 14, 20, 14) };
    }

    /// <summary>Riporta il contenuto nella pagina, ovunque si trovi in quel momento.</summary>
    public static void Return(Border frame, ContentControl page, UIElement content)
    {
        if (ReferenceEquals(frame.Child, content)) frame.Child = null;
        Release(content);
        page.Content = content;
    }

    /// <summary>Stacca un elemento da chi lo contiene, qualunque tipo di contenitore sia.</summary>
    internal static void Release(UIElement element)
    {
        var parent = LogicalTreeHelper.GetParent(element) ?? VisualTreeHelper.GetParent(element);
        switch (parent)
        {
            case Decorator d when ReferenceEquals(d.Child, element): d.Child = null; break;
            case Panel p: p.Children.Remove(element); break;
            case ContentControl c when ReferenceEquals(c.Content, element): c.Content = null; break;
        }
    }
}

/// <summary>
/// Elemento tolto dal suo pannello per mostrarlo in un'altra finestra, con il posto in cui rimetterlo. Serve alle
/// sezioni in una finestra a parte: righe di schede e pagine tornano nella finestra principale nello stesso ordine.
/// </summary>
public sealed class ElementMove
{
    private readonly Panel _home;
    private readonly int _index;

    private ElementMove(FrameworkElement element, Panel home, int index)
    {
        Element = element;
        _home = home;
        _index = index;
    }

    public FrameworkElement Element { get; }

    /// <summary>
    /// Toglie gli elementi dai loro pannelli. I posti si annotano tutti prima di togliere il primo, altrimenti gli
    /// indici di quelli successivi nello stesso pannello sarebbero già scalati. Chi non sta in un pannello resta dov'è.
    /// </summary>
    public static List<ElementMove> TakeAll(IEnumerable<FrameworkElement> elements)
    {
        var moves = new List<ElementMove>();
        foreach (var element in elements.Distinct())
            if (element.Parent is Panel home && home.Children.IndexOf(element) is >= 0 and var index)
                moves.Add(new ElementMove(element, home, index));
        foreach (var move in moves) move._home.Children.Remove(move.Element);
        return moves;
    }

    /// <summary>Rimette ogni elemento al suo posto, dal primo all'ultimo, ovunque si trovi in quel momento.</summary>
    public static void RestoreAll(IEnumerable<ElementMove> moves)
    {
        foreach (var move in moves.OrderBy(m => m._index))
        {
            if (ReferenceEquals(move.Element.Parent, move._home)) continue;
            PageDetach.Release(move.Element);
            move._home.Children.Insert(Math.Min(move._index, move._home.Children.Count), move.Element);
        }
    }
}
