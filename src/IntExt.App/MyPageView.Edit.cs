using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// La mia pagina in «Personalizza»: i riquadri si spostano (una linea mostra dove cadranno), si ridimensionano dai bordi e
/// si tolgono, con gli stessi gesti delle altre pagine. La finestra ci mette le sue cornici, la sua barra e la sua tastiera
/// (MainWindow.EditTiles.cs); qui c'è quello che sa solo la pagina: dove stanno i riquadri, dove cade quello che si
/// trascina, che cosa cambia nell'elenco.
/// Ogni cambio si salva subito, come sempre in questa pagina. «Annulla» rimette posto, misure e presenza dei riquadri
/// com'erano entrando, in ogni pagina personale guardata nel frattempo; quello che si fa dalle pillole in alto (pagine
/// nuove, rinominate, eliminate) non è «Personalizza» e resta.
/// </summary>
public sealed partial class MyPageView
{
    /// <summary>La pagina è in «Personalizza».</summary>
    public bool Editing { get; private set; }

    /// <summary>I riquadri a schermo non sono più gli stessi elementi (la pagina si è ricostruita): le cornici vanno rifatte.</summary>
    internal event Action? TilesChanged;

    /// <summary>Gli stessi riquadri, in altri posti o con altre misure.</summary>
    internal event Action? TilesMoved;

    /// <summary>Un riquadro com'era entrando in «Personalizza»: «Annulla» gli ridà queste misure, al suo posto nell'elenco.</summary>
    private sealed record TileBefore(MyWidget Widget, string Size, int Columns, double Height);

    /// <summary>Un riquadro tolto con la ×: resta da parte finché non si preme «Fine», e fino ad allora si rimette con un clic.</summary>
    private sealed record RemovedTile(string Key, MyPageSet Page, MyWidget Widget, int Index, string Title);

    private readonly Dictionary<MyPageSet, List<TileBefore>> _editBefore = new();
    private readonly List<RemovedTile> _removed = new();

    /// <summary>Nome di ogni riquadro finché si personalizza: la tastiera e le cornici lo ritrovano anche dopo che la pagina si è ricostruita.</summary>
    private readonly Dictionary<MyWidget, string> _tileKeys = new();
    private int _lastTileKey;

    /// <summary>Un riquadro è stato spostato senza ricostruire la pagina: all'uscita la si ricostruisce, così anche Tab li passa nell'ordine nuovo.</summary>
    private bool _moved;

    private (string Key, int Index)? _drop;
    private TilesChrome? _chrome;
    private AdornerLayer? _chromeLayer;

    // ---------------- Entrare e uscire ----------------

    public void BeginEdit()
    {
        if (Editing) return;
        Editing = true;
        _editBefore.Clear();
        _removed.Clear();
        _tileKeys.Clear();
        _moved = false;
        RememberPage();
        foreach (var shown in _shown) shown.More.Visibility = Visibility.Hidden;
        ShowChrome();
    }

    /// <summary>Fine tiene i cambi (sono già salvati); Annulla rimette i riquadri com'erano entrando.</summary>
    public void EndEdit(bool save)
    {
        if (!Editing) return;
        CancelEditGestures();
        HideChrome();
        Editing = false;
        var before = _editBefore.ToList();
        var moved = _moved;
        _editBefore.Clear();
        _removed.Clear();
        _tileKeys.Clear();
        _moved = false;
        // Annulla senza aver cambiato niente è come Fine: la pagina resta com'è, senza ricostruirsi.
        if (!save && before.Any(b => MyPage.Pages.Contains(b.Key) && !Unchanged(b.Key, b.Value)))
        {
            foreach (var (page, tiles) in before)
            {
                if (!MyPage.Pages.Contains(page)) continue; // eliminata nel frattempo dalla sua pillola: resta eliminata
                page.Widgets.Clear();
                foreach (var tile in tiles)
                {
                    tile.Widget.Size = tile.Size;
                    tile.Widget.Columns = tile.Columns;
                    tile.Widget.Height = tile.Height;
                    page.Widgets.Add(tile.Widget);
                }
            }
            MyPage.Save(); // ricostruisce la pagina
            return;
        }
        if (moved) Rebuild();
        else foreach (var shown in _shown) shown.More.Visibility = Visibility.Visible;
    }

