using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Colonna "riempi, ma non sotto il minimo" (1.1.1, portatile 1920×1080 al 125%): i figli stanno uno sotto l'altro alla loro
/// altezza naturale, l'ultimo prende lo spazio che resta ma mai meno del suo minimo (<see cref="FloorOf"/>: una tabella
/// almeno intestazione + 9 righe). Prima un grafico alto sopra una tabella la riduceva a 5 px, senza modo di scorrere.
/// Dentro una <see cref="LowWindowScroll"/> la pagina, quando i minimi non ci stanno, diventa alta quanto serve e scorre per
/// intero; la tabella riceve comunque un'altezza precisa, quindi crea solo le righe visibili.
/// </summary>
public sealed class FloorStack : Panel
{
    /// <summary>
    /// Altezza minima di una tabella: intestazione e 9 righe (1.1.3). Con 240 px se ne vedevano 6 (una riga è alta circa
    /// 34 px con l'intestazione di 36): l'utente ne ha chieste almeno 9.
    /// </summary>
    public const double TableFloor = 36 + 9 * 34 + 4;

    /// <summary>
    /// Righe sotto cui una tabella non scende quando la pagina decide se scorrere: nove, se non si dice altro. Un elenco
    /// che per natura è corto (la blacklist scritta a mano, gli avvisi dall'avvio dell'app) ne chiede meno: con tre
    /// tabelle da nove righe Firewall e soglie scorreva anche vuota. Oltre il minimo la tabella prende comunque lo
    /// spazio che c'è, e se ha più righe scorre al suo interno come tutte.
    /// </summary>
    public static readonly DependencyProperty MinRowsProperty =
        DependencyProperty.RegisterAttached("MinRows", typeof(int), typeof(FloorStack), new PropertyMetadata(9));

    public static void SetMinRows(DataGrid table, int rows) => table.SetValue(MinRowsProperty, rows);

    private static double TableFloorOf(DataGrid table) => 36 + Math.Max(1, (int)table.GetValue(MinRowsProperty)) * 34 + 4;

    public FloorStack(params UIElement[] children)
    {
        foreach (var c in children) Children.Add(c);
    }

    /// <summary>Altezza che serve perché ogni figlio stia intero e l'ultimo abbia il suo minimo (senza il margine di questo pannello).</summary>
    public double NeededHeight { get; private set; }

    /// <summary>
    /// Un riquadro comparso, tolto o cambiato d'altezza mentre la finestra è ferma: il pannello non può chiedere più dello
    /// spazio che ha avuto, quindi la cornice va avvisata. Senza, la tabella in fondo usciva dalla finestra e la pagina non
    /// scorreva (risultato della prova di Internet, 1.5.0). Se è la cornice stessa che sta misurando, l'avviso non fa niente.
    /// </summary>
    private void Need(double value)
    {
        if (Math.Abs(value - NeededHeight) < 0.5) return;
        NeededHeight = value;
        for (var e = VisualTreeHelper.GetParent(this); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is LowWindowScroll scroll) { scroll.FloorChanged(this); return; }
    }

    private UIElement? Fill()
    {
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
            if (InternalChildren[i] is { Visibility: not Visibility.Collapsed } c) return c;
        return null;
    }

