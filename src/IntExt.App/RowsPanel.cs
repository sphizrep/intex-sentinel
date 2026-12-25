using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Pagina a righe (Modalità modifica, 1.1.2): ogni riga ha le sue colonne (1–4) e i suoi riquadri, che vanno a capo quando la
/// riga è piena. Altezze: una riga con un'altezza scelta a mano la tiene; una riga con una tabella (o, nelle pagine di
/// grafici, ogni riga) si divide lo spazio che resta, mai sotto il suo minimo; le altre sono alte quanto il loro contenuto.
/// Quando i minimi non stanno nella finestra la pagina (<see cref="LowWindowScroll"/>) scorre: vedi <see cref="NeededHeight"/>.
/// In Modalità modifica sopra ogni riga c'è la sua barra (colonne, sposta, togli) e in fondo la zona «+ Nuova riga».
/// </summary>
internal sealed class RowsPanel : Panel
{
    public const double Gap = 12;
    public const double HeaderHeight = 34;
    public const double ZoneHeight = 46;
    /// <summary>Larghezza sotto cui una colonna non scende: in una finestra stretta le righe perdono colonne da sole.</summary>
    public const double MinColumnWidth = 280;
    /// <summary>Altezza minima di una riga di grafici (pagine che si riempiono).</summary>
    public const double MinFillRow = 150;
    /// <summary>Altezza massima di una riga con tabella quando la pagina scorre: oltre, la tabella scorre al suo interno.</summary>
    public const double MaxAutoHeight = 620;
    private const double TableFloor = 200;
    private const double Probe = 3000;

    private readonly Dictionary<string, UIElement> _items = new();
    private readonly List<FrameworkElement> _headers = new();
    private FrameworkElement? _zone;
    private Func<int, FrameworkElement>? _headerFactory;
    private List<LayoutRow> _rows = new();
    private IReadOnlyDictionary<string, int>? _spans;

    // Disposizione calcolata nell'ultima misura.
    private readonly Dictionary<string, Rect> _cardRects = new();
    private readonly Dictionary<string, (int Row, int Column, int Span, int Columns)> _cardPlaces = new();
    private readonly List<Rect> _headerRects = new();
    private readonly Dictionary<int, double[]> _columnWidths = new();
    private Rect _zoneRect = Rect.Empty;
    private double _width;

    /// <summary>Le righe si dividono tutta l'altezza (pagine di grafici); altrimenti solo quelle con tabelle.</summary>
    public bool Fill { get; set; }

    /// <summary>Colonne al massimo per riga (layout pronto Compatto = 1); null = quelle di ogni riga.</summary>
    public int? MaxColumns
    {
        get => _maxColumns;
        set
        {
            if (_maxColumns == value) return;
            _maxColumns = value;
            InvalidateMeasure();
        }
    }
    private int? _maxColumns;

    /// <summary>Altezza che serve perché ogni riga abbia almeno il suo minimo.</summary>
    public double NeededHeight { get; private set; }

    /// <summary>Scatta quando cambia <see cref="NeededHeight"/> (la pagina che contiene il pannello può dover scorrere).</summary>
    public event Action? NeededChanged;

    public IReadOnlyList<LayoutRow> Rows => _rows;
    public IReadOnlyDictionary<string, int>? Spans => _spans;
    public IReadOnlyCollection<string> Keys => _items.Keys;
    public bool Editing => _headerFactory is not null;

    public RowsPanel()
    {
        Loaded += (_, _) => LowWindowScroll.MeasureFloorFor(this);
    }