    /// <summary>La pagina ha ancora gli stessi riquadri, nello stesso ordine e con le stesse misure di quando la si è vista entrando.</summary>
    private static bool Unchanged(MyPageSet page, List<TileBefore> tiles) =>
        page.Widgets.Count == tiles.Count &&
        !tiles.Where((t, i) => !ReferenceEquals(page.Widgets[i], t.Widget) || t.Widget.Size != t.Size || t.Widget.Columns != t.Columns || !Nullable.Equals(t.Widget.Height, t.Height)).Any();

    /// <summary>Si ricorda i riquadri della pagina personale mostrata, la prima volta che la si vede in «Personalizza».</summary>
    private void RememberPage()
    {
        if (MyPage.Active is not { } page || _editBefore.ContainsKey(page)) return;
        _editBefore[page] = page.Widgets.Select(w => new TileBefore(w, w.Size, w.Columns, w.Height)).ToList();
    }

    /// <summary>
    /// La pagina si è ricostruita mentre la si personalizza: un riquadro tolto o rimesso, un'altra pagina personale scelta
    /// dalle pillole, un riquadro aggiunto, un modello.
    /// </summary>
    private void EditRebuilt()
    {
        _moved = false;
        RememberPage();
        if (_chrome is null) ShowChrome();
        TilesChanged?.Invoke();
    }

    private void ShowChrome()
    {
        if (_chrome is not null || AdornerLayer.GetAdornerLayer(_grid) is not { } layer) return;
        _chrome = new TilesChrome(this);
        _chromeLayer = layer;
        layer.Add(_chrome);
    }

    private void HideChrome()
    {
        if (_chrome is not { } chrome) return;
        chrome.Release();
        _chromeLayer?.Remove(chrome);
        _chrome = null;
        _chromeLayer = null;
    }

    /// <summary>Lascia a metà quello che si stava trascinando, un riquadro o un bordo: tutto resta com'era.</summary>
    private void CancelEditGestures()
    {
        _drop = null;
        if (_chrome is not { } chrome) return;
        chrome.SetMark(null);
        if (Mouse.Captured is Thumb { IsDragging: true } grip && ReferenceEquals(VisualTreeHelper.GetParent(grip), chrome)) grip.CancelDrag();
    }

    // ---------------- Riquadri, per chi disegna le cornici ----------------

    private string KeyOf(MyWidget widget)
    {
        if (!_tileKeys.TryGetValue(widget, out var key)) _tileKeys[widget] = key = "tile:" + ++_lastTileKey;
        return key;
    }

    private int IndexOf(string key) => _shown.FindIndex(s => KeyOf(s.Tile.Widget) == key);

    /// <summary>I riquadri a schermo, nell'ordine in cui si leggono: ognuno con il suo nome di questa sessione, la cornice e il titolo.</summary>
    internal List<PageRegion> EditRegions() =>
        _shown.Select(s => new PageRegion(KeyOf(s.Tile.Widget), s.Frame, null, s.Tile.Name)).ToList();

    /// <summary>Posto di un riquadro fra quelli a schermo (da 1) e quanti sono; null se non c'è.</summary>
    internal (int Place, int Count)? PlaceOf(string key) => IndexOf(key) is >= 0 and var index ? (index + 1, _shown.Count) : null;

    /// <summary>I riquadri tolti con la × dalla pagina personale mostrata adesso, da quando si è entrati in «Personalizza».</summary>
    internal List<(string Key, string Title)> RemovedHere() =>
        _removed.Where(r => ReferenceEquals(r.Page, MyPage.Active)).Select(r => (r.Key, r.Title)).ToList();

    /// <summary>La × di un riquadro: esce dalla pagina e resta fra i riquadri tolti finché non si preme «Fine».</summary>
    internal bool RemoveTile(string key)
    {
        if (!Editing || MyPage.Active is not { } page || IndexOf(key) is not (>= 0 and var at)) return false;
        var shown = _shown[at];
        var index = page.Widgets.IndexOf(shown.Tile.Widget);
        if (index < 0) return false;
        _removed.Add(new RemovedTile(key, page, shown.Tile.Widget, index, shown.Tile.Name));
        page.Widgets.RemoveAt(index);
        MyPage.Save(); // la pagina si ricostruisce e avvisa (TilesChanged)
        return true;
    }

    /// <summary>Rimette un riquadro tolto, nel posto che aveva.</summary>
    internal bool RestoreTile(string key)
    {
        if (!Editing || _removed.FirstOrDefault(r => r.Key == key) is not { } removed) return false;
        _removed.Remove(removed);
        if (!MyPage.Pages.Contains(removed.Page)) return false;
        removed.Page.Widgets.Insert(Math.Clamp(removed.Index, 0, removed.Page.Widgets.Count), removed.Widget);
        MyPage.Save();
        return true;
    }

