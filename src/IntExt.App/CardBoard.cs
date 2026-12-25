using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Layout salvato di una pagina con riquadri: colonne, ordine, riquadri nascosti o larghi, proporzioni.</summary>
public sealed class BoardLayout
{
    public int Columns { get; set; }
    public List<string> Order { get; set; } = new();
    public List<string> Hidden { get; set; } = new();
    public List<string> Wide { get; set; } = new();
    public double[]? ColumnSizes { get; set; }
    public double[]? RowSizes { get; set; }
    /// <summary>Riquadri ritirati (solo il titolo), per le pagine ad altezza secondo il contenuto.</summary>
    public List<string> Collapsed { get; set; } = new();
    /// <summary>Altezze scelte col divisore sotto la riga, per riquadro (pagine ad altezza secondo il contenuto).</summary>
    public Dictionary<string, double> Heights { get; set; } = new();
    /// <summary>Righe e colonne scelte in Modalità modifica (1.1.2); null = disposizione su <see cref="Columns"/> colonne.</summary>
    public List<LayoutRow>? Rows { get; set; }
    /// <summary>Colonne occupate da un riquadro nella sua riga (solo con <see cref="Rows"/>).</summary>
    public Dictionary<string, int> Spans { get; set; } = new();
}

/// <summary>
/// Pagina di riquadri (grafici) personalizzabile: si sceglie su quante colonne disporli, quali mostrare e quali
/// tenere a tutta larghezza; si scambiano di posto trascinandone uno sopra un altro e si ridimensionano con i divisori.
/// Tutto viene ricordato nelle preferenze e torna come all'inizio con "Ripristina".
/// </summary>
public sealed class CardBoard
{
    private const double MinRowHeight = 150;
    private const double SplitterSize = 16;
    /// <summary>Altezza massima di una riga "secondo il contenuto": oltre, la tabella del riquadro scorre al suo interno.</summary>
    private const double AutoMaxHeight = 620;
    private const double MinFitHeight = 90;
    /// <summary>Altezza che una tabella tiene sempre in una riga accorciata: intestazioni più lo stato vuoto.</summary>
    private const double TableFloor = 110;
    /// <summary>Altezza di prova per misurare un riquadro: finita, così una tabella lunga non crea tutte le sue righe.</summary>
    private const double ProbeHeight = 3000;

    private readonly UiSettings _settings;
    private readonly string _name;
    private readonly int _defaultColumns;
    private readonly string[] _defaultOrder;
    private readonly Dictionary<string, (string Title, FrameworkElement Card)> _cards;
    private readonly Grid _grid = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _empty;
    private BoardLayout _state;
    private int _rows;
    private double[] _rowMins = [];
    private string[] _defaultWide = [];

    private FrameworkElement? _source;
    private FrameworkElement? _target;
    private Point _start;
    private bool _dragging;
    private DropAdorner? _adorner;

    /// <summary>Scatta dopo ogni modifica del layout (i grafici possono ridisegnarsi).</summary>
    public event Action? Changed;

    private static readonly List<WeakReference<CardBoard>> Boards = new();
    private int? _columnsOverride;
    private bool _fit;
    private readonly Dictionary<string, FitFrame> _frames = new();
    private readonly List<(RowDefinition Row, List<string> Open)> _fitRows = new();
    private bool _needsQueued;

    /// <summary>Pannello che ospita i riquadri (per la Modalità modifica: a quale pagina appartiene).</summary>
    public Panel Host { get; }

    /// <summary>Tutte le pagine di riquadri ancora aperte.</summary>
    public static IEnumerable<CardBoard> Live()
    {
        Boards.RemoveAll(w => !w.TryGetTarget(out _));
        foreach (var w in Boards)
            if (w.TryGetTarget(out var b)) yield return b;
    }

    /// <summary>Riquadri nell'ordine salvato, con titolo e se sono nascosti.</summary>
    public IEnumerable<(string Key, string Title, bool Hidden, FrameworkElement Card)> Cards =>
        _state.Order.Select(k => (k, _cards[k].Title, _state.Hidden.Contains(k), _cards[k].Card));

    /// <summary>Nasconde o rimette un riquadro (Modalità modifica).</summary>
    public void SetHidden(string key, bool hidden)
    {
        if (!_cards.ContainsKey(key) || _state.Hidden.Contains(key) == hidden) return;
        Update(s => Toggle(s.Hidden, key, hidden));
    }

    /// <summary>Nome con cui la pagina di grafici è salvata (UiSettings.Boards).</summary>
    public string Name => _name;

    /// <summary>Copia del layout salvato, per "Annulla" della Modalità modifica.</summary>
    public BoardLayout Snapshot() => new()
    {
        Columns = _state.Columns, Order = _state.Order.ToList(), Hidden = _state.Hidden.ToList(), Wide = _state.Wide.ToList(),
        ColumnSizes = _state.ColumnSizes?.ToArray(), RowSizes = _state.RowSizes?.ToArray(),
        Collapsed = _state.Collapsed.ToList(), Heights = new Dictionary<string, double>(_state.Heights),
        Rows = _state.Rows is null ? null : RowLayout.Clone(_state.Rows), Spans = new Dictionary<string, int>(_state.Spans),
    };

