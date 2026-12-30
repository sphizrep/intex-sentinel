using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// La disposizione di una pagina scelta in «Personalizza» (UiSettings.PageEdits, chiave = nome della scheda, es.
/// "NavConnections"): riquadri nascosti, righe e spazio tra le righe delle tabelle. Vale per ogni pagina, anche per quelle di
/// grafici. Una pagina senza voce ha la disposizione iniziale.
/// </summary>
public sealed class PageEdit
{
    /// <summary>Riquadri nascosti (chiavi trovate da PageEditor.Regions).</summary>
    public List<string> Hidden { get; set; } = new();

    /// <summary>Spazio tra le righe delle tabelle di questa pagina: null (come in Impostazioni › Accessibilità), "comfy", "normal", "tight".</summary>
    public string? Density { get; set; }

    /// <summary>Stile scelto, dove la pagina ne offre più di uno (<see cref="IPageStyles"/>); null = quello iniziale.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Style { get; set; }

    /// <summary>Righe scelte; null = la disposizione iniziale della pagina.</summary>
    public List<LayoutRow>? Rows { get; set; }

    /// <summary>
    /// Altezze scelte fino alla 1.2.8 su una pagina senza righe (vedi <see cref="PageLayoutMigration.LegacyHeightsProperty"/>):
    /// alla prima apertura della pagina passano nelle righe e questa voce sparisce.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, double>? LegacyHeights { get; set; }

    public PageEdit Clone() => new()
    {
        Hidden = Hidden.ToList(),
        Density = Density,
        Style = Style,
        Rows = Rows is null ? null : RowLayout.Clone(Rows),
        LegacyHeights = LegacyHeights is null ? null : new Dictionary<string, double>(LegacyHeights),
    };

    /// <summary>Niente di scelto: la pagina ha la disposizione iniziale e la voce non si salva.</summary>
    [JsonIgnore]
    public bool IsEmpty => Hidden.Count == 0 && Density is null && Style is null && Rows is not { Count: > 0 } && LegacyHeights is not { Count: > 0 };
}

/// <summary>
/// Un riquadro di una pagina che si può nascondere o spostare. La chiave è il suo nome fisso: quello dato dalla pagina di
/// grafici a cui appartiene (<paramref name="Board"/>), o altrimenti <see cref="PageCard.IdProperty"/>.
/// </summary>
public sealed class PageRegion(string key, FrameworkElement element, CardBoard? board, string? title = null)
{
    private string? _title = title;

    public string Key { get; } = key;
    public FrameworkElement Element { get; } = element;
    public CardBoard? Board { get; } = board;

    /// <summary>
    /// Titolo da mostrare in «Personalizza»: quello dato con <see cref="PageCard.TitleProperty"/> o, in mancanza, quello
    /// scritto in cima al riquadro. Si cerca solo quando serve: i riquadri si elencano molto più spesso di quanto si mostri il loro titolo.
    /// </summary>
    public string Title => _title ??= PageCard.GetTitle(Element) ?? PageEditor.TitleOf(Element);

    public bool InBoard => Board is not null;
}

/// <summary>
/// Trova i riquadri di qualsiasi pagina (quelli a cui la pagina ha dato un nome con <see cref="PageCard"/> e i riquadri
/// delle pagine di grafici) e applica la disposizione salvata: nascosti, righe e spazio tra le righe delle tabelle.
/// Un riquadro con lo stile "Card" a cui nessuno ha dato un nome si trova lo stesso, riconosciuto dal titolo come una
/// volta: funziona, ma perde la disposizione se il titolo cambia, e il collaudo su Windows lo segnala.
/// </summary>
public static partial class PageEditor
{
    /// <summary>Un riquadro nascosto con la ×, e com'era prima.</summary>
    private sealed class Original
    {
        public bool Hidden;