    // ---------------- Spostare ----------------

    /// <summary>Dove stanno i riquadri nella griglia, nell'ordine dell'elenco, e la riga di ognuno.</summary>
    private (List<TileBox> Boxes, List<int> Rows) Geometry()
    {
        var boxes = new List<TileBox>(_shown.Count);
        var rows = new List<int>(_shown.Count);
        foreach (var shown in _shown)
        {
            var at = shown.Frame.TranslatePoint(new Point(), _grid);
            boxes.Add(new TileBox(at.X, at.Y, shown.Frame.ActualWidth, shown.Frame.ActualHeight));
            rows.Add(Grid.GetRow(shown.Cell));
        }
        return (boxes, rows);
    }

    /// <summary>
    /// Il riquadro trascinato è su quel punto dello schermo: disegna la linea che mostra dove cadrebbe (nessuna, se lì c'è
    /// già) e se lo ricorda per <see cref="EndDrop"/>.
    /// </summary>
    internal void ShowDrop(string key, Point screen) =>
        ShowDropAt(key, PresentationSource.FromVisual(_grid) is null ? null : _grid.PointFromScreen(screen));

    /// <summary>Lo stesso, con il punto nelle coordinate della griglia dei riquadri. Rende la linea disegnata.</summary>
    internal Rect? ShowDropAt(string key, Point? point)
    {
        _drop = null;
        Rect? mark = null;
        if (Editing && point is { } p && IndexOf(key) is >= 0 and var dragged)
        {
            var (boxes, rows) = Geometry();
            if (TileFlow.DropAt(boxes, rows, dragged, p.X, p.Y, Gap, EditChrome.MarkThickness) is { } drop)
            {
                _drop = (key, drop.Index);
                mark = new Rect(drop.Mark.Left, drop.Mark.Top, drop.Mark.Width, drop.Mark.Height);
            }
        }
        _chrome?.SetMark(mark);
        return mark;
    }

    /// <summary>Lascia il riquadro trascinato dove dice la linea; senza linea, o con <paramref name="commit"/> false, resta dov'era.</summary>
    internal bool EndDrop(bool commit)
    {
        var drop = _drop;
        _drop = null;
        _chrome?.SetMark(null);
        return commit && drop is { } d && IndexOf(d.Key) is >= 0 and var from && MoveShown(from, d.Index);
    }

    /// <summary>C'è un posto da quella parte per il riquadro (Alt più una freccia, o la voce del suo menu)?</summary>
    internal bool CanStep(string key, TileArrow arrow) => StepOf(key, arrow) is not null;

    /// <summary>Sposta il riquadro di un passo con una freccia. False se da quella parte non c'è niente.</summary>
    internal bool StepTile(string key, TileArrow arrow) => StepOf(key, arrow) is { } step && MoveShown(step.From, step.To);

    /// <summary>Il riquadro vicino in una direzione, per passarci con le frecce da sole; null se non c'è.</summary>
    internal string? NeighbourOf(string key, TileArrow arrow) => StepOf(key, arrow) is { } step ? KeyOf(_shown[step.To].Tile.Widget) : null;

    private (int From, int To)? StepOf(string key, TileArrow arrow)
    {
        if (!Editing || IndexOf(key) is not (>= 0 and var from)) return null;
        var (boxes, rows) = Geometry();
        return TileFlow.Step(boxes, rows, from, arrow) is { } to && to != from && to >= 0 && to < _shown.Count ? (from, to) : null;
    }

    /// <summary>
    /// Porta il riquadro a schermo <paramref name="from"/> al posto <paramref name="to"/> (contato senza di lui), nell'elenco
    /// della pagina e nella griglia. La pagina non si ricostruisce: i riquadri restano gli stessi, cambiano solo di posto.
    /// </summary>
    private bool MoveShown(int from, int to)
    {
        if (MyPage.Active is not { } page || from < 0 || from >= _shown.Count) return false;
        to = Math.Clamp(to, 0, _shown.Count - 1);
        if (to == from) return false;
        var widget = _shown[from].Tile.Widget;
        var list = page.Widgets;
        if (!list.Remove(widget)) return false;
        // Nell'elenco della pagina: prima del riquadro che adesso occupa quel posto; all'ultimo posto, dopo l'ultimo a schermo.
        var others = _shown.Where((_, i) => i != from).Select(s => s.Tile.Widget).ToList();
        var at = to < others.Count ? list.IndexOf(others[to]) : list.IndexOf(others[^1]) + 1;
        list.Insert(Math.Clamp(at, 0, list.Count), widget);
        TileFlow.Move(_shown, from, to);
        _moved = true;
        MyPage.SaveQuietly();
        Place();
        TilesMoved?.Invoke();
        return true;
    }

