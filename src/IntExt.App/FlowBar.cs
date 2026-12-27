using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Barra di comandi che va a capo per bene (revisione della 1.3.0). Con un WrapPanel la riga nuova cominciava rientrata
/// del margine sinistro del primo comando andato a capo e stava attaccata alla riga sopra. Qui il margine sinistro di un
/// comando è la distanza da quello che lo precede sulla stessa riga: a inizio riga non conta, e fra una riga e l'altra
/// c'è <see cref="LineGap"/>. I comandi che devono restare insieme vanno uniti con <see cref="UiParts.Together"/>.
/// </summary>
internal sealed class FlowBar : Panel
{
    /// <summary>Spazio fra una riga e la successiva.</summary>
    public double LineGap { get; set; } = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var each = new Size(availableSize.Width, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren) child.Measure(each);
        double width = 0, height = 0;
        var lines = Break(availableSize.Width);
        foreach (var line in lines)
        {
            width = Math.Max(width, line.Width);
            height += line.Height;
        }
        height += LineGap * Math.Max(0, lines.Count - 1);
        return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var line in Break(finalSize.Width))
        {
            var x = -Lead(line.Items[0]);
            foreach (var child in line.Items)
            {
                var width = child.DesiredSize.Width;
                child.Arrange(new Rect(x, y, width, line.Height));
                x += width;
            }
            y += line.Height + LineGap;
        }
        return finalSize;
    }

    private sealed record Line(List<UIElement> Items, double Width, double Height);

    /// <summary>Divide i comandi visibili in righe larghe al più <paramref name="room"/>; un comando più largo sta da solo.</summary>
    private List<Line> Break(double room)
    {
        var lines = new List<Line>();
        List<UIElement>? items = null;
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (items is not null && width + size.Width > room + 0.5)
            {
                lines.Add(new Line(items, width, height));
                items = null;
            }
            if (items is null)
            {
                items = [child];
                width = size.Width - Lead(child);
                height = size.Height;
            }
            else
            {
                items.Add(child);
                width += size.Width;
                height = Math.Max(height, size.Height);
            }
        }
        if (items is not null) lines.Add(new Line(items, width, height));
        return lines;
    }

    /// <summary>Il margine sinistro del comando: la distanza da chi lo precede, che a inizio riga non serve.</summary>
    private static double Lead(UIElement child) =>
        child is FrameworkElement { Margin.Left: > 0 } element ? Math.Min(element.Margin.Left, child.DesiredSize.Width) : 0;
}