    /// <summary>
    /// Righe alte quanto il loro contenuto invece di riempire la pagina (niente spazi vuoti): ogni riquadro si ritira
    /// con un clic sulla freccia accanto al titolo e ogni riga si allunga o accorcia con il divisore sotto di lei.
    /// </summary>
    public bool FitContent
    {
        get => _fit;
        set
        {
            if (_fit == value) return;
            _fit = value;
            Rebuild();
        }
    }

    /// <summary>Ritira (solo il titolo) o riapre un riquadro (pagine con <see cref="FitContent"/>).</summary>
    public void SetCollapsed(string key, bool collapsed)
    {
        if (!_cards.ContainsKey(key) || _state.Collapsed.Contains(key) == collapsed) return;
        Update(s => Toggle(s.Collapsed, key, collapsed), keepSizes: true);
    }

    /// <summary>Rimette un layout copiato con Snapshot.</summary>
    public void Restore(BoardLayout layout)
    {
        _state = layout;
        Save();
        Rebuild();
        Changed?.Invoke();
    }

    /// <summary>
    /// Colonne mostrate adesso: quelle scelte (o del layout pronto), una in meno ogni volta che i riquadri scenderebbero sotto
    /// <see cref="RowsPanel.MinColumnWidth"/> (1.1.3: stringendo la finestra restavano 4 colonne schiacciate, senza grafici).
    /// Quelle salvate non cambiano: riallargando la finestra tornano.
    /// </summary>
    private int ShownColumns() =>
        BoardFlow.FitColumns(_columnsOverride ?? _state.Columns, _scroll?.ActualWidth ?? 0, RowsPanel.MinColumnWidth, RowsPanel.Gap);

    private int _shownColumns;

    private void RefitColumns()
    {
        if (_state.Rows is not null) return; // a righe ci pensa RowsPanel
        var shown = ShownColumns();
        if (shown == _shownColumns) return;
        Rebuild();
    }

    /// <summary>Colonne imposte da un layout pronto (Compatto = 1), senza toccare quelle salvate; null = quelle salvate.</summary>
    public int? ColumnsOverride
    {
        get => _columnsOverride;
        set
        {
            if (_columnsOverride == value) return;
            _columnsOverride = value;
            Rebuild();
            Changed?.Invoke();
        }
    }