    // ---------------- Misure ----------------

    private static readonly (string Label, string Size)[] Sizes =
        [(L.T("my-page.small-quarter"), "S"), (L.T("my-page.medium-third"), "M"), (L.T("my-page.large-half"), "L"), (L.T("my-page.full-width"), "XL")];

    /// <summary>
    /// Le voci di misura del menu di un riquadro in «Personalizza»: le larghezze pronte (più quella libera, se il bordo è
    /// stato lasciato su una larghezza che non è nessuna di quelle) e l'altezza automatica.
    /// </summary>
    internal List<object> SizeItems(string key)
    {
        if (!Editing || IndexOf(key) is not (>= 0 and var index)) return [];
        var w = _shown[index].Tile.Widget;
        var size = new MenuItem { Header = L.T("my-page.size") };
        // La spunta segue la larghezza che si vede: un bordo trascinato fino a metà pagina è «Grande (metà)», non una misura libera.
        foreach (var (label, id) in Sizes)
            size.Items.Add(MenuGrammar.Check(label, w.Span == MyWidget.SpanOf(id), _ => Resize(key, tile =>
            {
                if (tile.Size == id && tile.Columns == 0) return false;
                tile.Size = id;
                tile.Columns = 0;
                return true;
            })));
        if (!Sizes.Any(s => MyWidget.SpanOf(s.Size) == w.Span)) size.Items.Add(MenuGrammar.Check(L.T("my-page.custom-columns-12", w.Span), true, _ => { }));
        var auto = MenuGrammar.Plain(L.T("my-page.automatic-height"), () => Resize(key, tile =>
        {
            tile.Height = 0;
            return true;
        }), w.Height > 0);
        return [size, auto];
    }

    /// <summary>
    /// Cambia le misure di un riquadro e rimette tutti al loro posto, senza ricostruire la pagina. Se <paramref name="change"/>
    /// non cambia niente (un bordo lasciato con Esc) a schermo tornano le misure salvate.
    /// </summary>
    private void Resize(string key, Func<MyWidget, bool> change)
    {
        var changed = false;
        if (Editing && IndexOf(key) is >= 0 and var index)
        {
            var shown = _shown[index];
            changed = change(shown.Tile.Widget);
            ApplyHeight(shown.Frame, shown.Tile.Widget);
        }
        Place();
        if (!changed) return;
        MyPage.SaveQuietly();
        TilesMoved?.Invoke();
    }

    // ---------------- Per il collaudo ----------------

    /// <summary>La linea di inserimento disegnata adesso, nelle coordinate della griglia dei riquadri.</summary>
    internal Rect? EditMark => _chrome?.Mark;

    /// <summary>Un bordo di un riquadro e lo spazio che occupa nella griglia: «w:» + nome a destra (larghezza), «h:» + nome sotto (altezza).</summary>
    internal (Thumb Grip, Rect Place)? EditGrip(string name) => _chrome?.GripOf(name);

    /// <summary>Il collaudo non ha un mouse: dice lui dove sarebbe, nelle coordinate della griglia dei riquadri.</summary>
    internal Point? EditPointer { set { if (_chrome is { } chrome) chrome.PointerForTest = value; } }

    /// <summary>La griglia dei riquadri (le coordinate di linea, bordi e puntatore sono le sue).</summary>
    internal FrameworkElement EditGrid => _grid;

    /// <summary>I riquadri a schermo nell'ordine dell'elenco: il nome di questa sessione e il titolo.</summary>
    internal List<(string Key, string Title)> EditTiles() => _shown.Select(s => (KeyOf(s.Tile.Widget), s.Tile.Name)).ToList();

    internal int EditTileCount => _shown.Count;

    /// <summary>Cornice e pulsante «⋯» del riquadro a quel posto: da lì si apre il suo menu, come fa chi usa la pagina.</summary>
    internal (FrameworkElement Frame, Button More)? EditTileParts(int index) =>
        index >= 0 && index < _shown.Count ? (_shown[index].Frame, _shown[index].More) : null;

    /// <summary>Quanti bordi ci sono: alla destra dei riquadri (larghezza) e sotto (altezza).</summary>
    internal (int Widths, int Heights) EditGripCount => _chrome?.GripCount ?? (0, 0);

