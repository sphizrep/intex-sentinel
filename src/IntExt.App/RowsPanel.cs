using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Una riga come sta a schermo: riga della pagina, riga "a capo" dentro di lei (una finestra stretta manda a capo), dove
/// comincia e quanto è alta, e i suoi riquadri da sinistra a destra. <paramref name="Wrapped"/>: la riga della pagina è
/// andata a capo, e allora i riquadri hanno larghezze uguali.
/// </summary>
internal readonly record struct RowLine(int Row, int Line, double Top, double Height, IReadOnlyList<string> Cards, bool Wrapped);

/// <summary>
/// Pagina a righe, l'unico modo in cui l'app dispone i riquadri che si possono spostare (pagine di grafici, e le altre da
/// quando le si cambia in «Personalizza»): una pagina è un elenco di righe, e i riquadri a schermo di una riga se la
/// dividono tutta, al massimo quattro affiancati; in una finestra stretta vanno a capo. Altezze: una riga con un'altezza
/// scelta a mano la tiene; una riga con una tabella (o, nelle pagine di grafici, ogni riga) si divide lo spazio che resta,
/// mai sotto il suo minimo; le altre sono alte quanto il loro contenuto. Quando i minimi non stanno nella finestra la
/// pagina (<see cref="LowWindowScroll"/>) scorre: vedi <see cref="NeededHeight"/>.
/// </summary>
internal sealed class RowsPanel : Panel
{
    public const double Gap = 12;
    /// <summary>
    /// Spazio che in «Personalizza» si apre sopra ogni riga: ci sta la linguetta con il nome del riquadro e la ×, fuori
    /// dal riquadro e fuori dal bordo che cambia l'altezza della riga sopra.
    /// </summary>
    public const double TabRise = 16;
    /// <summary>Larghezza media sotto cui i riquadri di una riga non scendono: in una finestra stretta vanno a capo.</summary>
    public const double MinColumnWidth = 280;
    /// <summary>Larghezza sotto cui un riquadro non scende per le proporzioni scelte, finché nella riga c'è posto.</summary>
    public const double MinCardWidth = 160;
    /// <summary>Altezza minima di una riga di grafici (pagine che si riempiono).</summary>
    public const double MinFillRow = 150;
    /// <summary>Altezza massima di una riga con tabella quando la pagina scorre: oltre, la tabella scorre al suo interno.</summary>
    public const double MaxAutoHeight = 620;
    /// <summary>Altezza sotto cui una riga con l'altezza scelta a mano non scende.</summary>
    public const double MinFixedRow = 60;
    private const double TableFloor = 200;
    private const double Probe = 3000;

    /// <summary>
    /// True su un riquadro, e su tutto quello che contiene, quando la sua riga ha un'altezza scelta a mano: il contenuto
    /// che di suo si ferma a una misura (una tabella con un'altezza massima, un disegno) allora riempie il riquadro.
    /// </summary>
    private static readonly DependencyProperty SizedProperty = DependencyProperty.RegisterAttached("Sized", typeof(bool), typeof(RowsPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
            (d, e) => (d.GetValue(OnSizedProperty) as Action<bool>)?.Invoke((bool)e.NewValue)));

    private static readonly DependencyProperty OnSizedProperty =
        DependencyProperty.RegisterAttached("OnSized", typeof(Action<bool>), typeof(RowsPanel), new PropertyMetadata(null));

    /// <summary>L'elemento sta in una riga con l'altezza scelta a mano.</summary>
    public static bool IsSized(DependencyObject element) => (bool)element.GetValue(SizedProperty);

    /// <summary>Avvisa quando la riga dell'elemento prende un'altezza scelta a mano (true) o torna automatica (false).</summary>
    public static void WhenSized(DependencyObject element, Action<bool> changed) => element.SetValue(OnSizedProperty, changed);

    /// <summary>
    /// Una tabella alta quanto le sue righe, fino a <paramref name="natural"/>; in una riga con l'altezza scelta a mano
    /// riempie il riquadro, senza quel limite. Sta dentro un pannello che le dà lo spazio che resta (DockPanel).
    /// </summary>
    public static void FillWhenSized(DataGrid table, double natural)
    {
        void Set(bool sized)
        {
            table.MaxHeight = sized ? double.PositiveInfinity : natural;
            table.VerticalAlignment = sized ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        }
        Set(false);
        // Il suo minimo sono poche righe: da automatica la riga resta alta quanto il contenuto, non quanto nove righe vuote.
        FloorStack.SetMinRows(table, 2);
        WhenSized(table, Set);
        // Accorciata, la tabella comincia a scorrere solo dopo questo giro: il conto delle righe intere si rifà alla fine.
        table.SizeChanged += (_, _) => WholeRows.Later(table);
    }

