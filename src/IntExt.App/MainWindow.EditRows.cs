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
/// che ne cambia le larghezze, sotto ogni riga quello che ne cambia l'altezza. Con la tastiera: Tab porta su un riquadro,
/// Alt più una freccia lo sposta, Canc lo nasconde; il menu del tasto destro ha le stesse mosse. Le pagine di grafici sono
/// sempre a righe; le altre ci vanno entrando qui, e se alla fine non si è toccato niente tornano esattamente com'erano.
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
        ClearTabRoom();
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
        ClearTabRoom();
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
            if (Nullable.Equals(rows[row].Height, value)) return false;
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

    private const double DropMarkThickness = EditChrome.MarkThickness;

    private bool IsRegionDragging(RegionAdorner from) => ReferenceEquals(_dragFrom, from);

    private void BeginRegionDrag(RegionAdorner from)
    {
        CancelRegionDrag();
        _dragFrom = from;
        _drop = null;
        from.SetDragging(true);
        ShowTabs(false);
    }

    /// <summary>Le linguette di tutti i riquadri: spariscono finché se ne trascina uno (vedi <see cref="RegionAdorner.SetTabShown"/>).</summary>
    private void ShowTabs(bool shown)
    {
        foreach (var (adorner, _) in _editAdorners) (adorner as RegionAdorner)?.SetTabShown(shown);
    }

    private void MoveRegionDrag(Point screen)
    {
        if (_dragFrom is null) return;
        _dragPointer = screen;
        ShowDropAt(screen);
        FollowDragScroll();
    }

    /// <summary>Mostra dove cadrebbe il riquadro trascinato, con il mouse in quel punto dello schermo.</summary>
    private void ShowDropAt(Point screen)
    {
        if (_dragFrom is null) return;
        if (_myPageEdit is { } my)
        {
            my.ShowDrop(_dragFrom.Region.Key, screen);
            return;
        }
        if (TargetOf(_dragFrom.Region) is not { } t) return;
        _drop = PresentationSource.FromVisual(t.Panel) is null ? null : DropAt(t, _dragFrom.Region.Key, t.Panel.PointFromScreen(screen));
        t.Chrome?.SetMark(_drop?.Mark);
    }

    // ---------------- Scorrere mentre si trascina ----------------

    /// <summary>Ultimo punto del mouse durante un trascinamento, sullo schermo.</summary>
    private Point _dragPointer;
    private System.Windows.Threading.DispatcherTimer? _dragScrollTimer;

    /// <summary>Fascia in alto e in basso della pagina in cui, trascinando un riquadro, la pagina scorre da sola.</summary>
    private const double DragScrollZone = 56;

    /// <summary>
    /// Trascinando un riquadro vicino al bordo alto o basso della pagina, la pagina scorre da quella parte: più ci si
    /// avvicina al bordo (o lo si supera) più va veloce. Senza, un riquadro non si poteva portare in una riga fuori dalla
    /// vista: bisognava lasciarlo a metà strada, scorrere e riprenderlo. Scorre a tempo, anche a mouse fermo.
    /// </summary>
    private void FollowDragScroll()
    {
        if (DragScrollStep() == 0)
        {
            _dragScrollTimer?.Stop();
            return;
        }
        if (_dragScrollTimer is null)
        {
            _dragScrollTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(20) };
            _dragScrollTimer.Tick += (_, _) => DragScrollTick();
        }
        _dragScrollTimer.Start();
    }

    private void DragScrollTick()
    {
        var step = _dragFrom is null ? 0 : DragScrollStep();
        if (step == 0 || DragScroller() is not { } scroll)
        {
            _dragScrollTimer?.Stop();
            return;
        }
        var before = scroll.VerticalOffset;
        scroll.ScrollToVerticalOffset(Math.Clamp(before + step, 0, scroll.ScrollableHeight));
        scroll.UpdateLayout();
        if (Math.Abs(scroll.VerticalOffset - before) < 0.5)
        {
            _dragScrollTimer?.Stop(); // arrivati in cima o in fondo
            return;
        }
        // La pagina è scorsa sotto il mouse fermo: la linea va dove il riquadro cadrebbe adesso.
        ShowDropAt(_dragPointer);
    }

    /// <summary>La cornice che fa scorrere la pagina del riquadro trascinato, se ha dove scorrere.</summary>
    private ScrollViewer? DragScroller()
    {
        for (DependencyObject? e = _dragFrom?.Region.Element; e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is ScrollViewer { ScrollableHeight: > 0.5 } scroll && PresentationSource.FromVisual(scroll) is not null) return scroll;
        return null;
    }

    /// <summary>Di quanto scorrere a ogni passo: negativo in su, positivo in giù, zero lontano dai bordi.</summary>
    private double DragScrollStep()
    {
        if (DragScroller() is not { } scroll) return 0;
        var y = scroll.PointFromScreen(_dragPointer).Y;
        var height = scroll.ActualHeight;
        if (height < DragScrollZone * 3) return 0; // una pagina così bassa sarebbe tutta fascia
        var depth = y < DragScrollZone ? (DragScrollZone - y) / DragScrollZone
            : y > height - DragScrollZone ? (y - (height - DragScrollZone)) / DragScrollZone : 0;
        if (depth <= 0) return 0;
        var up = y < DragScrollZone;
        if (up ? scroll.VerticalOffset <= 0.5 : scroll.VerticalOffset >= scroll.ScrollableHeight - 0.5) return 0;
        // Da 3 a 18 punti ogni 20 millesimi di secondo: lento per fermarsi sulla riga giusta, svelto per attraversare la pagina.
        var speed = 3 + 15 * Math.Min(1, depth) * Math.Min(1, depth);
        return up ? -speed : speed;
    }

    /// <summary>Lascia il riquadro dove dice la linea; senza linea (o con <paramref name="commit"/> false) resta dov'era.</summary>
    private void EndRegionDrag(bool commit)
    {
        var from = _dragFrom;
        var drop = _drop;
        _dragFrom = null;
        _drop = null;
        _dragScrollTimer?.Stop();
        if (from is null) return;
        from.SetDragging(false);
        ShowTabs(true);
        if (_myPageEdit is { } my)
        {
            my.EndDrop(commit);
            return;
        }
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
        // Fra due righe c'è anche lo spazio delle linguette: la metà è quella di tutto lo spazio.
        var halfRow = panel.RowSpace / 2;
        var width = panel.ActualWidth;
        var end = lines[^1].Top + lines[^1].Height;

        RowsDrop NewRow(int at)
        {
            // La linea sta a metà dello spazio sopra la prima riga che resterà sotto quella nuova; in fondo, sotto l'ultima.
            var below = lines.Where(l => l.Row >= at).Select(l => (double?)l.Top).FirstOrDefault();
            double y;
            if (below is { } top)
            {
                var over = lines.Where(l => l.Top < top).Select(l => (double?)(l.Top + l.Height)).LastOrDefault();
                y = over is { } bottom ? (bottom + top) / 2 : top / 2;
            }
            else y = end + half;
            y = Math.Clamp(y, DropMarkThickness / 2, Math.Max(DropMarkThickness / 2, panel.ActualHeight - DropMarkThickness / 2));
            return new RowsDrop(null, false, at, new Rect(0, y - DropMarkThickness / 2, width, DropMarkThickness));
        }

        RowsDrop drop;
        if (p.Y < lines[0].Top) drop = NewRow(lines[0].Row);
        else if (p.Y >= end) drop = NewRow(lines[^1].Row + 1);
        else
        {
            var line = lines.FirstOrDefault(l => p.Y < l.Top + l.Height + halfRow, lines[^1]);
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

    // ---------------- Tastiera e menu del riquadro ----------------

    /// <summary>
    /// La mossa di una freccia: a sinistra o a destra il riquadro si scambia con il vicino nella sua riga; in su o in giù
    /// esce in una riga sua, e da lì entra nella riga accanto. Insistendo attraversa tutta la pagina.
    /// </summary>
    private static bool ArrowMove(List<LayoutRow> rows, string key, Key arrow, Func<string, bool> visible) => arrow switch
    {
        Key.Left => RowLayout.Shift(rows, key, -1, visible),
        Key.Right => RowLayout.Shift(rows, key, +1, visible),
        Key.Up => RowLayout.ShiftRow(rows, key, -1, visible),
        Key.Down => RowLayout.ShiftRow(rows, key, +1, visible),
        _ => false,
    };

    /// <summary>Sposta un riquadro con una freccia (Alt+freccia, o la voce del menu). False se da quella parte non c'è posto.</summary>
    private bool MoveRegionByArrow(PageRegion region, Key arrow)
    {
        if (!CanMove(region)) return false;
        var card = _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().FirstOrDefault(a => ReferenceEquals(a.Region.Element, region.Element));
        // Le cornici restano quelle (i riquadri sono gli stessi): così la tastiera non perde il riquadro che sta spostando.
        var moved = _myPageEdit is { } my
            ? my.StepTile(region.Key, ArrowOf(arrow))
            : TargetOf(region) is { } t && RowsChange(t, rows => ArrowMove(rows, region.Key, arrow, t.Panel.IsShown), refresh: false);
        if (!moved)
        {
            Announce(card, L.T("main.it-cant-go-any-further-this"));
            return false;
        }
        _editPage?.UpdateLayout();
        UpdateCardOrder();
        // Con il riquadro resta a schermo anche la sua linguetta, che gli sta sopra.
        var rise = _myPageEdit is null ? RowsPanel.TabRise : 0;
        region.Element.BringIntoView(new Rect(0, -rise, region.Element.ActualWidth, region.Element.ActualHeight + rise));
        if (card is not null) Announce(card, AutomationProperties.GetItemStatus(card));
        return true;
    }

    /// <summary>Fa dire a un lettore di schermo che cosa è successo al riquadro: spostandolo la tastiera resta dov'è, e da solo non direbbe niente.</summary>
    private static void Announce(RegionAdorner? card, string text)
    {
        if (card is null || text.Length == 0) return;
        // Il «peer» esiste solo se un lettore di schermo sta ascoltando: altrimenti non c'è niente da fare.
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(card)?.RaiseNotificationEvent(
            System.Windows.Automation.AutomationNotificationKind.ActionCompleted,
            System.Windows.Automation.AutomationNotificationProcessing.MostRecent, text, "RiquadroSpostato");
    }

    /// <summary>
    /// I tasti di «Personalizza». Con un riquadro scelto (ci si arriva con Tab, o con un clic) Alt più una freccia lo sposta
    /// e Canc lo nasconde; le frecce da sole passano al riquadro vicino. Esc lascia a metà un trascinamento, e tutto resta
    /// com'era. Passano prima delle scorciatoie dell'app: su un riquadro Alt+freccia vuol dire «sposta», qualunque cosa
    /// gli sia stata assegnata in Impostazioni.
    /// </summary>
    private bool EditKey(KeyEventArgs e)
    {
        if (!EditKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers, Keyboard.FocusedElement as RegionAdorner)) return false;
        return e.Handled = true;
    }

    /// <summary>Lo stesso, dati il tasto, i tasti tenuti premuti e il riquadro che ha la tastiera. True se il tasto era per «Personalizza».</summary>
    private bool EditKey(Key key, ModifierKeys modifiers, RegionAdorner? card)
    {
        if (!_editing) return false;
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            if (_dragFrom is not null)
            {
                CancelRegionDrag();
                Mouse.Capture(null);
                return true;
            }
            if (Mouse.Captured is Thumb { IsDragging: true } grip && EditChrome.IsGrip(grip))
            {
                grip.CancelDrag();
                return true;
            }
            return false;
        }
        if (card is null || !_editAdorners.Any(a => ReferenceEquals(a.Adorner, card))) return false;
        var arrow = key is Key.Left or Key.Right or Key.Up or Key.Down;
        if (modifiers == ModifierKeys.Alt && arrow)
        {
            MoveRegionByArrow(card.Region, key);
            return true; // anche se da quella parte non c'è posto: qui il tasto non deve fare altro
        }
        if (modifiers == ModifierKeys.None && key == Key.Delete)
        {
            HideRegionByKey(card);
            return true;
        }
        if (modifiers == ModifierKeys.None && arrow)
        {
            // Senza questo la freccia porterebbe la tastiera sul controllo più vicino, anche dentro un riquadro coperto dalla cornice.
            NeighbourOf(card, key)?.Focus();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Il riquadro vicino in una direzione: a sinistra e a destra il precedente e il seguente nell'ordine di lettura, in su
    /// e in giù quello della riga accanto che sta più sopra (o sotto) il centro di questo.
    /// </summary>
    private RegionAdorner? NeighbourOf(RegionAdorner card, Key arrow)
    {
        if (_editPage is not { } page) return null;
        if (_myPageEdit is { } my)
            return my.NeighbourOf(card.Region.Key, ArrowOf(arrow)) is { } key ? CardOrder().FirstOrDefault(c => c.Region.Key == key) : null;
        var cards = CardOrder().Select(c => (Card: c, Box: new Rect(c.Region.Element.TranslatePoint(new Point(), page), c.Region.Element.RenderSize))).ToList();
        var at = cards.FindIndex(c => ReferenceEquals(c.Card, card));
        if (at < 0) return null;
        if (arrow is Key.Left or Key.Right)
            return arrow == Key.Left ? (at > 0 ? cards[at - 1].Card : null) : at + 1 < cards.Count ? cards[at + 1].Card : null;
        var me = cards[at].Box;
        var centre = me.Left + me.Width / 2;
        var others = arrow == Key.Up
            ? cards.Where(c => c.Box.Top < me.Top - 1).ToList()
            : cards.Where(c => c.Box.Top > me.Top + 1).ToList();
        if (others.Count == 0) return null;
        var line = arrow == Key.Up ? others.Max(c => c.Box.Top) : others.Min(c => c.Box.Top);
        return others.Where(c => Math.Abs(c.Box.Top - line) < 1)
            .OrderBy(c => centre < c.Box.Left ? c.Box.Left - centre : centre > c.Box.Right ? centre - c.Box.Right : 0).First().Card;
    }

    /// <summary>Canc su un riquadro (o «Nascondi» dal suo menu): lo nasconde, e la tastiera passa al riquadro dopo (a quello prima, se era l'ultimo).</summary>
    private void HideRegionByKey(RegionAdorner card)
    {
        if (!CanHide(card.Region)) return;
        var order = CardOrder();
        var at = order.IndexOf(card);
        _focusAfterRefresh = (at >= 0 && at + 1 < order.Count ? order[at + 1] : at > 0 ? order[at - 1] : null)?.Region.Key;
        ShowRegion(card.Region, false);
    }

    /// <summary>Le cornici dei riquadri a schermo, nell'ordine in cui si leggono: dall'alto in basso, da sinistra a destra.</summary>
    private List<RegionAdorner> CardOrder()
    {
        if (_editPage is not { } page) return [];
        // In La mia pagina l'ordine è quello dell'elenco: in una riga i riquadri possono cominciare ad altezze diverse.
        if (_myPageEdit is { } my)
            return _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().Where(a => a.Region.Element.IsVisible)
                .Select(a => (Card: a, At: my.PlaceOf(a.Region.Key)?.Place ?? int.MaxValue)).OrderBy(c => c.At).Select(c => c.Card).ToList();
        return _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().Where(a => a.Region.Element.IsVisible)
            .Select(a => (Card: a, At: a.Region.Element.TranslatePoint(new Point(), page)))
            .OrderBy(c => Math.Round(c.At.Y)).ThenBy(c => c.At.X).Select(c => c.Card).ToList();
    }

    /// <summary>
    /// Ordine dei riquadri per la tastiera, come si leggono a schermo: Tab li passa così, prima del resto della finestra.
    /// Chi usa un lettore di schermo sente anche dove sta il riquadro («riga 2 di 3, posto 1 di 2»).
    /// </summary>
    private void UpdateCardOrder()
    {
        _cardOrderQueued = false;
        var order = CardOrder();
        for (var i = 0; i < order.Count; i++)
        {
            var card = order[i];
            KeyboardNavigation.SetTabIndex(card, 1 + i);
            var place = _myPageEdit is not null ? L.T("main.position", i + 1, order.Count) : "";
            if (TargetOf(card.Region) is { } t && t.Panel.PlaceOf(card.Region.Key) is { } p)
            {
                var lines = t.Panel.Lines;
                var line = 1 + lines.Select((l, n) => (l, n)).Where(x => x.l.Row == p.Row && x.l.Line == p.Line).Select(x => x.n).FirstOrDefault();
                place = L.T("main.row-position", line, lines.Count, p.Index + 1, p.Count);
            }
            AutomationProperties.SetItemStatus(card, place);
        }
    }

    private bool _cardOrderQueued;

    /// <summary>
    /// La disposizione è cambiata senza che si rifacessero le cornici (un bordo trascinato, la finestra stretta che manda
    /// a capo una riga): l'ordine dei riquadri si rifà appena la pagina è a posto, una volta sola per quante siano le richieste.
    /// </summary>
    private void QueueCardOrder()
    {
        if (_cardOrderQueued || !_editing) return;
        _cardOrderQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (!_cardOrderQueued) return;
            _cardOrderQueued = false;
            if (_editing) UpdateCardOrder();
        });
    }

    /// <summary>
    /// Menu di un riquadro in «Personalizza»: le stesse mosse della tastiera, con i loro tasti scritti accanto; poi le
    /// misure che si possono rimettere com'erano all'inizio (della riga, oppure del riquadro in La mia pagina, che ha
    /// anche le sue larghezze pronte), e in fondo «Nascondi» (in La mia pagina «Togli»). Dove i riquadri non si spostano
    /// resta solo «Nascondi».
    /// </summary>
    private List<object> RegionMenu(RegionAdorner card)
    {
        var region = card.Region;
        var items = new List<object>();
        void Moves(Func<Key, bool> can)
        {
            foreach (var (header, gesture, arrow) in new[]
                     {
                         (L.T("main.move-left"), "Alt+←", Key.Left), (L.T("main.move-right"), "Alt+→", Key.Right),
                         (L.T("main.move-up"), "Alt+↑", Key.Up), (L.T("main.move-down"), "Alt+↓", Key.Down),
                     })
            {
                var item = MenuGrammar.Plain(header, () =>
                {
                    MoveRegionByArrow(region, arrow);
                    card.Focus(); // chiuso il menu si può andare avanti con Alt e le frecce
                }, can(arrow));
                item.InputGestureText = gesture;
                items.Add(item);
            }
            items.Add(new Separator());
        }
        if (_myPageEdit is { } my)
        {
            Moves(arrow => my.CanStep(region.Key, ArrowOf(arrow)));
            items.AddRange(my.SizeItems(region.Key));
            items.Add(new Separator());
        }
        else if (TargetOf(region) is { } t && RowLayout.RowOf(t.Rows, region.Key) is >= 0 and var row)
        {
            Moves(arrow => ArrowMove(RowLayout.Clone(t.Rows), region.Key, arrow, t.Panel.IsShown));
            // Le cornici si rifanno: il riquadro del menu resta quello scelto.
            void Measure(Action change)
            {
                _focusAfterRefresh = region.Key;
                change();
            }
            items.Add(MenuGrammar.Plain(L.T("main.equal-widths-in-this-row"), () => Measure(() => RowsSetWeights(t, row, null, refresh: true)), t.Rows[row].Weights is not null));
            items.Add(MenuGrammar.Plain(L.T("main.automatic-height-for-this-row"), () => Measure(() => RowsSetHeight(t, row, null, refresh: true)), t.Rows[row].Height is not null));
            items.Add(new Separator());
        }
        var hide = MenuGrammar.Plain(L.T("main.text", _myPageEdit is null ? L.T("main.hide-2") : L.T("main.remove-2"), region.Title), () => HideRegionByKey(card), CanHide(region));
        hide.InputGestureText = L.T("main.delete");
        items.Add(hide);
        return items;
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
            _mark = EditChrome.Mark();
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

        /// <summary>Un bordo e lo spazio che occupa nel pannello (per il collaudo): «h:riga:a capo» sotto una riga, «w:riquadro» alla destra di un riquadro.</summary>
        internal (Thumb Grip, Rect Place)? GripOf(string key) => _grips.TryGetValue(key, out var grip) ? (grip, _places[key]) : null;

        /// <summary>Il collaudo non ha un mouse: dice lui dove sarebbe, nelle coordinate del pannello.</summary>
        internal Point? PointerForTest { get; set; }

        /// <summary>
        /// Dove sta il mouse nel pannello. I bordi leggono il punto e non lo spostamento che arriva con l'evento: mentre si
        /// trascina la riga cambia misura sotto il mouse, e lo spostamento da solo si sommerebbe due volte.
        /// </summary>
        private Point Pointer() => PointerForTest ?? Mouse.GetPosition(_panel);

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
            _owner.QueueCardOrder();
        }

        /// <summary>
        /// Bordo sotto una riga (sotto ognuna delle sue righe a capo, se la finestra è stretta): trascinandolo la riga
        /// prende l'altezza che le si dà; doppio clic, di nuovo automatica.
        /// </summary>
        private Thumb HeightGrip(int row, int wrap)
        {
            var grip = EditChrome.Grip(vertical: false, L.T("main.drag-to-change-row-height-double"));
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
                grab = Pointer().Y - (line.Top + line.Height);
                before = _target.Rows[row].Height;
            };
            grip.DragDelta += (_, _) =>
            {
                if (!ready) return;
                moved = true;
                _owner.RowsSetHeight(_target, row, Pointer().Y - grab - top, refresh: false);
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
            var grip = EditChrome.Grip(vertical: true, L.T("main.drag-to-change-width-these-two"));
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
                grab = Pointer().X - rects[index]!.Value.Right;
                before = _target.Rows[row].Weights?.ToArray();
            };
            grip.DragDelta += (_, _) =>
            {
                if (index < 0) return;
                moved = true;
                var resized = RowLayout.Resize(widths, index, Pointer().X - grab - left, RowsPanel.MinCardWidth);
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