    /// <summary>Colonne e altezza scelta di un riquadro (0 = automatica), e quanto è grande a schermo.</summary>
    internal (int Span, double Height, Size Shown)? EditSize(string key) => IndexOf(key) is >= 0 and var index
        ? (_shown[index].Tile.Widget.Span, _shown[index].Tile.Widget.Height, _shown[index].Frame.RenderSize) : null;

    /// <summary>L'elenco della pagina ha i riquadri nello stesso ordine in cui stanno a schermo.</summary>
    internal bool EditOrderSaved => MyPage.Active is { } page &&
        page.Widgets.Where(w => _shown.Any(s => ReferenceEquals(s.Tile.Widget, w))).SequenceEqual(_shown.Select(s => s.Tile.Widget));

    /// <summary>Colonne e altezza scelte di ogni riquadro a schermo, nell'ordine dell'elenco (per il collaudo).</summary>
    internal string EditReport() => string.Join(", ", _shown.Select(s =>
        $"{s.Tile.Name}={s.Tile.Widget.Span}c" + (s.Tile.Widget.Height > 0 ? $" h{s.Tile.Widget.Height:0}" : "") +
        $" r{Grid.GetRow(s.Cell)}@{s.Frame.ActualWidth:0}x{s.Frame.ActualHeight:0}"));

    // ---------------- Bordi e linea di inserimento ----------------

    /// <summary>
    /// Quello che «Personalizza» disegna sopra la griglia dei riquadri: alla destra di ognuno il bordo che ne cambia la
    /// larghezza (a colonne su dodici), sotto quello che ne cambia l'altezza e, mentre se ne trascina uno, la linea che
    /// mostra dove cadrà. Segue da solo la disposizione della griglia: i bordi stanno sempre negli spazi fra i riquadri.
    /// </summary>
    private sealed class TilesChrome : Adorner
    {
        private readonly VisualCollection _visuals;
        private readonly MyPageView _view;
        private readonly Dictionary<string, Thumb> _grips = new();
        private readonly Dictionary<string, Rect> _places = new();
        private readonly Border _mark = EditChrome.Mark();
        private Rect? _markRect;

        public TilesChrome(MyPageView view) : base(view._grid)
        {
            _view = view;
            _visuals = new VisualCollection(this) { _mark };
            view._grid.Arranged += Follow;
            Follow();
        }

        /// <summary>Smette di seguire la griglia (prima di togliere i bordi).</summary>
        public void Release() => _view._grid.Arranged -= Follow;

        public Rect? Mark => _markRect;

        public void SetMark(Rect? rect)
        {
            if (rect == _markRect) return;
            _markRect = rect;
            _mark.Visibility = rect is null ? Visibility.Collapsed : Visibility.Visible;
            InvalidateMeasure();
        }

        public (Thumb Grip, Rect Place)? GripOf(string name) => _grips.TryGetValue(name, out var grip) ? (grip, _places[name]) : null;

        public (int Widths, int Heights) GripCount => (_grips.Keys.Count(k => k[0] == 'w'), _grips.Keys.Count(k => k[0] == 'h'));

        public Point? PointerForTest { get; set; }

        /// <summary>
        /// Dove sta il mouse nella griglia. I bordi leggono il punto e non lo spostamento che arriva con l'evento: mentre si
        /// trascina il riquadro cambia misura sotto il mouse, e lo spostamento da solo si sommerebbe due volte.
        /// </summary>
        private Point Pointer() => PointerForTest ?? Mouse.GetPosition(_view._grid);

