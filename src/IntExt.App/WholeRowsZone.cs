using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Una zona che scorre dentro la pagina e che, da ferma, non finisce a metà di una riga. Quando il contenuto non sta
/// tutto, la zona si accorcia fino all'ultimo confine fra due righe che entra nello spazio che la pagina le dà: sotto
/// restano pochi pixel vuoti (meno di una riga) e una linea sottile, che dice che il contenuto continua. Fino alla 1.3.0
/// la colonna destra di Rete › Panoramica tagliava a metà l'ultimo avviso e niente, oltre alla barra sottile, faceva
/// capire che sotto c'era altro. Mentre si scorre le righe passano sotto il bordo, come in ogni elenco.
/// Quali sono le righe lo dicono i pannelli segnati con <see cref="Rows{T}"/>: la zona finisce dopo uno dei loro figli.
/// È la stessa regola delle tabelle (<see cref="WholeRows"/>), per gli elenchi fatti di pannelli.
/// </summary>
public sealed class WholeRowsZone : Decorator
{
    private static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached("Rows", typeof(bool), typeof(WholeRowsZone));

    /// <summary>I figli di questo pannello sono righe intere (o riquadri interi): la zona può finire dopo uno di loro, mai dentro.</summary>
    public static T Rows<T>(T panel) where T : Panel
    {
        panel.SetValue(RowsProperty, true);
        return panel;
    }

    private readonly ScrollViewer _scroll;

    public WholeRowsZone(ScrollViewer scroll)
    {
        _scroll = scroll;
        scroll.VerticalAlignment = VerticalAlignment.Top;
        Child = scroll;
        SizeChanged += (_, e) => { if (e.HeightChanged) Fit(); };
        scroll.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange != 0) Fit();
            InvalidateVisual(); // la linea c'è solo finché sotto resta qualcosa
        };
        // Solo mentre è a schermo: la linea prende il colore del tema.
        Loaded += (_, _) => { ThemeManager.Changed -= InvalidateVisual; ThemeManager.Changed += InvalidateVisual; };
        Unloaded += (_, _) => ThemeManager.Changed -= InvalidateVisual;
    }

    /// <summary>Altezza della zona: tutta quella che ha se il contenuto ci sta, altrimenti fino all'ultima riga intera.</summary>
    private void Fit()
    {
        var room = ActualHeight - _scroll.Margin.Top - _scroll.Margin.Bottom;
        if (room <= 0 || _scroll.Content is not FrameworkElement content) return;
        var frame = _scroll.Padding.Top + _scroll.Padding.Bottom;
        var height = _scroll.ExtentHeight + frame <= room + 0.5 ? double.PositiveInfinity : Cut(content, room - frame) + frame;
        if (double.IsPositiveInfinity(height) ? !double.IsPositiveInfinity(_scroll.MaxHeight) : Math.Abs(_scroll.MaxHeight - height) > 0.5)
            _scroll.MaxHeight = height;
    }

    /// <summary>
    /// Il confine fra due righe più basso che sta in <paramref name="room"/>, misurato dall'inizio del contenuto. Se
    /// starebbe sopra la metà (una riga sola più alta dello spazio) non si taglia: meglio una riga a metà che mezza zona vuota.
    /// </summary>
    private static double Cut(FrameworkElement content, double room)
    {
        var best = Boundaries(content).Where(b => b <= room + 0.5).DefaultIfEmpty(0).Max();
        return best >= room / 2 ? Math.Ceiling(best) : room;
    }

    /// <summary>Dove finisce ogni riga a schermo (margine compreso), misurato dall'inizio del contenuto.</summary>
    private static IEnumerable<double> Boundaries(FrameworkElement content)
    {
        foreach (var panel in PageEditor.Descendants(content).OfType<Panel>())
        {
            if (!(bool)panel.GetValue(RowsProperty) || !panel.IsVisible) continue;
            foreach (var row in panel.Children.OfType<FrameworkElement>())
                if (row.IsVisible) yield return row.TranslatePoint(new Point(0, row.ActualHeight + row.Margin.Bottom), content).Y;
        }
    }

    /// <summary>
    /// Per la prova con le foto: quanto è alta la zona, quanto il contenuto e, se il contenuto non sta tutto, a quanti
    /// pixel dal confine fra due righe più vicino finisce la parte in vista (zero quando è ferma in cima).
    /// </summary>
    internal string Facts()
    {
        if (_scroll.Content is not FrameworkElement content) return "senza contenuto";
        var text = $"zona alta {ActualHeight:0}, in vista {_scroll.ViewportHeight:0} di {_scroll.ExtentHeight:0}";
        if (_scroll.ScrollableHeight < 0.5) return text + ": sta tutto, niente da scorrere";
        var end = _scroll.VerticalOffset + _scroll.ViewportHeight;
        var nearest = Boundaries(content).Select(b => Math.Abs(b - end)).DefaultIfEmpty(double.NaN).Min();
        var below = ActualHeight - _scroll.Margin.Top - _scroll.ActualHeight;
        return text + $": finisce a {nearest:0.#} px da un confine fra due righe" + (nearest <= 1.5 ? "" : " (RIGA A METÀ)") +
               $", sotto restano {below:0} px" + (below >= 3 ? " con la linea" : "");
    }

    protected override void OnRender(DrawingContext dc)
    {
        // La linea sta nel vuoto sotto la zona accorciata; in fondo all'elenco non serve più.
        var below = ActualHeight - _scroll.Margin.Top - _scroll.ActualHeight;
        if (below < 3 || _scroll.VerticalOffset >= _scroll.ScrollableHeight - 0.5) return;
        var y = Math.Round(_scroll.Margin.Top + _scroll.ActualHeight + Math.Min(4, below / 2));
        var left = _scroll.Margin.Left;
        dc.DrawRectangle(TryFindResource("AppHairlineBrush") as Brush ?? Brushes.Gray, null, new Rect(left, y, Math.Max(0, ActualWidth - left), 1));
    }
}
