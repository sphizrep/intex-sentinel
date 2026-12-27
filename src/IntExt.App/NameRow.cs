using System.Windows;
using System.Windows.Controls;

namespace IntExt.App;

/// <summary>
/// Un nome e, subito dopo, quello che lo riguarda (lo stato di un disco accanto al modello). Le parti dopo il nome
/// tengono la loro larghezza e gli restano attaccate; se il posto non basta è il nome ad accorciarsi con «…».
/// Prima lo stato era spinto all'estremità destra del riquadro, lontano dal nome a cui si riferisce (revisione della
/// 1.3.0: «Buono» in Dischi). Il primo figlio è il nome; la distanza fra le parti è il loro margine.
/// </summary>
internal sealed class NameRow : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double rest = 0, height = 0;
        for (var i = 1; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            rest += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        if (InternalChildren.Count == 0) return default;
        var name = InternalChildren[0];
        name.Measure(new Size(Math.Max(0, availableSize.Width - rest), availableSize.Height));
        return new Size(Math.Min(availableSize.Width, name.DesiredSize.Width + rest), Math.Max(height, name.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count == 0) return finalSize;
        double rest = 0;
        for (var i = 1; i < InternalChildren.Count; i++) rest += InternalChildren[i].DesiredSize.Width;
        var name = InternalChildren[0];
        var x = Math.Min(name.DesiredSize.Width, Math.Max(0, finalSize.Width - rest));
        name.Arrange(new Rect(0, 0, x, finalSize.Height));
        for (var i = 1; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, finalSize.Height));
            x += child.DesiredSize.Width;
        }
        return finalSize;
    }
}
