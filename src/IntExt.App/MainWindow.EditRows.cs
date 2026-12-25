using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// I riquadri in «Personalizza»: si trascinano, e una linea mostra dove cadranno. Accanto a un altro riquadro entrano nella
/// sua riga (al massimo quattro affiancati), fra due righe ne aprono una nuova. Fra due riquadri affiancati c'è il bordo
/// che ne cambia le larghezze, sotto ogni riga quello che ne cambia l'altezza. Le pagine di grafici sono sempre a righe;
/// le altre ci vanno entrando qui, e se alla fine non si è toccato niente tornano esattamente com'erano.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// Le righe della pagina che si sta personalizzando, come stanno a schermo: quelle di una pagina di grafici
    /// (<see cref="Board"/>) o quelle dei riquadri di un'altra pagina. Ogni modifica passa da qui alla copia di lavoro
    /// (_editWorking).
    /// </summary>
    private sealed class RowsTarget
    {
        public required RowsPanel Panel;
        public required List<LayoutRow> Rows;
        public CardBoard? Board;

        /// <summary>
        /// Righe già scelte per riquadri che adesso la pagina non mostra (l'altra vista della stessa scheda: Traceroute
        /// rispetto a Ping, i due elenchi di Dispositivi): qui non si vedono e non si toccano, e si salvano com'erano.
        /// </summary>
        public List<LayoutRow> Kept = new();

        /// <summary>Bordi da trascinare e linea di inserimento, disegnati sopra il pannello.</summary>
        public RowsChrome? Chrome;
        public AdornerLayer? ChromeLayer;
    }

    /// <summary>Al più una voce: una pagina ha le righe dei suoi grafici oppure quelle dei suoi riquadri.</summary>
    private readonly List<RowsTarget> _rowsTargets = new();

    // ---------------- Entrare e uscire ----------------

    /// <summary>Mette in righe la pagina (quelle scelte, o quelle in cui i riquadri stanno adesso) e mostra i bordi da trascinare.</summary>
    private void EnterRowsEdit()
    {
        ExitRowsChrome();
        _rowsTargets.Clear();
        if (_editPage is not { } page) return;
        page.UpdateLayout();

        // Pagina di grafici: le righe sono le sue e sono già a schermo (quelle scelte o quelle iniziali).
        if (CardBoard.Live().FirstOrDefault(b => IsInsidePage(b.Host, page)) is { } board)
            _rowsTargets.Add(new RowsTarget { Panel = board.RowsPanel, Rows = board.CurrentRows(), Board = board });
        // Le Panoramiche animate restano come sono (proposta approvata il 16/12): lì i riquadri si possono solo nascondere.
        else if (_editNav is not ("NavNetOverview" or "NavSysOverview") && PageEditor.RowRegions(page) is { Count: > 0 } regions)
        {
            // Le righe già scelte per i riquadri che la pagina mostra adesso; i riquadri che non ne hanno ancora una
            // entrano dove stanno a schermo, e le righe dei riquadri di un'altra vista si tengono da parte.
            var keys = regions.Select(r => r.Key).ToList();
            var chosen = _editWorking.Rows ?? [];
            var here = chosen.Where(r => r.Cards.Any(keys.Contains)).ToList();
            var kept = chosen.Where(r => !r.Cards.Any(keys.Contains)).ToList();
            var placed = here.SelectMany(r => r.Cards).ToHashSet();
            var rows = RowLayout.Clone(here);
            if (regions.Where(r => !placed.Contains(r.Key)).ToList() is { Count: > 0 } fresh) rows.AddRange(PageEditor.DeriveRows(page, fresh));
            rows = RowLayout.Normalize(rows, keys);
            try
            {
                if (PageEditor.ShowRows(page, regions, rows) && PageEditor.RowsOf(page) is { } panel)
                    _rowsTargets.Add(new RowsTarget { Panel = panel, Rows = RowLayout.Clone(panel.Rows), Kept = RowLayout.Clone(kept) });
            }
            catch (Exception ex)
            {
                CrashLog.Write("Personalizza: righe non disponibili su " + _editNav, ex);
                PageEditor.HideRows(page);
            }
        }
        foreach (var t in _rowsTargets) ShowRowsChrome(t);
    }

    private static bool IsInsidePage(DependencyObject element, DependencyObject page)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
            if (ReferenceEquals(e, page)) return true;
        return false;
    }

    /// <summary>
    /// Fine della modalità: via i bordi. Le righe toccate sono già nella copia di lavoro; una pagina in cui non se n'è
    /// toccata nessuna non ne salva, e con la disposizione applicata subito dopo torna com'era.
    /// </summary>
    private void LeaveRowsEdit()
    {
        CancelRegionDrag();
        ExitRowsChrome();
        _rowsTargets.Clear();
    }

    private void ShowRowsChrome(RowsTarget t)
    {
        t.Panel.Editing = true;
        if (AdornerLayer.GetAdornerLayer(t.Panel) is not { } layer) return;
        t.Chrome = new RowsChrome(t.Panel, this, t);
        t.ChromeLayer = layer;
        layer.Add(t.Chrome);
    }

    private void ExitRowsChrome()
    {
        foreach (var t in _rowsTargets)
        {
            t.Panel.Editing = false;
            if (t.Chrome is not { } chrome) continue;
            chrome.Release();
            t.ChromeLayer?.Remove(chrome);
            t.Chrome = null;
            t.ChromeLayer = null;
        }
    }

    // ---------------- Modifiche alle righe ----------------

    private RowsTarget? TargetOf(PageRegion region) =>
        _rowsTargets.FirstOrDefault(t => region.Board is { } b ? ReferenceEquals(t.Board, b) : t.Board is null && t.Panel.Keys.Contains(region.Key));

    /// <summary>
    /// Applica una modifica alle righe della pagina: entra nella copia di lavoro e si vede subito; si salva con Fine.
    /// <paramref name="change"/> dice se ha cambiato qualcosa: se no, non succede niente e la pagina resta senza righe sue.
    /// </summary>
    private bool RowsChange(RowsTarget t, Func<List<LayoutRow>, bool> change, bool refresh = true)
    {
        if (!change(t.Rows)) return false;
        t.Rows = RowLayout.Normalize(t.Rows, t.Rows.SelectMany(r => r.Cards).Concat(t.Panel.Keys).Distinct().ToList());
        _editWorking.Rows = RowLayout.Clone(t.Rows.Concat(t.Kept));
        if (t.Board is { } board) board.Apply(_editWorking);
        else t.Panel.SetRows(t.Rows);
        if (refresh) RefreshEditOverlay();
        return true;
    }

    /// <summary>Altezza di una riga, trascinando il bordo sotto di lei; null = di nuovo automatica.</summary>
    private void RowsSetHeight(RowsTarget t, int row, double? height, bool refresh)
    {
        if (row < 0 || row >= t.Rows.Count) return;
        var value = height is { } h && double.IsFinite(h) ? Math.Round(Math.Max(RowsPanel.MinFixedRow, h)) : (double?)null;
        RowsChange(t, rows =>
        {
            if (rows[row].Height == value) return false;
            rows[row].Height = value;
            return true;
        }, refresh);
    }

    /// <summary>
    /// Larghezze dei riquadri a schermo di una riga (<paramref name="cards"/> da sinistra a destra, in DIP), trascinando il
    /// bordo fra due di loro.
    /// </summary>
    private void RowsSetWidths(RowsTarget t, int row, IReadOnlyList<string> cards, IReadOnlyList<double> widths, bool refresh)
    {
        if (row < 0 || row >= t.Rows.Count) return;
        var trial = t.Rows[row].Clone();
        RowLayout.SetWidths(trial, cards, widths, RowsPanel.Gap);
        RowsSetWeights(t, row, trial.Weights, refresh);
    }

    /// <summary>Proporzioni dei riquadri di una riga; null = larghezze uguali.</summary>
    private void RowsSetWeights(RowsTarget t, int row, double[]? weights, bool refresh)
    {
        if (row < 0 || row >= t.Rows.Count) return;
        RowsChange(t, rows =>
        {
            if ((rows[row].Weights ?? []).SequenceEqual(weights ?? [])) return false;
            rows[row].Weights = weights?.ToArray();
            return true;
        }, refresh);
    }

    // ---------------- Trascinare un riquadro ----------------

    /// <summary>
    /// Dove cadrebbe il riquadro trascinato: accanto a un altro (<paramref name="Beside"/>, prima o dopo) oppure in una
    /// riga nuova, in posizione <paramref name="NewRowAt"/> fra le righe. <paramref name="Mark"/> è la linea da disegnare,
    /// nelle coordinate del pannello.
    /// </summary>
    private readonly record struct RowsDrop(string? Beside, bool After, int NewRowAt, Rect Mark);

    private RegionAdorner? _dragFrom;
    private RowsDrop? _drop;

    /// <summary>Parte della larghezza di un riquadro, a sinistra e a destra, che vuol dire «mettilo accanto».</summary>
    private const double BesideZone = 0.28;

    private const double DropMarkThickness = 4;

    private bool IsRegionDragging(RegionAdorner from) => ReferenceEquals(_dragFrom, from);

    private void BeginRegionDrag(RegionAdorner from)
    {
        CancelRegionDrag();
        _dragFrom = from;
        _drop = null;
        from.SetDragging(true);
    }

    private void MoveRegionDrag(Point screen)
    {
        if (_dragFrom is null || TargetOf(_dragFrom.Region) is not { } t) return;
        _drop = PresentationSource.FromVisual(t.Panel) is null ? null : DropAt(t, _dragFrom.Region.Key, t.Panel.PointFromScreen(screen));
        t.Chrome?.SetMark(_drop?.Mark);
    }

    /// <summary>Lascia il riquadro dove dice la linea; senza linea (o con <paramref name="commit"/> false) resta dov'era.</summary>
    private void EndRegionDrag(bool commit)
    {
        var from = _dragFrom;
        var drop = _drop;
        _dragFrom = null;
        _drop = null;
        if (from is null) return;
        from.SetDragging(false);
        if (TargetOf(from.Region) is not { } t) return;
        t.Chrome?.SetMark(null);
        if (commit && drop is { } d) ApplyDrop(t, from.Region.Key, d);
    }

    private void CancelRegionDrag() => EndRegionDrag(commit: false);

    private bool ApplyDrop(RowsTarget t, string key, RowsDrop drop) => RowsChange(t, rows => drop.Beside is { } other
        ? RowLayout.PlaceBeside(rows, key, other, drop.After, t.Panel.IsShown)
        : RowLayout.MoveToNewRow(rows, key, drop.NewRowAt, t.Panel.IsShown));

    /// <summary>
    /// Che cosa vuol dire lasciare il riquadro <paramref name="key"/> nel punto <paramref name="p"/> del pannello. Sopra un
    /// altro riquadro: sul suo lato sinistro o destro gli va accanto, nel mezzo apre una riga nuova sopra (metà alta) o
    /// sotto (metà bassa) la riga di quello. Lo spazio fra due riquadri e fra due righe appartiene per metà a ciascuno,
    /// così non c'è un punto della pagina che non voglia dire niente. In una riga che ne mostra già quattro non entra:
    /// va in una riga nuova subito sotto. Null se lì il riquadro c'è già (nessuna linea, e lasciandolo non cambia nulla).
    /// </summary>
    private static RowsDrop? DropAt(RowsTarget t, string key, Point p)
    {
        var panel = t.Panel;
        var lines = panel.Lines;
        if (lines.Count == 0) return null;
        const double half = RowsPanel.Gap / 2;
        var width = panel.ActualWidth;
        var end = lines[^1].Top + lines[^1].Height;

        RowsDrop NewRow(int at)
        {
            // La linea sta nello spazio sopra la prima riga che resterà sotto quella nuova; in fondo, sotto l'ultima.
            var below = lines.Where(l => l.Row >= at).Select(l => (double?)l.Top).FirstOrDefault();
            var y = Math.Clamp(below is { } top ? top - half : end + half, DropMarkThickness / 2, Math.Max(DropMarkThickness / 2, panel.ActualHeight - DropMarkThickness / 2));
            return new RowsDrop(null, false, at, new Rect(0, y - DropMarkThickness / 2, width, DropMarkThickness));
        }

        RowsDrop drop;
        if (p.Y < lines[0].Top) drop = NewRow(lines[0].Row);
        else if (p.Y >= end) drop = NewRow(lines[^1].Row + 1);
        else
        {
            var line = lines.FirstOrDefault(l => p.Y < l.Top + l.Height + half, lines[^1]);
            var cards = line.Cards.Select(k => (Key: k, Rect: panel.RectOf(k))).Where(c => c.Rect is not null).Select(c => (c.Key, Rect: c.Rect!.Value)).ToList();
            if (cards.Count == 0 || line.Row >= t.Rows.Count) return null;
            var over = cards.FirstOrDefault(c => p.X < c.Rect.Right + half, cards[^1]);
            var fx = (p.X - over.Rect.Left) / Math.Max(1, over.Rect.Width);
            var beside = fx < BesideZone || fx > 1 - BesideZone;
            var row = t.Rows[line.Row];
            if (beside && over.Key == key) return null;
            if (beside && !row.Cards.Contains(key) && row.Cards.Count(panel.IsShown) >= RowLayout.MaxPerRow)
                drop = NewRow(line.Row + 1);
            else if (beside)
            {
                var after = fx > 0.5;
                var x = Math.Clamp(after ? over.Rect.Right + half : over.Rect.Left - half, DropMarkThickness / 2, Math.Max(DropMarkThickness / 2, width - DropMarkThickness / 2));
                drop = new RowsDrop(over.Key, after, -1, new Rect(x - DropMarkThickness / 2, line.Top, DropMarkThickness, line.Height));
            }
            else drop = NewRow(p.Y < over.Rect.Top + over.Rect.Height / 2 ? line.Row : line.Row + 1);
        }

        // Se lì c'è già, non c'è niente da mostrare.
        var trial = RowLayout.Clone(t.Rows);
        var changes = drop.Beside is { } other
            ? RowLayout.PlaceBeside(trial, key, other, drop.After, panel.IsShown)
            : RowLayout.MoveToNewRow(trial, key, drop.NewRowAt, panel.IsShown);
        return changes ? drop : null;
    }

    // ---------------- Menu del riquadro in «Personalizza» ----------------

    private ContextMenu? RowsMenu(PageRegion region)
    {
        if (TargetOf(region) is not { } t) return null;
        var row = RowLayout.RowOf(t.Rows, region.Key);
        if (row < 0) return null;
        var menu = new ContextMenu();
        menu.Items.Add(MenuGrammar.Plain("Larghezze uguali nella riga", () => RowsSetWeights(t, row, null, refresh: true), t.Rows[row].Weights is not null));
        menu.Items.Add(MenuGrammar.Plain("Altezza automatica per la riga", () => RowsSetHeight(t, row, null, refresh: true), t.Rows[row].Height is not null));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuGrammar.Plain($"Nascondi «{region.Title}»", () => ShowRegion(region, false), CanHide(region)));
        return menu;
    }

    // ---------------- Bordi e linea di inserimento ----------------

    /// <summary>
    /// Quello che «Personalizza» disegna sopra un pannello di righe: il bordo fra due riquadri affiancati (ne cambia le
    /// larghezze), il bordo sotto ogni riga (ne cambia l'altezza) e, mentre si trascina un riquadro, la linea che mostra
    /// dove cadrà. Segue da solo la disposizione del pannello: i bordi stanno sempre negli spazi fra i riquadri.
    /// </summary>
    private sealed class RowsChrome : Adorner
    {
        private readonly VisualCollection _visuals;
        private readonly RowsPanel _panel;
        private readonly MainWindow _owner;
        private readonly RowsTarget _target;
        private readonly Dictionary<string, Thumb> _grips = new();
        private readonly Dictionary<string, Rect> _places = new();
        private readonly Border _mark;
        private Rect? _markRect;

        public RowsChrome(RowsPanel panel, MainWindow owner, RowsTarget target) : base(panel)
        {
            _panel = panel;
            _owner = owner;
            _target = target;
            _visuals = new VisualCollection(this);
            _mark = new Border { CornerRadius = new CornerRadius(DropMarkThickness / 2), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
            _mark.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
            _visuals.Add(_mark);
            panel.Arranged += Follow;
            Follow();
        }

        /// <summary>Smette di seguire il pannello (prima di togliere i bordi).</summary>
        public void Release() => _panel.Arranged -= Follow;

        /// <summary>La linea che mostra dove cadrà il riquadro trascinato; null = nessuna.</summary>
        public void SetMark(Rect? rect)
        {
            if (rect == _markRect) return;
            _markRect = rect;
            _mark.Visibility = rect is null ? Visibility.Collapsed : Visibility.Visible;
            InvalidateMeasure();
        }

        /// <summary>La linea di adesso, per il collaudo.</summary>
        internal Rect? Mark => _markRect;

        /// <summary>Quanti bordi da trascinare ci sono adesso: sotto le righe e fra i riquadri (per il collaudo).</summary>
        internal (int Heights, int Widths) GripCount => (_grips.Keys.Count(k => k[0] == 'h'), _grips.Keys.Count(k => k[0] == 'w'));

        /// <summary>
        /// I bordi di adesso: uno sotto ogni riga a schermo e uno fra due riquadri affiancati. In una riga andata a capo
        /// (finestra stretta) le larghezze sono uguali per forza, e lì fra i riquadri non c'è bordo.
        /// </summary>
        private void Follow()
        {
            var wanted = new Dictionary<string, Rect>();
            foreach (var line in _panel.Lines)
            {
                wanted[$"h:{line.Row}:{line.Line}"] = new Rect(0, line.Top + line.Height, Math.Max(0, _panel.ActualWidth), RowsPanel.Gap);
                if (line.Wrapped) continue;
                for (var i = 0; i < line.Cards.Count - 1; i++)
                    if (_panel.RectOf(line.Cards[i]) is { } rect)
                        wanted["w:" + line.Cards[i]] = new Rect(rect.Right, rect.Top, RowsPanel.Gap, rect.Height);
            }
            foreach (var key in _grips.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
            {
                _visuals.Remove(_grips[key]);
                _grips.Remove(key);
                _places.Remove(key);
            }
            foreach (var (key, rect) in wanted)
            {
                if (!_grips.ContainsKey(key))
                {
                    var parts = key.Split(':');
                    var grip = key[0] == 'h'
                        ? HeightGrip(int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture))
                        : WidthGrip(key[2..]);
                    _grips[key] = grip;
                    _visuals.Insert(0, grip); // sotto la linea di inserimento
                }
                _places[key] = rect;
            }
            InvalidateMeasure();
        }

        /// <summary>
        /// Bordo sotto una riga (sotto ognuna delle sue righe a capo, se la finestra è stretta): trascinandolo la riga
        /// prende l'altezza che le si dà; doppio clic, di nuovo automatica.
        /// </summary>
        private Thumb HeightGrip(int row, int wrap)
        {
            var grip = Grip(vertical: false, "Trascina per cambiare l'altezza della riga (doppio clic: automatica)");
            double top = 0, grab = 0;
            double? before = null;
            var moved = false;
            var ready = false;
            grip.DragStarted += (_, _) =>
            {
                moved = false;
                var line = _panel.Lines.FirstOrDefault(l => l.Row == row && l.Line == wrap);
                ready = line.Cards is not null && row < _target.Rows.Count;
                if (!ready) return;
                top = line.Top;
                grab = Mouse.GetPosition(_panel).Y - (line.Top + line.Height);
                before = _target.Rows[row].Height;
            };
            grip.DragDelta += (_, _) =>
            {
                if (!ready) return;
                moved = true;
                _owner.RowsSetHeight(_target, row, Mouse.GetPosition(_panel).Y - grab - top, refresh: false);
            };
            grip.DragCompleted += (_, e) =>
            {
                // Un clic senza trascinare non cambia niente: l'altezza automatica resta automatica.
                if (!ready || !moved) return;
                if (e.Canceled) _owner.RowsSetHeight(_target, row, before, refresh: false);
                _owner.RefreshEditOverlay();
            };
            grip.MouseDoubleClick += (_, e) =>
            {
                _owner.RowsSetHeight(_target, row, null, refresh: true);
                e.Handled = true;
            };
            return grip;
        }

        /// <summary>
        /// Bordo alla destra di un riquadro: trascinandolo, quello che il riquadro prende lo cede il vicino di destra.
        /// Doppio clic: tutti i riquadri della riga tornano larghi uguali.
        /// </summary>
        private Thumb WidthGrip(string card)
        {
            var grip = Grip(vertical: true, "Trascina per cambiare la larghezza dei due riquadri (doppio clic: tutti uguali nella riga)");
            var row = -1;
            var index = -1;
            double left = 0, grab = 0;
            string[] cards = [];
            double[] widths = [];
            double[]? before = null;
            var moved = false;
            grip.DragStarted += (_, _) =>
            {
                moved = false;
                index = -1;
                var line = _panel.Lines.FirstOrDefault(l => l.Cards.Contains(card));
                if (line.Cards is null || line.Wrapped || line.Row >= _target.Rows.Count) return;
                var rects = line.Cards.Select(k => _panel.RectOf(k)).ToList();
                if (rects.Any(r => r is null)) return;
                cards = line.Cards.ToArray();
                widths = rects.Select(r => r!.Value.Width).ToArray();
                row = line.Row;
                index = Array.IndexOf(cards, card);
                left = rects[index]!.Value.Left;
                grab = Mouse.GetPosition(_panel).X - rects[index]!.Value.Right;
                before = _target.Rows[row].Weights?.ToArray();
            };
            grip.DragDelta += (_, _) =>
            {
                if (index < 0) return;
                moved = true;
                var resized = RowLayout.Resize(widths, index, Mouse.GetPosition(_panel).X - grab - left, RowsPanel.MinCardWidth);
                _owner.RowsSetWidths(_target, row, cards, resized, refresh: false);
            };
            grip.DragCompleted += (_, e) =>
            {
                if (index < 0 || !moved) return;
                if (e.Canceled) _owner.RowsSetWeights(_target, row, before, refresh: false);
                _owner.RefreshEditOverlay();
            };
            grip.MouseDoubleClick += (_, e) =>
            {
                if (RowLayout.RowOf(_target.Rows, card) is >= 0 and var at) _owner.RowsSetWeights(_target, at, null, refresh: true);
                e.Handled = true;
            };
            return grip;
        }

        /// <summary>Bordo da trascinare: una barretta del colore d'accento in mezzo a uno spazio largo da prendere col mouse.</summary>
        private static Thumb Grip(bool vertical, string tip)
        {
            var bar = new FrameworkElementFactory(typeof(Border));
            bar.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var line = new FrameworkElementFactory(typeof(Border));
            line.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            line.SetResourceReference(Border.BackgroundProperty, "AppAccentBrush");
            line.SetValue(WidthProperty, vertical ? 4.0 : 48.0);
            line.SetValue(HeightProperty, vertical ? 48.0 : 4.0);
            line.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            line.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bar.AppendChild(line);
            var thumb = new Thumb
            {
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = bar },
                Cursor = vertical ? Cursors.SizeWE : Cursors.SizeNS,
                ToolTip = tip,
                Focusable = false,
            };
            AutomationProperties.SetName(thumb, tip);
            return thumb;
        }

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];

        protected override Size MeasureOverride(Size constraint)
        {
            foreach (var (key, grip) in _grips) grip.Measure(_places[key].Size);
            _mark.Measure(_markRect?.Size ?? new Size(0, 0));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var (key, grip) in _grips) grip.Arrange(_places[key]);
            _mark.Arrange(_markRect ?? new Rect(0, 0, 0, 0));
            return finalSize;
        }
    }
}