    private readonly Dictionary<string, UIElement> _items = new();
    private List<LayoutRow> _rows = new();
    private bool _editing;

    // Disposizione calcolata nell'ultima misura.
    private readonly Dictionary<string, Rect> _cardRects = new();
    private readonly Dictionary<string, RowPlace> _cardPlaces = new();
    private List<RowLine> _lines = new();
    private double _width;

    /// <summary>Le righe si dividono tutta l'altezza (pagine di grafici); altrimenti solo quelle con tabelle.</summary>
    public bool Fill { get; set; }

    /// <summary>Altezza che serve perché ogni riga abbia almeno il suo minimo.</summary>
    public double NeededHeight { get; private set; }

    /// <summary>Scatta quando cambia <see cref="NeededHeight"/> (la pagina che contiene il pannello può dover scorrere).</summary>
    public event Action? NeededChanged;

    /// <summary>Scatta ogni volta che i riquadri sono stati messi al loro posto (i bordi di «Personalizza» li seguono).</summary>
    public event Action? Arranged;

    public IReadOnlyList<LayoutRow> Rows => _rows;
    public IReadOnlyCollection<string> Keys => _items.Keys;

    /// <summary>
    /// In «Personalizza» sotto l'ultima riga resta lo spazio di un bordo: lì si prende per cambiarne l'altezza, come
    /// fra due righe per le altre. E sopra ogni riga si apre lo spazio delle linguette (<see cref="TabRise"/>).
    /// </summary>
    public bool Editing
    {
        get => _editing;
        set
        {
            if (_editing == value) return;
            _editing = value;
            InvalidateMeasure();
        }
    }

    /// <summary>Spazio fra una riga e la seguente, come sta a schermo adesso.</summary>
    public double RowSpace => Gap + (_editing ? TabRise : 0);