        /// <summary>
        /// Quello che il riquadro aveva di suo: un valore messo dalla pagina, un collegamento ai dati, oppure niente, e
        /// allora a decidere è il suo stile (un elenco che si chiude da solo quando è vuoto).
        /// </summary>
        public object? LocalBefore;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Original> Originals = new();
    private static readonly ConditionalWeakTable<DefinitionBase, object> CollapsedDefinitions = new();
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
                    found.Add(new PageRegion(bc.Key, child, bc.Board, bc.Title));
                    continue;
                }
                if (PageCard.GetId(child) is { Length: > 0 } id)
                {
                    found.Add(new PageRegion(Unique(id), child, null));
                    continue;
                }
                if (child is MetricCard || cardStyle is not null && child is Border { Style: var s } && ReferenceEquals(s, cardStyle))
                {
                    var title = TitleOf(child);
                    found.Add(new PageRegion(StableKey(child, Unique(UnnamedPrefix + title)), child, null, title));
                    continue;
                }
                Walk(child);
            }
        }
        page.ApplyTemplate();
        Walk(page);

        // Riquadri nascosti di una pagina di grafici: non sono nella pagina, ma si devono poter rimettere.
        foreach (var b in boards)
            foreach (var c in b.Cards.Where(c => c.Hidden && found.All(f => f.Key != c.Key || f.Board != b)))
                found.Add(new PageRegion(c.Key, c.Card, b, c.Title));
        return found;
    }

    /// <summary>Inizio della chiave di un riquadro senza nome fisso: segue il titolo (com'era per tutti fino alla 1.2.8).</summary>
    internal const string UnnamedPrefix = "t:";

    private static bool IsInside(DependencyObject element, DependencyObject ancestor)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e) ?? LogicalTreeHelper.GetParent(e))
            if (ReferenceEquals(e, ancestor)) return true;
        return false;
    }

    /// <summary>Titolo di un riquadro: il primo titolo di scheda, o altrimenti il primo testo.</summary>
    internal static string TitleOf(FrameworkElement element)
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
        return first is null ? L.T("page-editor.card") : Short(first.Text);
    }

    private static string Short(string text)
    {
        text = text.Trim().Replace('\n', ' ');
        return text.Length <= 40 ? text : text[..39] + "…";
    }

    // ---------------- Applicare la disposizione ----------------

    /// <summary>
    /// Applica a una pagina la disposizione salvata (o quella passata; null = quella iniziale). In una pagina di grafici le
    /// righe sono quelle dei grafici, e gli altri riquadri della pagina si possono solo nascondere.
    /// </summary>
    public static void Apply(FrameworkElement page, PageEdit? edit)
    {
        edit ??= new PageEdit();
        // Le righe spostano i riquadri da un contenitore all'altro, e un elemento tolto dalla pagina perde la tastiera
        // anche se ci torna subito: chi stava scrivendo in una casella della pagina la ritrova attiva alla fine.
        var focused = Keyboard.FocusedElement as FrameworkElement;
        if (focused is not null && !IsInside(focused, page)) focused = null;
        try { ApplyNow(page, edit); }
        finally
        {
            if (focused is { IsKeyboardFocused: false, IsVisible: true }) focused.Focus();
        }
    }

    private static void ApplyNow(FrameworkElement page, PageEdit edit)
    {
        // Prima si torna alla pagina originale; le righe, se ci sono, si rimettono alla fine.
        HideRows(page);
        var regions = Regions(page);
        var boards = regions.Select(r => r.Board).OfType<CardBoard>().Distinct().ToList();
        foreach (var board in boards) board.Apply(edit);

        var own = regions.Where(r => !r.InBoard).ToList();
        foreach (var r in own) SetHidden(r.Element, edit.Hidden.Contains(r.Key));
        // Almeno un riquadro resta sempre visibile: una disposizione che li nasconde tutti li mostra tutti. (In una pagina
        // di grafici ci pensano i grafici; i riquadri di uno strumento non aperto adesso non contano; e dove la pagina ha
        // altro da mostrare, come la mappa di Rete › Panoramica, i riquadri possono mancare tutti: PageCard.Optional.)
        if (boards.Count == 0 && page.IsVisible && own.Any(r => MarkedHidden(r.Element)) && !own.Any(r => r.Element.IsVisible) &&
            !own.All(r => PageCard.GetOptional(r.Element)))
            foreach (var r in own) SetHidden(r.Element, false);
        foreach (var grid in own.Select(r => r.Element.Parent).OfType<Grid>().Distinct())
            FitDefinitions(grid);
        if (boards.Count == 0)
        {
            // Le righe valgono per i riquadri per cui sono state scelte. Con un'altra vista della stessa scheda a schermo
            // (Traceroute invece di Ping, l'elenco dei dispositivi conosciuti invece di quelli in rete) nessuno di quei
            // riquadri è nella pagina, e la pagina resta com'è finché la vista non cambia (ViewChanged).
            var rowRegions = RowRegions(page);
            if (edit.Rows is { Count: > 0 } rows && rowRegions.Any(r => rows.Any(row => row.Cards.Contains(r.Key))))
                ShowRows(page, rowRegions, rows);
            AppliedTo.AddOrUpdate(page, rowRegions.Select(r => r.Key).ToHashSet());
        }
        else AppliedTo.Remove(page);
        ApplyDensity(page, edit.Density);
        StylesOf(page)?.ShowStyle(edit.Style);
    }

    /// <summary>La pagina, se si può vedere in più stili.</summary>
    internal static IPageStyles? StylesOf(FrameworkElement page) =>
        page as IPageStyles ?? (page is ContentControl holder ? LowWindowScroll.ViewOf<IPageStyles>(holder) : null);

    private static void SetHidden(FrameworkElement e, bool hide)
    {
        var o = Originals.GetValue(e, _ => new Original());
        if (hide)
        {
            if (!o.Hidden)
            {
                o.Hidden = true;
                o.LocalBefore = e.ReadLocalValue(UIElement.VisibilityProperty);
            }
            e.Visibility = Visibility.Collapsed;
        }
        else if (o.Hidden)
        {
            o.Hidden = false;
            var before = o.LocalBefore;
            o.LocalBefore = null;
            // Torna come lo vuole la pagina adesso, se la pagina lo dice (PageCard.ShowCard); altrimenti com'era.
            if (PageCard.GetShown(e) is not null) PageShows(e);
            else switch (before)
            {
                case BindingExpressionBase binding: BindingOperations.SetBinding(e, UIElement.VisibilityProperty, binding.ParentBindingBase); break;
                case Visibility visibility: e.Visibility = visibility; break;
                default: e.ClearValue(UIElement.VisibilityProperty); break;
            }
        }
    }

    /// <summary>
    /// La pagina ha detto se vuole a schermo un suo riquadro (<see cref="PageCard.ShowCard"/>): vale, a meno che l'utente
    /// l'abbia nascosto con la ×. Per un riquadro nascosto a schermo non cambia niente, ma cambia dove conta (l'elenco dei
    /// nascosti e le righe valgono per la vista aperta), e allora si fa ripassare il controllo delle viste.
    /// </summary>
    internal static void PageShows(FrameworkElement card)
    {
        if (PageCard.GetShown(card) is not { } shown) return;
        var hidden = MarkedHidden(card);
        card.Visibility = shown && !hidden ? Visibility.Visible : Visibility.Collapsed;
        if (hidden) (VisualTreeHelper.GetParent(card) as UIElement)?.InvalidateArrange();
    }

    /// <summary>
    /// In una griglia, una riga o colonna senza più niente di visibile si chiude, così un riquadro nascosto non lascia un buco.
    /// Vale solo dove c'è un riquadro nascosto con la ×: una riga che la pagina svuota da sola (le schede delle liste finché
    /// il servizio non le manda) resta sua, perché quando la pagina la riempie nessuno passerebbe a riaprirla.
    /// </summary>
    private static void FitDefinitions(Grid grid)
    {
        var content = grid.Children.OfType<FrameworkElement>().ToList();
        bool InRow(FrameworkElement c, int r) => Grid.GetRow(c) <= r && r < Grid.GetRow(c) + Grid.GetRowSpan(c);
        bool InColumn(FrameworkElement c, int col) => Grid.GetColumn(c) <= col && col < Grid.GetColumn(c) + Grid.GetColumnSpan(c);

        for (var r = 0; r < grid.RowDefinitions.Count; r++)
        {
            var def = grid.RowDefinitions[r];
            var close = content.Any(c => InRow(c, r) && MarkedHidden(c)) && !content.Any(c => InRow(c, r) && c.Visibility == Visibility.Visible);
            Collapse(def, close, () => (def.Height, def.MinHeight), v => { def.Height = v.Item1; def.MinHeight = v.Item2; },
                () => { def.Height = new GridLength(0); def.MinHeight = 0; });
        }
        for (var c = 0; c < grid.ColumnDefinitions.Count; c++)
        {
            var def = grid.ColumnDefinitions[c];
            var close = content.Any(e => InColumn(e, c) && MarkedHidden(e)) && !content.Any(e => InColumn(e, c) && e.Visibility == Visibility.Visible);
            Collapse(def, close, () => (def.Width, def.MinWidth), v => { def.Width = v.Item1; def.MinWidth = v.Item2; },
                () => { def.Width = new GridLength(0); def.MinWidth = 0; });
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

    /// <summary>
    /// Spazio tra le righe delle tabelle scelto per una pagina: gli stessi tre di Impostazioni › Accessibilità, che vale
    /// per tutte le tabelle dove la pagina non ne ha uno suo.
    /// </summary>
    public static readonly (string Id, string Name)[] Densities = [("comfy", L.T("page-editor.roomy")), ("normal", L.T("page-editor.normal")), ("tight", L.T("page-editor.compact"))];

    /// <summary>Testo della scelta (null = nessuna scelta per la pagina).</summary>
    public static string DensityName(string? id) => Densities.FirstOrDefault(d => d.Id == id).Name ?? L.T("page-editor.same-as-in-settings");

    /// <summary>Applica solo lo spazio tra le righe delle tabelle, senza rifare la disposizione della pagina.</summary>
    public static void ApplyDensity(FrameworkElement page, string? density)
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
                WholeRows.Later(grid);
                if (!marked) TightGrids.Add(grid, new object());
            }
            else if (marked)
            {
                TightGrids.Remove(grid);
                grid.MinRowHeight = Accessibility.RowHeight;
                WholeRows.Later(grid);
            }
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

    /// <summary>
    /// Nasconde o rimette subito un riquadro che non sta in una pagina di grafici (in «Personalizza», prima di salvare).
    /// </summary>
    public static void Show(PageRegion region, bool visible)
    {
        if (region.InBoard) return; // lo mostra o lo toglie la sua pagina di grafici, con la disposizione
        SetHidden(region.Element, !visible);
        if (region.Element.Parent is Grid grid) FitDefinitions(grid);
    }
}
