using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Modifiche di una pagina fatte in Modalità modifica (UiSettings.PageEdits, chiave = nome della scheda, es. "NavConnections"):
/// riquadri nascosti, posti scambiati e layout pronto scelto.
/// </summary>
public sealed class PageEdit
{
    /// <summary>Riquadri nascosti (chiavi trovate da PageEditor.Regions).</summary>
    public List<string> Hidden { get; set; } = new();

    /// <summary>Posto di ogni riquadro spostato: in una griglia [riga, colonna, righe, colonne], in un elenco [posizione].</summary>
    public Dictionary<string, int[]> Places { get; set; } = new();

    /// <summary>Layout pronto: null (come l'hai fatta tu), "essential", "analyst", "wall", "compact".</summary>
    public string? Preset { get; set; }

    /// <summary>Spazio tra le righe delle tabelle di questa pagina: null (come in Impostazioni › Accessibilità), "comfy", "normal", "tight".</summary>
    public string? Density { get; set; }

    /// <summary>Altezze scelte trascinando il bordo basso di un riquadro (1.1.1), in DIP; senza voce = automatica.</summary>
    public Dictionary<string, double> Heights { get; set; } = new();

    /// <summary>Larghezze scelte trascinando il bordo destro di un riquadro affiancato ad altri (1.1.1), in DIP.</summary>
    public Dictionary<string, double> Widths { get; set; } = new();

    /// <summary>Righe e colonne scelte in Modalità modifica (1.1.2); null = la disposizione originale della pagina.</summary>
    public List<IntExt.Core.LayoutRow>? Rows { get; set; }

    /// <summary>Colonne occupate da un riquadro nella sua riga (solo con <see cref="Rows"/>); senza voce = 1.</summary>
    public Dictionary<string, int> Spans { get; set; } = new();

    public PageEdit Clone() => new()
    {
        Hidden = Hidden.ToList(),
        Places = Places.ToDictionary(p => p.Key, p => p.Value.ToArray()),
        Preset = Preset,
        Density = Density,
        Heights = new Dictionary<string, double>(Heights),
        Widths = new Dictionary<string, double>(Widths),
        Rows = Rows is null ? null : IntExt.Core.RowLayout.Clone(Rows),
        Spans = new Dictionary<string, int>(Spans),
    };

    public bool IsEmpty => Hidden.Count == 0 && Places.Count == 0 && Preset is null && Density is null && Heights.Count == 0 && Widths.Count == 0
                           && Rows is null;
}

/// <summary>Un riquadro di una pagina che si può nascondere o spostare.</summary>
public sealed record PageRegion(string Key, string Title, FrameworkElement Element, CardBoard? Board, string? BoardKey)
{
    public bool InBoard => Board is not null;
}

/// <summary>
/// Trova i riquadri di qualsiasi pagina (i bordi con stile "Card", le schede delle metriche e i riquadri delle pagine di grafici)
/// e applica nascosti, spostamenti e layout pronti salvati.
/// Funziona su tutte le pagine, anche su quelle che arriveranno, senza che ognuna debba saperlo.
/// </summary>
public static partial class PageEditor
{
    /// <summary>Layout pronti: identificativo, nome, descrizione.</summary>
    public static readonly (string Id, string Name, string Description)[] Presets =
    [
        ("essential", "Essenziale", "Solo riepilogo e tabelle, niente grafici."),
        ("analyst", "Analista", "Tutto, righe basse, più dati a colpo d'occhio."),
        ("wall", "Parete", "Numeri e testi grandi, per il secondo monitor."),
        ("compact", "Compatto", "Finestra stretta: una colonna, righe basse."),
    ];

    public static string PresetName(string? id) => Presets.FirstOrDefault(p => p.Id == id).Name ?? "Come l'hai fatta tu";

    private sealed class Original
    {
        public int Row, Column, RowSpan, ColumnSpan, Index;
        public Dock Dock;
        public Visibility? VisibilityBeforeHide;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Original> Originals = new();
    private static readonly ConditionalWeakTable<DefinitionBase, object> CollapsedDefinitions = new();
    private static readonly ConditionalWeakTable<FrameworkElement, object> Scaled = new();
    private static readonly ConditionalWeakTable<DataGrid, object> TightGrids = new();

    // ---------------- Riquadri ----------------