    /// <summary>La cornice della pagina (se ne ha una): scorre quando alle righe serve più della finestra.</summary>
    private LowWindowScroll? _scroll;

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        // Tolto dalla pagina, o messo in un'altra: la cornice di prima non conta più queste righe; quella nuova si
        // trova alla prossima misura.
        _scroll?.RowsLeft(oldParent);
        _scroll = null;
    }

    /// <summary>Riquadri del pannello (chiave → elemento). Quelli che non ci sono più escono, i nuovi entrano.</summary>
    public void SetItems(IEnumerable<(string Key, UIElement Element)> items)
    {
        var wanted = items.ToList();
        foreach (var (key, element) in _items.ToList())
            if (!wanted.Any(w => w.Key == key && ReferenceEquals(w.Element, element)))
            {
                Children.Remove(element);
                element.ClearValue(SizedProperty);
                _items.Remove(key);
            }
        foreach (var (key, element) in wanted)
        {
            if (_items.ContainsKey(key)) continue;
            Detach(element);
            _items[key] = element;
            Children.Add(element);
        }
        InvalidateMeasure();
    }

    /// <summary>Toglie un elemento dal suo contenitore (pannello o cornice), per poterlo mettere qui.</summary>
    private static void Detach(UIElement element)
    {
        switch (VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element))
        {
            case Panel p:
                p.Children.Remove(element);
                break;
            case Decorator d when ReferenceEquals(d.Child, element):
                d.Child = null;
                break;
            case ContentControl c when ReferenceEquals(c.Content, element):
                c.Content = null;
                break;
        }
    }

    /// <summary>Toglie tutti i riquadri dal pannello (prima di rimetterli al loro posto originale).</summary>
    public void Clear()
    {
        Editing = false;
        Children.Clear();
        foreach (var element in _items.Values) element.ClearValue(SizedProperty);
        _items.Clear();
    }

    public void SetRows(IEnumerable<LayoutRow> rows)
    {
        // Le righe restano quelle date, con gli stessi indici: un riquadro che qui non c'è (nascosto in una pagina di
        // grafici) si salta; uno che non è in nessuna riga va in fondo, da solo.
        _rows = RowLayout.Clone(rows);
        foreach (var key in _items.Keys.Where(k => !_rows.Any(r => r.Cards.Contains(k))).ToList())
            _rows.Add(new LayoutRow { Cards = [key] });
        InvalidateMeasure();
    }

    // ---------------- Domande di «Personalizza» ----------------

    /// <summary>Come stanno davvero i riquadri (per il collaudo): riga, posto nella riga e misure di ognuno.</summary>
    internal string DebugReport() =>
        $"largo {_width:0}/{ActualWidth:0}: " + string.Join(", ", _cardPlaces.Select(p =>
            $"{p.Key}=r{p.Value.Row}{(p.Value.Line > 0 ? "." + p.Value.Line : "")} {p.Value.Index + 1}/{p.Value.Count}@{_cardRects[p.Key].Width:0}x{_cardRects[p.Key].Height:0}"));

    /// <summary>Le righe come stanno a schermo, dall'alto in basso.</summary>
    public IReadOnlyList<RowLine> Lines => _lines;

    /// <summary>Posto di un riquadro a schermo; null se non è a schermo.</summary>
    public RowPlace? PlaceOf(string key) => _cardPlaces.TryGetValue(key, out var p) ? p : null;

    /// <summary>Rettangolo di un riquadro a schermo, nelle coordinate del pannello; null se non è a schermo.</summary>
    public Rect? RectOf(string key) => _cardRects.TryGetValue(key, out var r) ? r : null;

    /// <summary>True se il riquadro è nel pannello e si vede (non nascosto con la ×, né dalla sua pagina).</summary>
    public bool IsShown(string key) => _items.TryGetValue(key, out var e) && e.Visibility != Visibility.Collapsed;

    // ---------------- Disposizione ----------------

    protected override Size MeasureOverride(Size available)
    {
        _scroll ??= LowWindowScroll.RowsEntered(this);
        var width = double.IsInfinity(available.Width) ? 1200 : Math.Max(0, available.Width);
        _width = width;
        _cardRects.Clear();
        _cardPlaces.Clear();

        // Quanti riquadri stanno affiancati a questa larghezza: in una finestra stretta le righe vanno a capo.
        var perLine = Math.Clamp((int)Math.Floor((width + Gap) / (MinColumnWidth + Gap)), 1, RowLayout.MaxPerRow);
        var lines = RowLayout.Arrange(_rows, IsShown, perLine)
            .GroupBy(p => (p.Row, p.Line)).OrderBy(g => g.Key.Row).ThenBy(g => g.Key.Line)
            .Select(g => new Line(g.Key.Row, g.OrderBy(p => p.Index).ToList(), width)).ToList();

        // 1) Righe fisse e "secondo il contenuto"; per le altre il minimo.
        foreach (var line in lines)
        {
            foreach (var place in line.Places) _items[place.Key].SetValue(SizedProperty, _rows[line.Row].Height is not null);
            if (_rows[line.Row].Height is { } fixedHeight)
            {
                line.Kind = LineKind.Fixed;
                line.Height = Math.Max(MinFixedRow, fixedHeight);
                continue;
            }
            var flex = Fill || line.Places.Any(p => IsTable(_items[p.Key]));
            double natural = 0, floor = Fill ? MinFillRow : 0, probe = 0;
            for (var i = 0; i < line.Places.Count; i++)
            {
                var e = _items[line.Places[i].Key];
                var w = line.Widths[i];
                if (flex && (Fill || IsTable(e)))
                {
                    // Tabella: misura con un'altezza finita (crea solo le righe che si vedono), poi il suo minimo.
                    e.Measure(new Size(w, Probe));
                    probe = Math.Max(probe, Math.Min(e.DesiredSize.Height, Probe));
                    var own = e is FrameworkElement fe && !double.IsNaN(fe.MinHeight) ? fe.MinHeight : 0;
                    floor = Math.Max(floor, Math.Max(own, Fill ? FloorStack.FloorOf(e) : Math.Max(TableFloor, FloorStack.FloorOf(e))));
                }
                else
                {
                    e.Measure(new Size(w, double.PositiveInfinity));
                    natural = Math.Max(natural, e.DesiredSize.Height);
                }
            }
            if (flex)
            {
                line.Kind = LineKind.Flex;
                line.Floor = Math.Max(floor, natural);
                line.Natural = Math.Max(line.Floor, Math.Min(Math.Max(probe, natural), MaxAutoHeight));
            }
            else
            {
                line.Kind = LineKind.Natural;
                line.Height = natural;
            }
        }

        // 2) Spazio fisso: righe non flessibili, spazi fra le righe e, in «Personalizza», il bordo sotto l'ultima e
        //    lo spazio delle linguette sopra ognuna.
        var edge = Editing && lines.Count > 0 ? Gap : 0;
        var rise = Editing ? TabRise : 0;
        var gaps = Math.Max(0, lines.Count - 1) * Gap + lines.Count * rise;
        var used = lines.Where(l => l.Kind != LineKind.Flex).Sum(l => l.Height) + gaps + edge;
        var flexLines = lines.Where(l => l.Kind == LineKind.Flex).ToList();
        NeededHeightSet(used + flexLines.Sum(l => l.Floor));
        if (flexLines.Count > 0)
        {
            if (double.IsInfinity(available.Height))
                foreach (var l in flexLines) l.Height = Fill ? l.Floor : l.Natural;
            else
            {
                // Si divide lo spazio che resta; chi resterebbe sotto il suo minimo lo tiene e il resto si ridivide.
                var rest = Math.Max(0, available.Height - used);
                var open = flexLines.ToList();
                while (open.Count > 0)
                {
                    var share = rest / open.Count;
                    var small = open.Where(l => l.Floor > share).ToList();
                    if (small.Count == 0)
                    {
                        foreach (var l in open) l.Height = share;
                        break;
                    }
                    foreach (var l in small)
                    {
                        l.Height = l.Floor;
                        rest = Math.Max(0, rest - l.Floor);
                        open.Remove(l);
                    }
                }
            }
        }

        // 3) Posti: misura finale di ogni riquadro alla sua cella.
        double y = 0;
        var placed = new List<RowLine>(lines.Count);
        for (var l = 0; l < lines.Count; l++)
        {
            var line = lines[l];
            var height = Math.Max(0, line.Height);
            y += rise;
            double x = 0;
            for (var i = 0; i < line.Places.Count; i++)
            {
                var place = line.Places[i];
                var rect = new Rect(x, y, line.Widths[i], height);
                _cardRects[place.Key] = rect;
                _cardPlaces[place.Key] = place;
                _items[place.Key].Measure(rect.Size);
                x += line.Widths[i] + Gap;
            }
            placed.Add(new RowLine(line.Row, line.Places[0].Line, y, height, line.Places.Select(p => p.Key).ToList(),
                lines.Count(o => o.Row == line.Row) > 1));
            y += height;
            if (l < lines.Count - 1) y += Gap;
        }
        _lines = placed;
        return new Size(width, y + edge);
    }

    private void NeededHeightSet(double value)
    {
        if (Math.Abs(value - NeededHeight) < 0.5) return;
        NeededHeight = value;
        _scroll?.FloorChanged(this);
        Dispatcher.BeginInvoke(() => NeededChanged?.Invoke());
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (key, element) in _items)
            element.Arrange(_cardRects.TryGetValue(key, out var rect) ? rect : new Rect(0, 0, 0, 0));
        Arranged?.Invoke();
        return new Size(Math.Max(final.Width, _width), final.Height);
    }

    /// <summary>True se il riquadro contiene una tabella o un elenco che scorre: non va misurato ad altezza infinita.</summary>
    private static bool IsTable(UIElement element)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(element);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is UIElement { Visibility: Visibility.Collapsed } && !ReferenceEquals(node, element)) continue;
            if (node is DataGrid or ListBox or TreeView) return true;
            if (node is ScrollViewer sv && sv.TemplatedParent is null) return true;
            if (node is TextBoxBase or ComboBox) continue;
            // I pezzi di un testo (Run, Span) stanno fra i figli logici di un TextBlock ma non sono elementi disegnati:
            // chiederne i figli visivi lancia un'eccezione, e nella misura della pagina chiudeva l'app (1.5.1, «Personalizza»
            // su Propagazione, dove i nodi hanno il nome della rete scritto a pezzi).
            if (node is not (Visual or System.Windows.Media.Media3D.Visual3D)) continue;
            var count = VisualTreeHelper.GetChildrenCount(node);
            if (count == 0 && node is FrameworkElement)
                foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return false;
    }

    private enum LineKind { Natural, Fixed, Flex }

    private sealed class Line(int row, List<RowPlace> places, double width)
    {
        public int Row { get; } = row;
        public List<RowPlace> Places { get; } = places;

        /// <summary>Larghezze dei riquadri, da sinistra a destra.</summary>
        public double[] Widths { get; } = RowLayout.Widths(places.Select(p => p.Share).ToArray(), width, Gap, MinCardWidth);
        public LineKind Kind { get; set; }
        public double Height { get; set; }
        public double Floor { get; set; }
        public double Natural { get; set; }
    }
}
