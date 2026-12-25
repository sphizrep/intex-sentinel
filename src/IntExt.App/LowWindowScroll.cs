using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Pagine con tabelle e grafici divisi in altezza (0.23.0, schermi bassi dei portatili): finché la finestra è alta
/// abbastanza la pagina riempie lo spazio come prima; sotto <see cref="MinPageHeight"/> non si schiaccia più
/// (tabelle da una riga) ma scorre per intero. Il contenuto riceve sempre un'altezza precisa, così le tabelle
/// continuano a creare solo le righe visibili. Dalla 1.1.1 il minimo si calcola anche da solo (<see cref="FloorStack.FloorOf"/>):
/// parti fisse alla loro altezza più intestazione e ~9 righe per ogni tabella, qualunque sia la scala del testo o di Windows.
/// Le pagine con tabelle aggiunte nella 1.1.1 (anche quelle del file XAML) passano 0 come minimo fisso e measureFloor.
/// </summary>
internal sealed class LowWindowScroll : ScrollViewer
{
    private readonly FitBox _inner;
    private readonly bool _measureFloor;
    private double _viewport = double.PositiveInfinity;

    /// <param name="measureFloor">Calcola il minimo dalle tabelle della pagina (1.1.1), anche se la pagina non è una FloorStack.</param>
    public LowWindowScroll(UIElement page, double minPageHeight, bool measureFloor = false)
    {
        MinPageHeight = minPageHeight;
        _measureFloor = measureFloor;
        _inner = new FitBox(this) { Child = page };
        Content = _inner;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
    }

    public double MinPageHeight { get; }

    /// <summary>La pagina contiene righe della Modalità modifica (<see cref="RowsPanel"/>): il minimo si calcola anche se la pagina non lo chiedeva.</summary>
    private bool _rowsFloor;

    /// <summary>Chiamato da un <see cref="RowsPanel"/> appena entra nella pagina: la cornice che lo contiene ne rispetta il minimo e scorre.</summary>
    public static void MeasureFloorFor(DependencyObject element)
    {
        for (var e = VisualTreeHelper.GetParent(element); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is LowWindowScroll scroll)
            {
                if (!scroll._rowsFloor)
                {
                    scroll._rowsFloor = true;
                    scroll._inner.InvalidateMeasure();
                }
                return;
            }
    }

    /// <summary>La pagina dentro la cornice.</summary>
    public UIElement Page => _inner.Child;

    protected override Size MeasureOverride(Size constraint)
    {
        // L'altezza visibile: il contenuto la riceve come altezza precisa (dentro uno ScrollViewer avrebbe infinito).
        if (Math.Abs(constraint.Height - _viewport) > 0.5 && !(double.IsInfinity(constraint.Height) && double.IsInfinity(_viewport)))
        {
            _viewport = constraint.Height;
            _inner.InvalidateMeasure();
        }
        return base.MeasureOverride(constraint);
    }

    /// <summary>Il contenuto di una pagina, con o senza cornice.</summary>
    public static T? ViewOf<T>(ContentControl page) where T : class =>
        page.Content as T ?? (page.Content as LowWindowScroll)?.Page as T;

    /// <summary>Dà alla pagina l'altezza visibile, ma non meno del minimo fisso o di quello che chiede la pagina.</summary>
    private sealed class FitBox(LowWindowScroll owner) : Decorator
    {
        protected override Size MeasureOverride(Size available)
        {
            if (Child is null) return new Size();
            var viewport = double.IsInfinity(owner._viewport) ? owner.ActualHeight : owner._viewport;
            var height = Math.Max(viewport, owner.MinPageHeight);
            Child.Measure(new Size(available.Width, height));
            if ((Child is FloorStack || owner._measureFloor || owner._rowsFloor) && FloorStack.FloorOf(Child) is var need && need > height + 0.5)
            {
                height = need;
                Child.Measure(new Size(available.Width, height));
            }
            return new Size(Child.DesiredSize.Width, height);
        }

        protected override Size ArrangeOverride(Size final)
        {
            Child?.Arrange(new Rect(final));
            return final;
        }
    }
}