    /// <summary>Riquadri della pagina, in ordine di lettura. I riquadri nascosti dalle pagine di grafici ci sono lo stesso.</summary>
    public static List<PageRegion> Regions(FrameworkElement page)
    {
        var cardStyle = Application.Current?.TryFindResource("Card") as Style;
        var boards = CardBoard.Live().Where(b => IsInside(b.Host, page)).ToList();
        var boardCards = new Dictionary<FrameworkElement, (CardBoard Board, string Key, string Title)>();
        foreach (var b in boards)
            foreach (var c in b.Cards)
                boardCards[c.Card] = (b, c.Key, c.Title);

        var found = new List<PageRegion>();
        var keys = new Dictionary<string, int>();
        string Unique(string key)
        {
            var n = keys.GetValueOrDefault(key);
            keys[key] = n + 1;
            return n == 0 ? key : $"{key}#{n + 1}";
        }

        void Walk(DependencyObject node)
        {
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                if (VisualTreeHelper.GetChild(node, i) is not FrameworkElement child) continue;
                if (boardCards.TryGetValue(child, out var bc))
                {
                    found.Add(new PageRegion("board:" + bc.Key, bc.Title, child, bc.Board, bc.Key));
                    continue;
                }
                if (child is MetricCard || cardStyle is not null && child is Border { Style: var s } && ReferenceEquals(s, cardStyle))
                {
                    var title = TitleOf(child);
                    var key = !string.IsNullOrEmpty(child.Name) ? child.Name : StableKey(child, Unique("t:" + title));
                    found.Add(new PageRegion(key, title, child, null, null));
                    continue;
                }
                Walk(child);
            }
        }
        page.ApplyTemplate();
        Walk(page);

        // Riquadri nascosti di una pagina di grafici: non sono nella pagina, ma si devono poter rimettere.
        foreach (var b in boards)
            foreach (var c in b.Cards.Where(c => c.Hidden && found.All(f => f.BoardKey != c.Key || f.Board != b)))
                found.Add(new PageRegion("board:" + c.Key, c.Title, c.Card, b, c.Key));
        return found;
    }