    protected override Size MeasureOverride(Size available)
    {
        var fill = Fill();
        double used = 0, width = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (c == fill || c.Visibility == Visibility.Collapsed) continue;
            c.Measure(new Size(available.Width, double.PositiveInfinity));
            used += c.DesiredSize.Height;
            width = Math.Max(width, c.DesiredSize.Width);
        }
        if (fill is null)
        {
            Need(used);
            return new Size(width, used);
        }
        var rest = double.IsInfinity(available.Height) ? double.PositiveInfinity : Math.Max(0, available.Height - used);
        fill.Measure(new Size(available.Width, rest));
        var floor = FloorOf(fill);
        if (rest < floor)
        {
            rest = floor;
            fill.Measure(new Size(available.Width, rest));
        }
        Need(used + floor);
        width = Math.Max(width, fill.DesiredSize.Width);
        return new Size(width, used + (double.IsInfinity(rest) ? fill.DesiredSize.Height : rest));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var fill = Fill();
        double y = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (c == fill || c.Visibility == Visibility.Collapsed) continue;
            c.Arrange(new Rect(0, y, final.Width, c.DesiredSize.Height));
            y += c.DesiredSize.Height;
        }
        fill?.Arrange(new Rect(0, y, final.Width, Math.Max(0, final.Height - y)));
        return final;
    }

    /// <summary>
    /// Altezza minima di un elemento già misurato, margine compreso: tabelle almeno <see cref="TableFloor"/>, un riquadro
    /// (Border) quella del suo contenuto, un DockPanel le parti agganciate sopra/sotto più il minimo di chi riempie, una
    /// griglia senza righe (strumenti sovrapposti o tabelle affiancate) il più alto dei figli visibili, una griglia a righe la
    /// somma delle righe (<see cref="RowsFloor"/>), una pagina quello che contiene, una zona che scorre solo per necessità
    /// (<see cref="FullHeightScroll"/>) tutto il suo contenuto; altrimenti MinHeight.
    /// </summary>
    public static double FloorOf(UIElement? e)
    {
        if (e is not FrameworkElement f || f.Visibility == Visibility.Collapsed) return 0;
        var margin = f.Margin.Top + f.Margin.Bottom;
        // Altezza fissa (anche quella scelta in «Personalizza», dalla 1.1.1): è esattamente quello che serve.
        if (!double.IsNaN(f.Height)) return f.Height + margin;
        var own = double.IsNaN(f.MinHeight) ? 0 : f.MinHeight;
        double inner = e switch
        {
            FloorStack s => s.NeededHeight,
            RowsPanel r => r.NeededHeight,
            NaturalStack n => n.NeededHeight,
            // Una colonna con dentro le righe di «Personalizza»: i figli stanno alla loro altezza, qualunque sia lo spazio.
            // Si sommano loro, e non si legge l'altezza chiesta dalla colonna, che non supera mai lo spazio che ha avuto.
            StackPanel { Orientation: Orientation.Vertical } sp when sp.Children.OfType<RowsPanel>().Any() =>
                sp.Children.OfType<UIElement>().Sum(c => c.Visibility == Visibility.Collapsed ? 0 : c.DesiredSize.Height),
            DataGrid table => TableFloorOf(table),
            // Una zona che scorre solo per necessità: le serve l'altezza di tutto il suo contenuto.
            FullHeightScroll s => s.ContentHeight,
            Border b => FloorOf(b.Child) + b.Padding.Top + b.Padding.Bottom + b.BorderThickness.Top + b.BorderThickness.Bottom,
            Decorator d => FloorOf(d.Child),
            DockPanel d => DockFloor(d),
            Grid g when g.RowDefinitions.Count <= 1 => g.Children.OfType<UIElement>().Select(FloorOf).DefaultIfEmpty(0).Max(),
            Grid g => RowsFloor(g),
            // Una pagina (UserControl) o un segnaposto: conta quello che contiene. Uno ScrollViewer no: scorre già da sé.
            UserControl u => FloorOf(u.Content as UIElement),
            ContentControl c when c.GetType() == typeof(ContentControl) => FloorOf(c.Content as UIElement),
            _ => 0,
        };
        return Math.Max(own, inner) + margin;
    }

    /// <summary>
    /// Griglia a righe (1.1.1, pagine con due tabelle una sopra l'altra): righe fisse alla loro altezza, righe "Auto" all'altezza
    /// dei loro figli, righe a stella almeno il loro MinHeight o il minimo del figlio più esigente (le colonne stanno affiancate).
    /// </summary>
    private static double RowsFloor(Grid g)
    {
        var rows = g.RowDefinitions;
        var need = new double[rows.Count];
        for (var i = 0; i < rows.Count; i++)
            need[i] = rows[i].Height.IsAbsolute ? rows[i].Height.Value : rows[i].MinHeight;
        foreach (UIElement c in g.Children)
        {
            if (c.Visibility == Visibility.Collapsed || Grid.GetRowSpan(c) != 1) continue;
            var r = Math.Clamp(Grid.GetRow(c), 0, rows.Count - 1);
            var h = rows[r].Height;
            var floor = h.IsAuto ? c.DesiredSize.Height : h.IsStar ? FloorOf(c) : 0;
            need[r] = Math.Max(need[r], floor);
        }
        return need.Sum();
    }

    private static double DockFloor(DockPanel d)
    {
        var visible = d.Children.OfType<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();
        if (visible.Count == 0) return 0;
        var fill = d.LastChildFill ? visible[^1] : null;
        double sum = 0;
        foreach (var c in visible)
        {
            if (c == fill) continue;
            if (DockPanel.GetDock(c) is not (Dock.Top or Dock.Bottom)) continue;
            // Le righe di «Personalizza» agganciate in alto chiedono al più lo spazio che hanno avuto: conta quello che serve loro.
            sum += c is RowsPanel ? Math.Max(c.DesiredSize.Height, FloorOf(c)) : c.DesiredSize.Height;
        }
        return sum + FloorOf(fill);
    }
}
