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

    /// <summary>
    /// Pannelli a righe (<see cref="RowsPanel"/>) che la pagina contiene adesso: finché ce n'è uno il minimo si calcola
    /// anche se la pagina non lo chiedeva; tolte le righe la pagina torna a misurarsi come prima.
    /// </summary>
    private int _rowsPanels;

    /// <summary>True se la pagina può diventare più alta della finestra, per rispettare i suoi minimi.</summary>
    private bool MeasuresFloor => _inner.Child is FloorStack || _measureFloor || _rowsPanels > 0;

    /// <summary>
    /// Un <see cref="RowsPanel"/> è entrato nella pagina: la cornice che lo contiene (null se la pagina non ne ha) da
    /// adesso ne rispetta il minimo e scorre. Il pannello la tiene, per <see cref="RowsLeft"/> e <see cref="FloorChanged"/>.
    /// </summary>
    public static LowWindowScroll? RowsEntered(Visual panel)
    {
        for (var e = VisualTreeHelper.GetParent(panel); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is LowWindowScroll scroll)
            {
                scroll._rowsPanels++;
                scroll.Recount(VisualTreeHelper.GetParent(panel));
                return scroll;
            }
        return null;
    }

    /// <summary>Il pannello a righe è uscito dalla pagina: <paramref name="from"/> è dove stava.</summary>
    public void RowsLeft(DependencyObject? from)
    {
        _rowsPanels = Math.Max(0, _rowsPanels - 1);
        Recount(from);
    }

    /// <summary>
    /// Alle righe serve un'altezza diversa da prima, di più o di meno: la cornice rifà i conti. Senza, una riga
    /// allungata oltre la finestra restava tagliata (il pannello non può chiedere più dello spazio che ha, quindi nessuno
    /// si accorgeva di niente), e una pagina tornata corta restava alta, finché non cambiava la finestra.
    /// </summary>
    public void FloorChanged(Visual panel) => Recount(VisualTreeHelper.GetParent(panel));

    /// <summary>
    /// Fa rimisurare tutto quello che sta fra un elemento e la cornice, lui compreso: chi sta in mezzo può tenere da
    /// parte il suo minimo dall'ultima misura (una <see cref="FloorStack"/>), e la cornice lo leggerebbe vecchio. Chi è
    /// già a metà della sua misura non viene toccato: sta per leggere i numeri nuovi da sé.
    /// </summary>
    private void Recount(DependencyObject? from)
    {
        var chain = new List<UIElement>();
        for (var e = from; e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (e is UIElement element) chain.Add(element);
            if (!ReferenceEquals(e, _inner)) continue;
            foreach (var c in chain) c.InvalidateMeasure();
            return;
        }
        _inner.InvalidateMeasure();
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
            if (owner.MeasuresFloor && FloorStack.FloorOf(Child) is var need && need > height + 0.5)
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