    private static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
            if (ReferenceEquals(e, ancestor)) return true;
        return false;
    }

    /// <summary>Titolo di un riquadro: il primo titolo di scheda, o altrimenti il primo testo.</summary>
    private static string TitleOf(FrameworkElement element)
    {
        var titleStyle = Application.Current?.TryFindResource("CardTitle") as Style;
        TextBlock? first = null;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(element);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is TextBlock t && !string.IsNullOrWhiteSpace(t.Text) && t.Text.Length > 1)
            {
                if (titleStyle is not null && ReferenceEquals(t.Style, titleStyle)) return Short(t.Text);
                first ??= t;
            }
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return first is null ? "Riquadro" : Short(first.Text);
    }

    private static string Short(string text)
    {
        text = text.Trim().Replace('\n', ' ');
        return text.Length <= 40 ? text : text[..39] + "…";
    }

    // ---------------- Applicare le modifiche ----------------

    /// <summary>Applica a una pagina le modifiche salvate (o quelle passate), con il loro layout pronto se ne hanno uno.</summary>
    public static void Apply(FrameworkElement page, PageEdit? edit)
    {
        edit ??= new PageEdit();
        // Prima si torna alla pagina originale; le righe, se ci sono, si rimettono alla fine.
        HideRows(page);
        var regions = Regions(page);
        var hidden = edit.Hidden.ToHashSet();
        var preset = edit.Preset;
        if (preset == "essential")
            foreach (var r in regions.Where(r => HasChart(r.Element))) hidden.Add(r.Key);

        var own = regions.Where(r => !r.InBoard).ToList();
        var rows = edit.Rows is { Count: > 0 };
        // Con le righe posti e misure della disposizione originale non contano: i riquadri stanno nelle righe.
        var places = rows ? new Dictionary<string, int[]>() : edit.Places;
        foreach (var r in own) Remember(r.Element);
        foreach (var r in own.Where(r => !places.ContainsKey(r.Key))) Restore(r.Element);
        // In un elenco i posti si rimettono dal primo all'ultimo, così ognuno trova il suo.
        foreach (var r in own.Where(r => places.ContainsKey(r.Key)).OrderBy(r => places[r.Key].Length == 1 ? places[r.Key][0] : 0))
            Place(r.Element, places[r.Key]);
        foreach (var r in own) SetHidden(r.Element, hidden.Contains(r.Key));
        ApplySizes(own, rows ? new PageEdit() : edit);
        foreach (var grid in regions.Where(r => !r.InBoard).Select(r => r.Element.Parent).OfType<Grid>().Distinct())
            FitDefinitions(grid);
        foreach (var board in regions.Select(r => r.Board).OfType<CardBoard>().Distinct())
        {
            board.ColumnsOverride = preset == "compact" ? 1 : null;
            // Essenziale non nasconde i riquadri delle pagine di grafici: sono la pagina stessa.
        }
        if (rows)
        {
            var rowRegions = RowRegions(page);
            if (ShowRows(page, rowRegions, edit.Rows!, edit.Spans) && RowsOf(page) is { } panel)
                panel.MaxColumns = preset == "compact" ? 1 : null;
        }
        ApplyDensity(page, edit);
        ApplyScale(page, preset == "wall" ? 1.25 : 1);
    }

    private static bool HasChart(FrameworkElement element)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(element);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is FrameworkElement fe && fe.GetType().Name.EndsWith("Chart", StringComparison.Ordinal)) return true;
            if (node is DataGrid) return false; // una tabella con un grafichetto nelle celle resta
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return false;
    }

    private static void Remember(FrameworkElement e)
    {
        if (Originals.TryGetValue(e, out _)) return;
        Originals.Add(e, new Original
        {
            Row = Grid.GetRow(e), Column = Grid.GetColumn(e), RowSpan = Grid.GetRowSpan(e), ColumnSpan = Grid.GetColumnSpan(e),
            Index = e.Parent is Panel p ? p.Children.IndexOf(e) : 0,
            Dock = DockPanel.GetDock(e),
        });
    }

    /// <summary>Posto attuale di un riquadro, da salvare dopo uno spostamento.</summary>
    public static int[] PlaceOf(FrameworkElement e) => e.Parent switch
    {
        Grid => [Grid.GetRow(e), Grid.GetColumn(e), Grid.GetRowSpan(e), Grid.GetColumnSpan(e)],
        Panel p => [p.Children.IndexOf(e)],
        _ => [],
    };

    private static void Place(FrameworkElement e, int[] place)
    {
        switch (e.Parent)
        {
            case Grid when place.Length == 4:
                Grid.SetRow(e, place[0]);
                Grid.SetColumn(e, place[1]);
                Grid.SetRowSpan(e, Math.Max(1, place[2]));
                Grid.SetColumnSpan(e, Math.Max(1, place[3]));
                break;
            case Panel p and not Grid when place.Length == 1:
                var index = Math.Clamp(place[0], 0, p.Children.Count - 1);
                if (p.Children.IndexOf(e) != index)
                {
                    p.Children.Remove(e);
                    p.Children.Insert(index, e);
                }
                break;
        }
    }

    private static void Restore(FrameworkElement e)
    {
        if (!Originals.TryGetValue(e, out var o)) return;
        if (e.Parent is Grid)
        {
            Grid.SetRow(e, o.Row);
            Grid.SetColumn(e, o.Column);
            Grid.SetRowSpan(e, o.RowSpan);
            Grid.SetColumnSpan(e, o.ColumnSpan);
        }
        else if (e.Parent is Panel p && p.Children.IndexOf(e) != o.Index && o.Index < p.Children.Count)
        {
            p.Children.Remove(e);
            p.Children.Insert(o.Index, e);
        }
        if (e.Parent is DockPanel) DockPanel.SetDock(e, o.Dock);
    }

    private static void SetHidden(FrameworkElement e, bool hide)
    {
        if (!Originals.TryGetValue(e, out var o)) return;
        if (hide)
        {
            if (o.VisibilityBeforeHide is null) o.VisibilityBeforeHide = e.Visibility;
            e.Visibility = Visibility.Collapsed;
        }
        else if (o.VisibilityBeforeHide is { } before)
        {
            o.VisibilityBeforeHide = null;
            e.Visibility = before;
        }
    }

    /// <summary>
    /// In una griglia, una riga o colonna senza più niente di visibile si chiude (e i divisori accanto spariscono),
    /// così un riquadro nascosto non lascia un buco.
    /// </summary>
    private static void FitDefinitions(Grid grid)
    {
        var content = grid.Children.OfType<FrameworkElement>().Where(c => c is not GridSplitter).ToList();
        bool RowUsed(int r) => content.Any(c => c.Visibility == Visibility.Visible && Grid.GetRow(c) <= r && r < Grid.GetRow(c) + Grid.GetRowSpan(c));
        bool ColumnUsed(int col) => content.Any(c => c.Visibility == Visibility.Visible && Grid.GetColumn(c) <= col && col < Grid.GetColumn(c) + Grid.GetColumnSpan(c));
        bool HasContent(int r) => content.Any(c => Grid.GetRow(c) <= r && r < Grid.GetRow(c) + Grid.GetRowSpan(c));
        bool HasColumnContent(int col) => content.Any(c => Grid.GetColumn(c) <= col && col < Grid.GetColumn(c) + Grid.GetColumnSpan(c));

        var closedRows = new HashSet<int>();
        for (var r = 0; r < grid.RowDefinitions.Count; r++)
        {
            var def = grid.RowDefinitions[r];
            var close = HasContent(r) && !RowUsed(r);
            if (close) closedRows.Add(r);
            Collapse(def, close, () => (def.Height, def.MinHeight), v => { def.Height = v.Item1; def.MinHeight = v.Item2; },
                () => { def.Height = new GridLength(0); def.MinHeight = 0; });
        }
        var closedColumns = new HashSet<int>();
        for (var c = 0; c < grid.ColumnDefinitions.Count; c++)
        {
            var def = grid.ColumnDefinitions[c];
            var close = HasColumnContent(c) && !ColumnUsed(c);
            if (close) closedColumns.Add(c);
            Collapse(def, close, () => (def.Width, def.MinWidth), v => { def.Width = v.Item1; def.MinWidth = v.Item2; },
                () => { def.Width = new GridLength(0); def.MinWidth = 0; });
        }
        foreach (var splitter in grid.Children.OfType<GridSplitter>())
        {
            var r = Grid.GetRow(splitter);
            var c = Grid.GetColumn(splitter);
            var horizontal = splitter.ResizeDirection == GridResizeDirection.Rows ||
                             splitter.ResizeDirection == GridResizeDirection.Auto && splitter.HorizontalAlignment == HorizontalAlignment.Stretch &&
                             splitter.VerticalAlignment != VerticalAlignment.Stretch;
            var nextToClosed = horizontal
                ? closedRows.Contains(r - 1) || closedRows.Contains(r + 1)
                : closedColumns.Contains(c - 1) || closedColumns.Contains(c + 1);
            if (!Originals.TryGetValue(splitter, out var o))
            {
                o = new Original();
                Originals.Add(splitter, o);
            }
            if (nextToClosed && o.VisibilityBeforeHide is null)
            {
                o.VisibilityBeforeHide = splitter.Visibility;
                splitter.Visibility = Visibility.Collapsed;
            }
            else if (!nextToClosed && o.VisibilityBeforeHide is { } before)
            {
                o.VisibilityBeforeHide = null;
                splitter.Visibility = before;
            }
        }
    }

    private sealed class Saved<T>(T value)
    {
        public T Value { get; } = value;
    }

    private static void Collapse<T>(DefinitionBase def, bool close, Func<T> read, Action<T> write, Action closeIt)
    {
        var isClosed = CollapsedDefinitions.TryGetValue(def, out var saved);
        if (close && !isClosed)
        {
            CollapsedDefinitions.Add(def, new Saved<T>(read()));
            closeIt();
        }
        else if (!close && isClosed && saved is Saved<T> s)
        {
            CollapsedDefinitions.Remove(def);
            write(s.Value);
        }
    }

    // ---------------- Dimensioni (1.1.1) ----------------

    private sealed class SizeOriginal
    {
        public double Height, Width;
        public VerticalAlignment VAlign;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, SizeOriginal> SizedElements = new();
    private static readonly ConditionalWeakTable<DefinitionBase, Saved<GridLength>> SizedDefinitions = new();

    /// <summary>Altezza minima di un riquadro ridimensionato a mano: con una tabella, intestazione e qualche riga.</summary>
    public static double MinHeightOf(PageRegion region) =>
        Descendants(region.Element).Any(d => d is DataGrid) ? 160 : 90;

    public const double MinWidth = 220;

    /// <summary>
    /// Il bordo destro si trascina solo se il riquadro sta in una colonna proporzionale di una griglia con altre colonne
    /// proporzionali e senza già un divisore suo (le colonne con divisore si allargano già col divisore).
    /// </summary>
    public static bool CanResizeWidth(PageRegion region)
    {
        if (region.InBoard || ColumnOf(region.Element) is not { } col || region.Element.Parent is not Grid g) return false;
        if (!col.Width.IsStar && !SizedDefinitions.TryGetValue(col, out _)) return false;
        // Almeno un'altra colonna resta proporzionale e prende lo spazio che avanza.
        if (!g.ColumnDefinitions.Any(c => c != col && c.Width.IsStar)) return false;
        var index = Grid.GetColumn(region.Element);
        return !g.Children.OfType<GridSplitter>().Any(sp => sp.Visibility == Visibility.Visible && (sp.ResizeDirection == GridResizeDirection.Columns
                                                                || sp.ResizeDirection == GridResizeDirection.Auto && sp.ActualHeight >= sp.ActualWidth)
                                                            && Math.Abs(Grid.GetColumn(sp) - index) == 1);
    }

    /// <summary>Le pagine di grafici hanno già i loro divisori: lì il bordo non si trascina.</summary>
    public static bool CanResizeHeight(PageRegion region) => !region.InBoard;

    /// <summary>Altezza attuale da cui parte il trascinamento (quella della riga, se il riquadro ne ha una).</summary>
    public static double CurrentHeight(PageRegion region) =>
        RowOf(region.Element) is { } row ? Math.Max(row.ActualHeight, region.Element.ActualHeight) : region.Element.ActualHeight;

    public static double CurrentWidth(PageRegion region) =>
        ColumnOf(region.Element) is { } col ? col.ActualWidth : region.Element.ActualWidth;

    private static RowDefinition? RowOf(FrameworkElement e) =>
        e.Parent is Grid g && Grid.GetRowSpan(e) == 1 && Grid.GetRow(e) < g.RowDefinitions.Count && g.RowDefinitions.Count > 1
            ? g.RowDefinitions[Grid.GetRow(e)] : null;

    private static ColumnDefinition? ColumnOf(FrameworkElement e) =>
        e.Parent is Grid g && Grid.GetColumnSpan(e) == 1 && Grid.GetColumn(e) < g.ColumnDefinitions.Count
            ? g.ColumnDefinitions[Grid.GetColumn(e)] : null;

    /// <summary>
    /// Dà a un riquadro l'altezza (o la larghezza) scelta, o null = di nuovo automatica. In una griglia a righe cambia
    /// l'altezza della sua riga (i riquadri affiancati la seguono); altrove l'altezza del riquadro, allineato in alto.
    /// Nelle pagine che scorrono (LowWindowScroll) la pagina si allunga e scorre se serve.
    /// </summary>
    public static void SetHeight(FrameworkElement e, double? height)
    {
        if (RowOf(e) is { } row)
        {
            SizeDefinition(row, height is { } h ? new GridLength(h) : null, () => row.Height, v => row.Height = v);
            return;
        }
        var o = SizeOriginalOf(e);
        if (height is { } value)
        {
            e.Height = value;
            e.VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            e.Height = o.Height;
            e.VerticalAlignment = o.VAlign;
        }
    }

    public static void SetWidth(FrameworkElement e, double? width)
    {
        if (ColumnOf(e) is not { } col) return;
        SizeDefinition(col, width is { } w ? new GridLength(w) : null, () => col.Width, v => col.Width = v);
    }

    private static SizeOriginal SizeOriginalOf(FrameworkElement e)
    {
        if (SizedElements.TryGetValue(e, out var o)) return o;
        o = new SizeOriginal { Height = e.Height, Width = e.Width, VAlign = e.VerticalAlignment };
        SizedElements.Add(e, o);
        return o;
    }

    private static void SizeDefinition(DefinitionBase def, GridLength? size, Func<GridLength> read, Action<GridLength> write)
    {
        // Una riga o colonna chiusa perché il suo riquadro è nascosto resta chiusa: la misura vale quando torna visibile.
        if (CollapsedDefinitions.TryGetValue(def, out _)) return;
        var sized = SizedDefinitions.TryGetValue(def, out var saved);
        if (size is { } value)
        {
            if (!sized) SizedDefinitions.Add(def, new Saved<GridLength>(read()));
            write(value);
        }
        else if (sized && saved is not null)
        {
            SizedDefinitions.Remove(def);
            write(saved.Value);
        }
    }

    /// <summary>Applica altezze e larghezze salvate; i riquadri senza voce tornano automatici. In una riga vince l'altezza più grande.</summary>
    private static void ApplySizes(List<PageRegion> own, PageEdit edit)
    {
        foreach (var r in own)
        {
            SetHeight(r.Element, null);
            SetWidth(r.Element, null);
        }
        foreach (var r in own.Where(r => edit.Heights.ContainsKey(r.Key)).OrderBy(r => edit.Heights[r.Key]))
            SetHeight(r.Element, Math.Max(MinHeightOf(r), edit.Heights[r.Key]));
        foreach (var r in own.Where(r => edit.Widths.ContainsKey(r.Key)))
            SetWidth(r.Element, Math.Max(MinWidth, edit.Widths[r.Key]));
    }

    /// <summary>
    /// Spazio tra le righe delle tabelle scelto per una pagina: gli stessi tre di Impostazioni › Accessibilità, che vale
    /// per tutte le tabelle dove la pagina non ne ha uno suo.
    /// </summary>
    public static readonly (string Id, string Name)[] Densities = [("comfy", "Ampie"), ("normal", "Normali"), ("tight", "Compatte")];

    /// <summary>Testo della scelta (null = nessuna scelta per la pagina).</summary>
    public static string DensityName(string? id) => Densities.FirstOrDefault(d => d.Id == id).Name ?? "Come in Impostazioni";

    /// <summary>Applica solo lo spazio tra le righe delle tabelle, senza rifare la disposizione della pagina.</summary>
    public static void ApplyDensity(FrameworkElement page, PageEdit edit) =>
        ApplyDensity(page, edit.Density ?? (edit.Preset is "analyst" or "compact" ? "tight" : null));

    private static void ApplyDensity(FrameworkElement page, string? density)
    {
        double? height = density switch
        {
            "comfy" => 46,
            "normal" => 36,
            "tight" => 28,
            _ => null,
        };
        foreach (var grid in Descendants(page).OfType<DataGrid>())
        {
            var marked = TightGrids.TryGetValue(grid, out _);
            if (height is { } h)
            {
                grid.MinRowHeight = h;
                if (!marked) TightGrids.Add(grid, new object());
            }
            else if (marked)
            {
                TightGrids.Remove(grid);
                grid.MinRowHeight = Accessibility.RowHeight;
            }
        }
    }

    private static void ApplyScale(FrameworkElement page, double scale)
    {
        var marked = Scaled.TryGetValue(page, out _);
        if (Math.Abs(scale - 1) > 0.01)
        {
            page.LayoutTransform = new ScaleTransform(scale, scale);
            if (!marked) Scaled.Add(page, new object());
        }
        else if (marked)
        {
            Scaled.Remove(page);
            page.LayoutTransform = Transform.Identity;
        }
    }

    internal static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            yield return node;
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
    }

    // ---------------- Spostare ----------------

    /// <summary>True se i due riquadri si possono scambiare di posto (stesso contenitore, fuori dalle pagine di grafici).</summary>
    public static bool CanSwap(PageRegion a, PageRegion b) =>
        a != b && !a.InBoard && !b.InBoard && a.Element.Parent is Panel pa && ReferenceEquals(pa, b.Element.Parent);

    /// <summary>Scambia di posto due riquadri e restituisce i nuovi posti da salvare.</summary>
    public static void Swap(PageRegion a, PageRegion b)
    {
        if (!CanSwap(a, b)) return;
        Remember(a.Element);
        Remember(b.Element);
        if (a.Element.Parent is Grid grid)
        {
            var pa = PlaceOf(a.Element);
            var pb = PlaceOf(b.Element);
            Place(a.Element, pb);
            Place(b.Element, pa);
            FitDefinitions(grid);
        }
        else if (a.Element.Parent is Panel panel)
        {
            var ia = panel.Children.IndexOf(a.Element);
            var ib = panel.Children.IndexOf(b.Element);
            if (panel is DockPanel)
            {
                var da = DockPanel.GetDock(a.Element);
                DockPanel.SetDock(a.Element, DockPanel.GetDock(b.Element));
                DockPanel.SetDock(b.Element, da);
            }
            var (first, second) = ia < ib ? (a.Element, b.Element) : (b.Element, a.Element);
            var (lo, hi) = ia < ib ? (ia, ib) : (ib, ia);
            panel.Children.Remove(second);
            panel.Children.Remove(first);
            panel.Children.Insert(lo, second);
            panel.Children.Insert(hi, first);
        }
    }

    /// <summary>Nasconde o rimette subito un riquadro (in Modalità modifica, prima di salvare).</summary>
    public static void Show(PageRegion region, bool visible)
    {
        if (region.Board is { } board && region.BoardKey is { } key)
        {
            board.SetHidden(key, !visible);
            return;
        }
        Remember(region.Element);
        SetHidden(region.Element, !visible);
        if (region.Element.Parent is Grid grid) FitDefinitions(grid);
    }
}