        private void Follow()
        {
            var wanted = new Dictionary<string, Rect>();
            foreach (var shown in _view._shown)
            {
                var frame = shown.Frame;
                if (frame.ActualWidth <= 0 || frame.ActualHeight <= 0) continue;
                var at = frame.TranslatePoint(new Point(), _view._grid);
                var key = _view.KeyOf(shown.Tile.Widget);
                wanted["w:" + key] = new Rect(at.X + frame.ActualWidth, at.Y, Gap, frame.ActualHeight);
                wanted["h:" + key] = new Rect(at.X, at.Y + frame.ActualHeight, frame.ActualWidth, Gap);
            }
            foreach (var name in _grips.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
            {
                _visuals.Remove(_grips[name]);
                _grips.Remove(name);
                _places.Remove(name);
            }
            foreach (var (name, rect) in wanted)
            {
                if (!_grips.ContainsKey(name))
                {
                    var grip = name[0] == 'w' ? WidthGrip(name[2..]) : HeightGrip(name[2..]);
                    _grips[name] = grip;
                    _visuals.Insert(0, grip); // sotto la linea di inserimento
                }
                _places[name] = rect;
            }
            InvalidateMeasure();
        }

        /// <summary>
        /// Bordo alla destra di un riquadro: trascinandolo il riquadro si allarga o si stringe a scatti di una colonna, da
        /// due colonne fino al bordo destro della pagina, e gli altri si rimettono in fila mentre lo si trascina.
        /// </summary>
        private Thumb WidthGrip(string key)
        {
            var grip = EditChrome.Grip(vertical: true, L.T("my-page.drag-to-make-card-wider-or"));
            var index = -1;
            int[] spans = [];
            int span = 0, room = 0;
            double left = 0, grab = 0;
            grip.DragStarted += (_, _) =>
            {
                index = _view.IndexOf(key);
                if (index < 0) return;
                var shown = _view._shown[index];
                spans = _view._shown.Select(s => s.Tile.Widget.Span).ToArray();
                span = spans[index];
                // Il riquadro resta nella sua riga: più largo di così andrebbe a capo, via da sotto il mouse.
                room = Math.Max(TileFlow.MinSpan, Columns - Grid.GetColumn(shown.Cell));
                left = shown.Frame.TranslatePoint(new Point(), _view._grid).X;
                grab = Pointer().X - (left + shown.Frame.ActualWidth);
            };
            grip.DragDelta += (_, _) =>
            {
                if (index < 0) return;
                var wanted = Math.Min(TileFlow.SpanFor(Pointer().X - grab - left + Gap, _view._grid.ActualWidth), room);
                if (wanted == span) return;
                span = wanted;
                var trial = spans.ToArray();
                trial[index] = span;
                _view.Place(trial);
            };
            grip.DragCompleted += (_, e) =>
            {
                if (index < 0) return;
                index = -1;
                var chosen = span;
                // Lasciato con Esc: a schermo tornano le larghezze salvate.
                _view.Resize(key, tile =>
                {
                    if (e.Canceled || tile.Span == chosen) return false;
                    tile.Columns = chosen;
                    return true;
                });
            };
            return grip;
        }

        /// <summary>
        /// Bordo sotto un riquadro: trascinandolo il riquadro prende l'altezza che gli si dà; doppio clic, di nuovo
        /// automatica. Un clic senza trascinare non cambia niente.
        /// </summary>
        private Thumb HeightGrip(string key)
        {
            var grip = EditChrome.Grip(vertical: false, L.T("my-page.drag-to-change-cards-height-double"));
            Border? frame = null;
            double top = 0, grab = 0, height = 0;
            var moved = false;
            grip.DragStarted += (_, _) =>
            {
                moved = false;
                frame = _view.IndexOf(key) is >= 0 and var index ? _view._shown[index].Frame : null;
                if (frame is null) return;
                top = frame.TranslatePoint(new Point(), _view._grid).Y;
                grab = Pointer().Y - (top + frame.ActualHeight);
            };
            grip.DragDelta += (_, _) =>
            {
                if (frame is null) return;
                moved = true;
                height = Math.Round(Math.Max(MinTileHeight, Pointer().Y - grab - top));
                frame.Height = height;
                frame.VerticalAlignment = VerticalAlignment.Top;
            };
            grip.DragCompleted += (_, e) =>
            {
                if (frame is null) return;
                frame = null;
                if (!moved) return;
                var chosen = height;
                _view.Resize(key, tile =>
                {
                    if (e.Canceled || Nullable.Equals(tile.Height, chosen)) return false;
                    tile.Height = chosen;
                    return true;
                });
            };
            grip.MouseDoubleClick += (_, e) =>
            {
                _view.Resize(key, tile =>
                {
                    if (tile.Height == 0) return false;
                    tile.Height = 0;
                    return true;
                });
                e.Handled = true;
            };
            return grip;
        }

        protected override int VisualChildrenCount => _visuals.Count;
        protected override Visual GetVisualChild(int index) => _visuals[index];

        protected override Size MeasureOverride(Size constraint)
        {
            foreach (var (name, grip) in _grips) grip.Measure(_places[name].Size);
            _mark.Measure(_markRect?.Size ?? new Size(0, 0));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            foreach (var (name, grip) in _grips) grip.Arrange(_places[name]);
            _mark.Arrange(_markRect ?? new Rect(0, 0, 0, 0));
            return finalSize;
        }
    }
}