    public CardBoard(UiSettings settings, LayoutStore layout, string name, Panel host, int defaultColumns,
        params (string Key, string Title, FrameworkElement Card)[] cards)
    {
        _settings = settings;
        _name = name;
        Host = host;
        Boards.Add(new WeakReference<CardBoard>(this));
        _defaultColumns = defaultColumns;
        _defaultOrder = cards.Select(c => c.Key).ToArray();
        _cards = cards.ToDictionary(c => c.Key, c => (c.Title, c.Card));
        _state = Load();

        foreach (var (key, _, card) in cards)
        {
            var cardKey = key;
            MenuGrammar.Extend(card, menu => AddCardItems(menu, cardKey));
            (card.Parent as Panel)?.Children.Remove(card);
            card.ToolTip ??= "Trascina il riquadro sopra un altro per scambiarli di posto";
            card.PreviewMouseLeftButtonDown += OnDown;
            card.PreviewMouseMove += OnMove;
            card.PreviewMouseLeftButtonUp += OnUp;
            card.LostMouseCapture += (_, _) => EndDrag();
        }

        _empty = UiParts.Caption("Nessun riquadro in questa pagina: aggiungine dal pulsante Layout, in alto a destra.");
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _scroll = new ScrollViewer
        {
            Content = _grid,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        _scroll.SizeChanged += (_, e) => { if (e.WidthChanged) RefitColumns(); FitHeight(); };
        // Larghezza diversa = testi che vanno a capo in altro modo: l'altezza che serve a ogni riquadro va ricalcolata.
        _grid.SizeChanged += (_, e) => { if (e.WidthChanged) QueueNeeds(); };
        _grid.IsVisibleChanged += (_, _) => { if (_grid.IsVisible) QueueNeeds(); };
        host.Children.Add(_scroll);
        host.Children.Add(_empty);

        // Dopo il trascinamento di un divisore si ricordano le proporzioni di colonne e righe.
        _grid.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (e.OriginalSource is not GridSplitter) return;
            _state.ColumnSizes = _grid.ColumnDefinitions.Where(c => c.Width.IsStar).Select(c => c.ActualWidth).ToArray();
            _state.RowSizes = _grid.RowDefinitions.Where(r => r.Height.IsStar).Select(r => r.ActualHeight).ToArray();
            Save();
        }));
        layout.ResetRequested += Reset;
        Rebuild();
    }

    private BoardLayout Load()
    {
        var saved = _settings.Boards.GetValueOrDefault(_name);
        return new BoardLayout
        {
            Columns = saved is { Columns: >= BoardFlow.MinColumns and <= BoardFlow.MaxColumns } ? saved.Columns : _defaultColumns,
            Order = BoardFlow.MergeOrder(saved?.Order, _defaultOrder),
            Hidden = saved?.Hidden.Where(_defaultOrder.Contains).Distinct().ToList() ?? [],
            Wide = saved?.Wide.Where(_defaultOrder.Contains).Distinct().ToList() ?? _defaultWide.ToList(),
            ColumnSizes = saved?.ColumnSizes,
            RowSizes = saved?.RowSizes,
            Collapsed = saved?.Collapsed?.Where(_defaultOrder.Contains).Distinct().ToList() ?? [],
            Heights = saved?.Heights?.Where(h => _defaultOrder.Contains(h.Key) && h.Value > 0).ToDictionary(h => h.Key, h => h.Value) ?? new(),
            Rows = saved?.Rows is { Count: > 0 } rows ? RowLayout.Normalize(rows, _defaultOrder) : null,
            Spans = saved?.Spans?.Where(s => _defaultOrder.Contains(s.Key) && s.Value > 1).ToDictionary(s => s.Key, s => s.Value) ?? new(),
        };
    }

    /// <summary>
    /// Riquadri a tutta larghezza finché l'utente non cambia il layout (anche dopo "Ripristina").
    /// </summary>
    public void SetDefaultWide(params string[] keys)
    {
        _defaultWide = keys.Where(_defaultOrder.Contains).ToArray();
        if (_settings.Boards.ContainsKey(_name)) return;
        _state = Load();
        Rebuild();
    }

    private void Save()
    {
        _settings.Boards[_name] = _state;
        _settings.Save();
    }

    private void Reset()
    {
        _settings.Boards.Remove(_name);
        _state = Load();
        Rebuild();
        Changed?.Invoke();
    }

    private void Update(Action<BoardLayout> change, bool keepSizes = false)
    {
        change(_state);
        if (!keepSizes) _state.ColumnSizes = _state.RowSizes = null; // la griglia cambia forma: proporzioni uguali
        Save();
        Rebuild();
        Changed?.Invoke();
    }

    // ---------------- Disposizione ----------------

    private void Rebuild()
    {
        if (_state.Rows is not null)
        {
            RebuildRows();
            return;
        }
        if (_rowsPanel is not null) LeaveRows();
        if (_fit)
        {
            RebuildFit();
            return;
        }
        _fitRows.Clear();
        _grid.Height = double.NaN;
        _grid.VerticalAlignment = VerticalAlignment.Stretch;
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();

        var visible = _state.Order.Where(k => !_state.Hidden.Contains(k)).ToList();
        var wanted = _shownColumns = ShownColumns();
        var places = BoardFlow.Arrange(visible, wanted, _state.Wide.ToHashSet());
        var columns = Math.Clamp(wanted, BoardFlow.MinColumns, BoardFlow.MaxColumns);
        _rows = places.Count == 0 ? 0 : places.Max(p => p.Row) + 1;
        _empty.Visibility = places.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var widths = _state.ColumnSizes is { } cs && cs.Length == columns && cs.All(v => v > 0) ? cs : null;
        for (var c = 0; c < columns; c++)
        {
            if (c > 0) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths?[c] ?? 1, GridUnitType.Star), MinWidth = 160 });
        }
        var heights = _state.RowSizes is { } rs && rs.Length == _rows && rs.All(v => v > 0) ? rs : null;
        // Altezza minima di una riga: quella del riquadro più esigente (MinHeight), almeno MinRowHeight.
        _rowMins = Enumerable.Range(0, _rows)
            .Select(r => places.Where(p => p.Row == r).Select(p => _cards[p.Key].Card.MinHeight).Append(MinRowHeight).Max())
            .ToArray();
        for (var r = 0; r < _rows; r++)
        {
            if (r > 0)
            {
                _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var splitter = UiParts.Splitter(vertical: false);
                Grid.SetRow(splitter, r * 2 - 1);
                Grid.SetColumnSpan(splitter, Math.Max(1, columns * 2 - 1));
                _grid.Children.Add(splitter);
            }
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(heights?[r] ?? 1, GridUnitType.Star), MinHeight = _rowMins[r] });
        }

        foreach (var place in places)
        {
            var card = _cards[place.Key].Card;
            Grid.SetRow(card, place.Row * 2);
            Grid.SetColumn(card, place.Column * 2);
            Grid.SetColumnSpan(card, place.Span * 2 - 1);
            Grid.SetRowSpan(card, 1);
            _grid.Children.Add(card);
            if (place.Column == 0) continue;
            // Divisore solo fra due riquadri della stessa riga (un riquadro largo non viene attraversato).
            var splitter = UiParts.Splitter(vertical: true);
            Grid.SetRow(splitter, place.Row * 2);
            Grid.SetColumn(splitter, place.Column * 2 - 1);
            _grid.Children.Add(splitter);
        }
        FitHeight();
    }

    /// <summary>
    /// Disposizione "secondo il contenuto": ogni riga è alta quanto il suo riquadro più alto (al massimo
    /// <see cref="AutoMaxHeight"/>, poi la tabella scorre dentro) oppure quanto l'ha scelta l'utente col divisore sotto di lei;
    /// la pagina non viene riempita, quindi niente spazi vuoti. I riquadri ritirati mostrano solo il titolo.
    /// </summary>
    private void RebuildFit()
    {
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _fitRows.Clear();
        _grid.Height = double.NaN;
        _grid.VerticalAlignment = VerticalAlignment.Top;

        var visible = _state.Order.Where(k => !_state.Hidden.Contains(k)).ToList();
        var wanted = _shownColumns = ShownColumns();
        var places = BoardFlow.Arrange(visible, wanted, _state.Wide.ToHashSet());
        var columns = Math.Clamp(wanted, BoardFlow.MinColumns, BoardFlow.MaxColumns);
        _rows = places.Count == 0 ? 0 : places.Max(p => p.Row) + 1;
        _rowMins = [];
        _empty.Visibility = places.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var widths = _state.ColumnSizes is { } cs && cs.Length == columns && cs.All(v => v > 0) ? cs : null;
        for (var c = 0; c < columns; c++)
        {
            if (c > 0) _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths?[c] ?? 1, GridUnitType.Star), MinWidth = 160 });
        }

        for (var r = 0; r < _rows; r++)
        {
            var row = r;
            var inRow = places.Where(p => p.Row == r).Select(p => p.Key).ToList();
            var open = inRow.Where(k => !_state.Collapsed.Contains(k)).ToList();
            var chosen = open.Where(_state.Heights.ContainsKey).Select(k => _state.Heights[k]).DefaultIfEmpty(0).Max();
            var definition = new RowDefinition { Height = chosen > 0 ? new GridLength(Math.Max(MinFitHeight, chosen)) : GridLength.Auto };
            _grid.RowDefinitions.Add(definition);
            foreach (var key in inRow)
            {
                var frame = FrameOf(key);
                frame.Collapsed = _state.Collapsed.Contains(key);
                // Riga secondo il contenuto: un tetto all'altezza, altrimenti una tabella lunga si allungherebbe all'infinito.
                frame.Root.MaxHeight = chosen > 0 || frame.Collapsed ? double.PositiveInfinity : AutoMaxHeight;
            }

            // Divisore sotto la riga (anche l'ultima): trascinandolo la riga si allunga o si accorcia e la pagina scorre.
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (open.Count == 0) continue;
            _fitRows.Add((definition, open));
            var thumb = RowThumb();
            Grid.SetRow(thumb, r * 2 + 1);
            Grid.SetColumnSpan(thumb, Math.Max(1, columns * 2 - 1));
            thumb.DragStarted += (_, _) =>
            {
                definition.Height = new GridLength(Math.Max(MinFitHeight, RowHeight(row)));
                foreach (var key in open) FrameOf(key).Root.MaxHeight = double.PositiveInfinity;
                definition.MinHeight = NeededHeight(open);
            };
            // La riga non scende sotto quello che serve ai suoi riquadri: accorciandola oltre, il riquadro verrebbe tagliato
            // e la sua tabella finirebbe sopra quello sotto. Più corta di così la pagina non si fa: scorre.
            thumb.DragDelta += (_, e) =>
                definition.Height = new GridLength(Math.Max(Math.Max(MinFitHeight, definition.MinHeight), definition.Height.Value + e.VerticalChange));
            thumb.DragCompleted += (_, _) =>
            {
                foreach (var key in open) _state.Heights[key] = definition.Height.Value;
                Save();
            };
            thumb.MouseDoubleClick += (_, _) => Update(s => { foreach (var key in open) s.Heights.Remove(key); }, keepSizes: true);
            _grid.Children.Add(thumb);
        }

        foreach (var place in places)
        {
            var frame = FrameOf(place.Key);
            Grid.SetRow(frame.Root, place.Row * 2);
            Grid.SetColumn(frame.Root, place.Column * 2);
            Grid.SetColumnSpan(frame.Root, place.Span * 2 - 1);
            Grid.SetRowSpan(frame.Root, 1);
            _grid.Children.Add(frame.Root);
            if (place.Column == 0) continue;
            var splitter = UiParts.Splitter(vertical: true);
            Grid.SetRow(splitter, place.Row * 2);
            Grid.SetColumn(splitter, place.Column * 2 - 1);
            _grid.Children.Add(splitter);
        }
        QueueNeeds();
    }

    /// <summary>Ricalcola fra un attimo (a pagina disposta) l'altezza minima delle righe con un'altezza scelta dall'utente.</summary>
    private void QueueNeeds()
    {
        if (!_fit || _needsQueued) return;
        _needsQueued = true;
        _grid.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _needsQueued = false;
            ApplyNeeds();
        }));
    }

    /// <summary>
    /// Ogni riga con un'altezza scelta (anche salvata da una versione precedente) resta alta almeno quanto serve ai suoi
    /// riquadri; le righe "secondo il contenuto" non ne hanno bisogno, prendono già la loro altezza.
    /// </summary>
    private void ApplyNeeds()
    {
        if (!_fit || !_grid.IsVisible) return;
        foreach (var (row, open) in _fitRows)
            row.MinHeight = row.Height.IsAbsolute ? NeededHeight(open) : 0;
    }

    /// <summary>Altezza sotto cui almeno uno dei riquadri (aperti) della riga verrebbe tagliato.</summary>
    private double NeededHeight(List<string> open)
    {
        var need = MinFitHeight;
        foreach (var key in open)
        {
            var root = FrameOf(key).Root;
            if (root.ActualWidth <= 0) continue;
            root.Measure(new Size(root.ActualWidth, ProbeHeight));
            var natural = root.DesiredSize.Height;
            if (natural >= ProbeHeight - 1) continue; // misura non attendibile: meglio nessun vincolo che una riga enorme
            var parts = Scrollables(root).Select(s =>
                (s.DesiredSize.Height - s.Margin.Top - s.Margin.Bottom, Math.Max(double.IsNaN(s.MinHeight) ? 0 : s.MinHeight, TableFloor)));
            need = Math.Max(need, Math.Ceiling(BoardFlow.NeededHeight(natural, parts, MinFitHeight)));
        }
        _grid.InvalidateMeasure(); // i riquadri tornano alla misura della loro riga
        return need;
    }

    /// <summary>Le parti di un riquadro che scorrono al loro interno (tabelle, elenchi), senza entrare dentro di loro.</summary>
    private static IEnumerable<FrameworkElement> Scrollables(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is DataGrid or ScrollViewer or ListBox or TreeView)
                yield return (FrameworkElement)child;
            else
                foreach (var inner in Scrollables(child)) yield return inner;
        }
    }

    private double RowHeight(int row) => _grid.Children.OfType<FrameworkElement>()
        .Where(e => Grid.GetRow(e) == row * 2 && e is Grid)
        .Select(e => e.ActualHeight).DefaultIfEmpty(MinFitHeight).Max();

    private FitFrame FrameOf(string key)
    {
        if (_frames.TryGetValue(key, out var frame)) return frame;
        frame = new FitFrame(_cards[key].Card, _cards[key].Title, collapsed => SetCollapsed(key, collapsed));
        _frames[key] = frame;
        return frame;
    }

    /// <summary>Divisore orizzontale sotto una riga: si trascina per l'altezza, doppio clic = altezza secondo il contenuto.</summary>
    private static Thumb RowThumb()
    {
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(FrameworkElement.HeightProperty, 1.0);
        line.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        line.SetValue(FrameworkElement.MarginProperty, new Thickness(40, 0, 40, 0));
        line.SetResourceReference(Border.BackgroundProperty, "AppHairlineBrush");
        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        root.AppendChild(line);
        return new Thumb
        {
            Height = 12,
            Cursor = Cursors.SizeNS,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = root },
            ToolTip = "Trascina per allungare o accorciare la riga · doppio clic: altezza secondo il contenuto",
        };
    }

    /// <summary>Cornice di un riquadro nelle pagine secondo il contenuto: freccia per ritirarlo e barra del titolo quando è ritirato.</summary>
    private sealed class FitFrame
    {
        private readonly FrameworkElement _card;
        private readonly Border _bar;
        private readonly TextBlock _chevron;
        private readonly Grid _content = new();
        private bool _collapsed;

        public Grid Root { get; } = new();

        public FitFrame(FrameworkElement card, string title, Action<bool> toggle)
        {
            _card = card;
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            _chevron = new TextBlock { FontSize = 13, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center };
            var arrow = new Border
            {
                Child = _chevron, Width = 22, Padding = new Thickness(0, 16, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            arrow.MouseLeftButtonUp += (_, e) => { toggle(!_collapsed); e.Handled = true; };
            Root.Children.Add(arrow);

            var hint = UiParts.Caption("ritirato · clic per riaprire");
            var head = UiParts.Header(title, hint);
            _bar = UiParts.Card(head);
            _bar.Padding = new Thickness(16, 8, 16, 8);
            _bar.Cursor = Cursors.Hand;
            _bar.ToolTip = $"«{title}» è ritirato: clic per riaprirlo";
            _bar.MouseLeftButtonUp += (_, e) => { toggle(false); e.Handled = true; };
            _content.Children.Add(_bar);
            Grid.SetColumn(_content, 1);
            Root.Children.Add(_content);
            Collapsed = false;
        }

        public bool Collapsed
        {
            get => _collapsed;
            set
            {
                _collapsed = value;
                // Il riquadro deve stare qui dentro anche se prima era altrove: con le righe scelte in Modalità modifica la
                // pagina nasce senza cornici (riquadri nel pannello delle righe) e le riceve subito dopo; lasciandolo dov'era
                // la cornice restava vuota e della pagina si vedevano solo le frecce (1.2.5).
                if (!ReferenceEquals(_card.Parent, _content))
                {
                    if (_card.Parent is Panel old) old.Children.Remove(_card);
                    else if (_card.Parent is Decorator d) d.Child = null;
                    else if (_card.Parent is ContentControl c) c.Content = null;
                    if (_card.Parent is null) _content.Children.Insert(0, _card);
                }
                _card.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                _bar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                _chevron.Text = value ? "▸" : "▾";
                ((Border)_chevron.Parent).ToolTip = value ? "Riapri il riquadro" : "Ritira il riquadro (resta solo il titolo)";
            }
        }
    }

    // ---------------- Righe e colonne (Modalità modifica, 1.1.2) ----------------

    private RowsPanel? _rowsPanel;

    /// <summary>True se la pagina è disposta a righe scelte in Modalità modifica.</summary>
    public bool RowsMode => _state.Rows is not null;

    /// <summary>Pannello delle righe (con <see cref="RowsMode"/>).</summary>
    internal RowsPanel? RowsPanel => _rowsPanel;

    /// <summary>In Modalità modifica lo spostamento dei riquadri lo fa la modalità (con le righe), non la pagina.</summary>
    public bool EditorDrags { get; set; }

    /// <summary>Righe e colonne di oggi (quelle scelte o, se non ci sono, quelle della disposizione a colonne) e le colonne occupate.</summary>
    public (List<LayoutRow> Rows, Dictionary<string, int> Spans) CurrentRows()
    {
        if (_state.Rows is { } rows) return (RowLayout.Clone(rows), new Dictionary<string, int>(_state.Spans));
        var visible = _state.Order.Where(k => !_state.Hidden.Contains(k)).ToList();
        var columns = Math.Clamp(_columnsOverride ?? _state.Columns, BoardFlow.MinColumns, BoardFlow.MaxColumns);
        var places = BoardFlow.Arrange(visible, columns, _state.Wide.ToHashSet());
        var result = new List<LayoutRow>();
        var spans = new Dictionary<string, int>();
        foreach (var group in places.GroupBy(p => p.Row).OrderBy(g => g.Key))
        {
            var wide = group.Count() == 1 && _state.Wide.Contains(group.First().Key);
            result.Add(new LayoutRow { Columns = wide ? 1 : columns, Cards = group.Select(p => p.Key).ToList() });
            if (!wide)
                foreach (var p in group.Where(p => p.Span > 1)) spans[p.Key] = p.Span;
        }
        return (RowLayout.Normalize(result, _defaultOrder), spans);
    }

    /// <summary>Mette la pagina a righe (null = torna alla disposizione a colonne) e lo ricorda.</summary>
    public void SetRows(List<LayoutRow>? rows, Dictionary<string, int>? spans)
    {
        _state.Rows = rows is null ? null : RowLayout.Normalize(rows, _defaultOrder);
        _state.Spans = spans is null ? new() : spans.Where(s => s.Value > 1 && _cards.ContainsKey(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        Save();
        Rebuild();
        Changed?.Invoke();
    }

    /// <summary>
    /// Righe in Modalità modifica: entrano subito nella pagina e nello stato (così un riquadro nascosto intanto non le perde),
    /// ma si salvano solo con <see cref="SetRows"/> alla fine.
    /// </summary>
    internal void SetRowsQuiet(List<LayoutRow> rows, Dictionary<string, int> spans)
    {
        var wasRows = _state.Rows is not null;
        _state.Rows = RowLayout.Normalize(rows, _defaultOrder);
        _state.Spans = spans.Where(s => s.Value > 1 && _cards.ContainsKey(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        if (!wasRows || _rowsPanel is null) Rebuild();
        else _rowsPanel.SetRows(_state.Rows, _state.Spans);
        Changed?.Invoke();
    }

    private void RebuildRows()
    {
        _fitRows.Clear();
        _rowMins = [];
        _grid.Children.Clear();
        _grid.ColumnDefinitions.Clear();
        _grid.RowDefinitions.Clear();
        _grid.Height = double.NaN;
        _grid.VerticalAlignment = _fit ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        if (_rowsPanel is null)
        {
            _rowsPanel = new RowsPanel();
            _rowsPanel.NeededChanged += FitHeight;
        }
        _rowsPanel.Fill = !_fit;
        _rowsPanel.MaxColumns = _columnsOverride;
        var shown = _state.Order.Where(k => !_state.Hidden.Contains(k)).ToList();
        _empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _rowsPanel.SetItems(shown.Select(k =>
        {
            UIElement element = _cards[k].Card;
            if (_fit)
            {
                var frame = FrameOf(k);
                frame.Collapsed = _state.Collapsed.Contains(k);
                frame.Root.MaxHeight = double.PositiveInfinity;
                element = frame.Root;
            }
            else if (_cards[k].Card.Parent is Panel p && !ReferenceEquals(p, _rowsPanel)) p.Children.Remove(_cards[k].Card);
            return (k, element);
        }));
        _rowsPanel.SetRows(_state.Rows!, _state.Spans);
        _grid.Children.Add(_rowsPanel);
        FitHeight();
    }

    /// <summary>Torna alla disposizione a colonne: i riquadri escono dal pannello delle righe.</summary>
    private void LeaveRows()
    {
        if (_rowsPanel is null) return;
        _rowsPanel.Clear();
        _grid.Children.Remove(_rowsPanel);
        _rowsPanel.NeededChanged -= FitHeight;
        _rowsPanel = null;
    }

    /// <summary>La griglia riempie la pagina; se le righe sono troppe per starci, compare la barra di scorrimento.</summary>
    private void FitHeight()
    {
        if (_rowsPanel is not null && _state.Rows is not null)
        {
            if (_fit) return;
            var room = _scroll.ActualHeight;
            if (room > 0) _grid.Height = Math.Max(room, _rowsPanel.NeededHeight);
            return;
        }
        if (_fit) return;
        var needed = _rowMins.Sum() + Math.Max(0, _rows - 1) * SplitterSize;
        var available = _scroll.ActualHeight;
        if (available <= 0) return;
        _grid.Height = Math.Max(available, needed);
    }

    // ---------------- Pulsante e menu "Layout" ----------------

    /// <summary>Pulsante "Layout" da mettere nell'intestazione della pagina.</summary>
    public Button CreateButton()
    {
        var icon = new TextBlock { Text = "", VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(new TextBlock { Text = "Layout", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = content,
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Scegli su quante colonne disporre i riquadri, quali mostrare e quali tenere a tutta larghezza",
        };
        button.Click += (_, _) =>
        {
            var menu = BuildMenu();
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        return button;
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        for (var n = BoardFlow.MinColumns; n <= BoardFlow.MaxColumns; n++)
        {
            var columns = n;
            var rows = _state.Rows is not null;
            var item = new MenuItem
            {
                Header = (n == 1 ? "1 colonna" : $"{n} colonne") + (rows ? " (tutte le righe)" : ""), IsCheckable = true,
                IsChecked = !rows && _state.Columns == n,
                ToolTip = rows ? "Toglie le righe scelte in Modalità modifica e mette tutti i riquadri su queste colonne" : null,
            };
            item.Click += (_, _) => Update(s =>
            {
                s.Columns = columns;
                s.Rows = null;
                s.Spans.Clear();
            });
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());

        var shown = new MenuItem { Header = "Riquadri mostrati" };
        var wide = new MenuItem { Header = "A tutta larghezza" };
        foreach (var key in _state.Order)
        {
            var k = key;
            var show = new MenuItem { Header = _cards[k].Title, IsCheckable = true, IsChecked = !_state.Hidden.Contains(k), StaysOpenOnClick = true };
            show.Click += (_, _) => Update(s => Toggle(s.Hidden, k, !show.IsChecked));
            shown.Items.Add(show);
            var full = new MenuItem { Header = _cards[k].Title, IsCheckable = true, IsChecked = _state.Wide.Contains(k), StaysOpenOnClick = true };
            full.Click += (_, _) => Update(s => Toggle(s.Wide, k, full.IsChecked));
            wide.Items.Add(full);
        }
        menu.Items.Add(shown);
        if (_state.Rows is null) menu.Items.Add(wide);
        if (_fit)
        {
            var folded = new MenuItem { Header = "Ritirati" };
            foreach (var key in _state.Order)
            {
                var k = key;
                var item = new MenuItem { Header = _cards[k].Title, IsCheckable = true, IsChecked = _state.Collapsed.Contains(k), StaysOpenOnClick = true };
                item.Click += (_, _) => Update(s => Toggle(s.Collapsed, k, item.IsChecked), keepSizes: true);
                folded.Items.Add(item);
            }
            menu.Items.Add(folded);
            var auto = new MenuItem { Header = "Tutte le altezze secondo il contenuto", IsEnabled = _state.Heights.Count > 0 };
            auto.Click += (_, _) => Update(s => s.Heights.Clear(), keepSizes: true);
            menu.Items.Add(auto);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = "Ripristina il layout di questa pagina" };
        reset.Click += (_, _) => Reset();
        menu.Items.Add(reset);
        return menu;
    }

    /// <summary>Menu A sui riquadri: nascondi, a tutta larghezza (fascia 3) e il layout della pagina (fascia 4).</summary>
    private void AddCardItems(ContextMenu menu, string key)
    {
        var title = _cards[key].Title;
        var visible = _state.Order.Count(k => !_state.Hidden.Contains(k));
        menu.Items.Add(visible > 1
            ? MenuGrammar.Item($"Nascondi il riquadro «{title}»", () => Update(s => Toggle(s.Hidden, key, true)), MenuBand.Look)
            : MenuGrammar.Unavailable($"Nascondi il riquadro «{title}»", "è l'ultimo mostrato", MenuBand.Look));
        if (_state.Rows is null)
            menu.Items.Add(MenuGrammar.Check("A tutta larghezza", _state.Wide.Contains(key), on => Update(s => Toggle(s.Wide, key, on)), MenuBand.Look));
        else
            menu.Items.Add(MenuGrammar.Unavailable("A tutta larghezza", "righe e colonne si scelgono in Modalità modifica (Ctrl+E)", MenuBand.Look));
        if (_fit)
        {
            menu.Items.Add(MenuGrammar.Item($"Ritira il riquadro «{title}»", () => SetCollapsed(key, true), MenuBand.Look));
            if (_state.Heights.ContainsKey(key))
                menu.Items.Add(MenuGrammar.Item("Altezza secondo il contenuto", () => Update(s => s.Heights.Remove(key), keepSizes: true), MenuBand.Look));
        }
        var page = MenuGrammar.Sub("Questa pagina", MenuBand.Page);
        var layout = BuildMenu();
        foreach (var item in layout.Items.Cast<object>().ToList())
        {
            layout.Items.Remove(item);
            page.Items.Add(item);
        }
        menu.Items.Add(page);
    }

    private static void Toggle(List<string> list, string key, bool present)
    {
        list.Remove(key);
        if (present) list.Add(key);
    }

    // ---------------- Scambio di posto col trascinamento ----------------

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (EditorDrags)
        {
            _source = null;
            return;
        }
        // Dentro tabelle, barre di scorrimento, divisori, campi e cursori il trascinamento è loro (larghezza o ordine delle
        // colonne, selezione di più righe, scorrimento): se il riquadro prendesse il mouse, Windows annullerebbe il
        // loro trascinamento e la colonna allargata tornerebbe com'era. Il riquadro si sposta dal resto (titolo, bordi).
        if (OwnsDrag(e.OriginalSource as DependencyObject, (DependencyObject)sender))
        {
            _source = null;
            return;
        }
        _source = (FrameworkElement)sender;
        _start = e.GetPosition(_source);
        _dragging = false;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_source is null || sender != _source) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            if (!_dragging) _source = null;
            return;
        }
        if (!_dragging)
        {
            // Parte solo dopo un movimento deciso: un clic normale (legenda, barre, menu) resta un clic.
            var d = e.GetPosition(_source) - _start;
            if (Math.Abs(d.X) < 10 && Math.Abs(d.Y) < 10) return;
            _dragging = true;
            _source.Opacity = 0.5;
            Mouse.OverrideCursor = Cursors.SizeAll;
            _source.CaptureMouse();
        }

        var target = _cards.Values.Select(c => c.Card).FirstOrDefault(c => c != _source && c.IsVisible && Contains(c, e));
        if (target == _target) return;
        ClearAdorner();
        _target = target;
        if (target is not null && AdornerLayer.GetAdornerLayer(target) is { } layer)
        {
            _adorner = new DropAdorner(target);
            layer.Add(_adorner);
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            _source = null;
            return;
        }
        var source = _source;
        var target = _target;
        EndDrag();
        e.Handled = true; // il rilascio conclude lo spostamento, non è un clic sul riquadro
        if (source is null || target is null) return;

        var a = _state.Order.FindIndex(k => _cards[k].Card == source);
        var b = _state.Order.FindIndex(k => _cards[k].Card == target);
        if (a < 0 || b < 0) return;
        Update(s => (s.Order[a], s.Order[b]) = (s.Order[b], s.Order[a]), keepSizes: true);
    }

    /// <summary>True se tra il punto premuto e il riquadro c'è un controllo che usa il trascinamento per sé.</summary>
    private static bool OwnsDrag(DependencyObject? from, DependencyObject card)
    {
        for (var d = from; d is not null && d != card; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is DataGrid or Thumb or ScrollBar or TextBoxBase or Slider or GridSplitter or PasswordBox or ResourceChart) return true; // Storico: trascinare = zoom
        return false;
    }

    private void EndDrag()
    {
        ClearAdorner();
        _target = null;
        if (_source is { } s)
        {
            s.Opacity = 1;
            if (s.IsMouseCaptured) s.ReleaseMouseCapture();
        }
        if (_dragging) Mouse.OverrideCursor = null;
        _dragging = false;
        _source = null;
    }

    private void ClearAdorner()
    {
        if (_adorner is null) return;
        (_adorner.Parent as AdornerLayer)?.Remove(_adorner);
        _adorner = null;
    }

    private static bool Contains(FrameworkElement card, MouseEventArgs e)
    {
        var p = e.GetPosition(card);
        return p.X >= 0 && p.Y >= 0 && p.X <= card.ActualWidth && p.Y <= card.ActualHeight;
    }

    /// <summary>Contorno colorato sul riquadro che riceverà quello trascinato.</summary>
    private sealed class DropAdorner : Adorner
    {
        public DropAdorner(UIElement element) : base(element) => IsHitTestVisible = false;

        protected override void OnRender(DrawingContext dc)
        {
            var accent = (AdornedElement as FrameworkElement)?.TryFindResource("AccentFillColorDefaultBrush") as SolidColorBrush
                         ?? Brushes.DodgerBlue;
            var fill = new SolidColorBrush(Color.FromArgb(0x26, accent.Color.R, accent.Color.G, accent.Color.B));
            var size = AdornedElement.RenderSize;
            dc.DrawRoundedRectangle(fill, new Pen(accent, 2), new Rect(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2)), 14, 14);
        }
    }
}