    /// <summary>Riquadri del pannello (chiave → elemento). Quelli che non ci sono più escono, i nuovi entrano.</summary>
    public void SetItems(IEnumerable<(string Key, UIElement Element)> items)
    {
        var wanted = items.ToList();
        foreach (var (key, element) in _items.ToList())
            if (!wanted.Any(w => w.Key == key && ReferenceEquals(w.Element, element)))
            {
                Children.Remove(element);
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
        SetEditing(null, null);
        Children.Clear();
        _items.Clear();
    }

    public void SetRows(IEnumerable<LayoutRow> rows, IReadOnlyDictionary<string, int>? spans)
    {
        // Le righe restano quelle date (stessi indici delle barre della Modalità modifica): un riquadro che qui non c'è
        // (nascosto in una pagina di grafici) si salta; uno che non è in nessuna riga va in fondo, da solo.
        _rows = rows.Select(r => new LayoutRow
        {
            Columns = Math.Clamp(r.Columns, 1, RowLayout.MaxColumns), Cards = r.Cards.ToList(),
            Weights = r.Weights is { } w && w.Length == Math.Clamp(r.Columns, 1, RowLayout.MaxColumns) ? w.ToArray() : null,
            Height = r.Height,
        }).ToList();
        foreach (var key in _items.Keys.Where(k => !_rows.Any(r => r.Cards.Contains(k))).ToList())
            _rows.Add(new LayoutRow { Columns = 1, Cards = [key] });
        _spans = spans;
        RebuildHeaders();
        InvalidateMeasure();
    }

    /// <summary>Barre delle righe e zona «+ Nuova riga» della Modalità modifica; null = fuori dalla modalità.</summary>
    public void SetEditing(Func<int, FrameworkElement>? header, FrameworkElement? zone)
    {
        _headerFactory = header;
        if (!ReferenceEquals(_zone, zone))
        {
            if (_zone is not null) Children.Remove(_zone);
            _zone = zone;
            if (zone is not null)
            {
                Detach(zone);
                Children.Add(zone);
            }
        }
        RebuildHeaders();
        InvalidateMeasure();
    }

    private void RebuildHeaders()
    {
        foreach (var h in _headers) Children.Remove(h);
        _headers.Clear();
        if (_headerFactory is null) return;
        for (var r = 0; r < _rows.Count; r++)
        {
            var header = _headerFactory(r);
            _headers.Add(header);
            Children.Add(header);
        }
    }

    // ---------------- Domande della Modalità modifica ----------------

    /// <summary>Riga, colonna, colonne occupate e colonne della riga di un riquadro (come disposto adesso).</summary>
    /// <summary>Come stanno davvero i riquadri (per il collaudo): larghezza misurata e posto di ognuno.</summary>
    internal string DebugReport() =>
        $"largo {_width:0}/{ActualWidth:0}: " + string.Join(", ", _cardPlaces.Select(p => $"{p.Key}=r{p.Value.Row}c{p.Value.Column}/{p.Value.Columns}@{_cardRects[p.Key].Width:0}x{_cardRects[p.Key].Height:0}"));

    public (int Row, int Column, int Span, int Columns)? PlaceOf(string key) =>
        _cardPlaces.TryGetValue(key, out var p) ? p : null;

    /// <summary>Larghezze attuali delle colonne di una riga, in DIP.</summary>
    public double[]? ColumnWidths(int row) => _columnWidths.TryGetValue(row, out var w) ? w : null;

    /// <summary>Altezza attuale della riga a capo di un riquadro.</summary>
    public double HeightOf(string key) => _cardRects.TryGetValue(key, out var r) ? r.Height : 0;

    /// <summary>True se il punto (in coordinate dello schermo) cade sulla zona «+ Nuova riga».</summary>
    public bool ZoneContains(Point screen)
    {
        if (_zone is not { IsVisible: true } z) return false;
        var p = z.PointFromScreen(screen);
        return p.X >= 0 && p.Y >= 0 && p.X <= z.ActualWidth && p.Y <= z.ActualHeight;
    }

    // ---------------- Disposizione ----------------

    private bool Shown(string key) => _items.TryGetValue(key, out var e) && e.Visibility != Visibility.Collapsed;

    private int Effective(LayoutRow row, double width)
    {
        var fit = Math.Max(1, (int)Math.Floor((width + Gap) / (MinColumnWidth + Gap)));
        return Math.Clamp(Math.Min(Math.Min(row.Columns, fit), _maxColumns ?? RowLayout.MaxColumns), 1, RowLayout.MaxColumns);
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? 1200 : Math.Max(0, available.Width);
        _width = width;
        _cardRects.Clear();
        _cardPlaces.Clear();
        _headerRects.Clear();
        _columnWidths.Clear();

        // Le righe come si vedono a questa larghezza (meno colonne se la finestra è stretta).
        var shownRows = _rows.Select(r =>
        {
            var columns = Effective(r, width);
            return new LayoutRow { Columns = columns, Cards = r.Cards, Weights = columns == r.Columns ? r.Weights : null, Height = r.Height };
        }).ToList();
        var places = RowLayout.Arrange(shownRows, _spans, Shown);

        // Righe a capo: (riga, riga a capo) → riquadri.
        var lines = places.GroupBy(p => (p.Row, p.Line)).OrderBy(g => g.Key.Row).ThenBy(g => g.Key.Line)
            .Select(g => new Line(g.Key.Row, g.ToList())).ToList();

        for (var r = 0; r < shownRows.Count; r++)
            _columnWidths[r] = Widths(shownRows[r], width);

        // 1) Righe fisse e "secondo il contenuto"; per le altre il minimo.
        foreach (var line in lines)
        {
            var row = shownRows[line.Row];
            var widths = _columnWidths[line.Row];
            if (row.Height is { } fixedHeight)
            {
                line.Kind = LineKind.Fixed;
                line.Height = Math.Max(60, fixedHeight);
                continue;
            }
            var flex = Fill || line.Places.Any(p => IsTable(_items[p.Key]));
            double natural = 0, floor = Fill ? MinFillRow : 0, probe = 0;
            foreach (var p in line.Places)
            {
                var e = _items[p.Key];
                var w = SpanWidth(widths, p.Column, p.Span);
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

        // 2) Spazio fisso: righe non flessibili, barre delle righe, spazi fra le righe, zona «+ Nuova riga».
        var headers = Editing ? _rows.Count * (HeaderHeight + 4) : 0;
        var zone = Editing && _zone is not null ? ZoneHeight + Gap : 0;
        var gaps = Math.Max(0, lines.Count - 1) * Gap;
        var used = lines.Where(l => l.Kind != LineKind.Flex).Sum(l => l.Height) + headers + zone + gaps;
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
        var lineIndex = 0;
        for (var r = 0; r < shownRows.Count; r++)
        {
            var rowLines = lines.Where(l => l.Row == r).ToList();
            if (!Editing && rowLines.Count == 0) continue;
            if (Editing)
            {
                _headerRects.Add(new Rect(0, y, width, HeaderHeight));
                y += HeaderHeight + 4;
            }
            foreach (var line in rowLines)
            {
                var widths = _columnWidths[r];
                foreach (var p in line.Places)
                {
                    var x = widths.Take(p.Column).Sum() + p.Column * Gap;
                    var w = SpanWidth(widths, p.Column, p.Span);
                    var rect = new Rect(x, y, w, Math.Max(0, line.Height));
                    _cardRects[p.Key] = rect;
                    _cardPlaces[p.Key] = (r, p.Column, p.Span, shownRows[r].Columns);
                    _items[p.Key].Measure(rect.Size);
                }
                y += line.Height;
                lineIndex++;
                if (lineIndex < lines.Count) y += Gap;
            }
            if (Editing && rowLines.Count == 0) y += 8; // riga con tutti i riquadri nascosti: resta la sua barra
        }
        if (zone > 0)
        {
            y += Gap;
            _zoneRect = new Rect(0, y, width, ZoneHeight);
            _zone!.Measure(_zoneRect.Size);
            y += ZoneHeight;
        }
        else _zoneRect = Rect.Empty;
        for (var i = 0; i < _headers.Count && i < _headerRects.Count; i++) _headers[i].Measure(_headerRects[i].Size);
        return new Size(width, y);
    }

    private void NeededHeightSet(double value)
    {
        if (Math.Abs(value - NeededHeight) < 0.5) return;
        NeededHeight = value;
        Dispatcher.BeginInvoke(() => NeededChanged?.Invoke());
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (var (key, element) in _items)
            element.Arrange(_cardRects.TryGetValue(key, out var rect) ? rect : new Rect(0, 0, 0, 0));
        for (var i = 0; i < _headers.Count; i++)
            _headers[i].Arrange(i < _headerRects.Count ? _headerRects[i] : new Rect(0, 0, 0, 0));
        _zone?.Arrange(_zoneRect.IsEmpty ? new Rect(0, 0, 0, 0) : _zoneRect);
        return new Size(Math.Max(final.Width, _width), final.Height);
    }

    private static double[] Widths(LayoutRow row, double width)
    {
        var columns = Math.Max(1, row.Columns);
        var inner = Math.Max(0, width - (columns - 1) * Gap);
        var weights = row.Weights is { } w && w.Length == columns ? w : Enumerable.Repeat(1.0, columns).ToArray();
        var sum = weights.Sum();
        return weights.Select(v => inner * v / sum).ToArray();
    }

    private static double SpanWidth(double[] widths, int column, int span) =>
        widths.Skip(column).Take(span).Sum() + (Math.Max(1, span) - 1) * Gap;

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
            var count = VisualTreeHelper.GetChildrenCount(node);
            if (count == 0 && node is FrameworkElement)
                foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) queue.Enqueue(child);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return false;
    }

    private enum LineKind { Natural, Fixed, Flex }

    private sealed class Line(int row, List<RowPlace> places)
    {
        public int Row { get; } = row;
        public List<RowPlace> Places { get; } = places;
        public LineKind Kind { get; set; }
        public double Height { get; set; }
        public double Floor { get; set; }
        public double Natural { get; set; }
    }
}
