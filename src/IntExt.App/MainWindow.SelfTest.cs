using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Comandi per il collaudo delle righe (App.SelfTestLayout, solo build di prova).</summary>
public partial class MainWindow
{
    /// <summary>Il pulsante «Personalizza»: in fondo alla riga delle schede, o dentro La mia pagina e Avvisi (<see cref="SelfTestButtonPlace"/>).</summary>
    internal FrameworkElement SelfTestCustomizeButton => CustomizeButton;

    /// <summary>Lo spazio delle pagine: il tasto destro dove non c'è nient'altro arriva qui.</summary>
    internal FrameworkElement SelfTestPagesHost => PagesHost;

    internal FrameworkElement? SelfTestTab(string nav) => FindName(nav) as FrameworkElement;

    /// <summary>True se la modalità si è aperta dal pulsante «Personalizza», come farebbe chi usa l'app.</summary>
    internal bool SelfTestEnteredFromButton { get; private set; }

    internal string SelfTestEnterEdit()
    {
        SelfTestEnteredFromButton = CustomizeButton.IsVisible && CustomizeButton.IsEnabled;
        if (SelfTestEnteredFromButton) CustomizeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        else StartEdit();
        SelfTestEnteredFromButton &= _editing && !CustomizeButton.IsVisible; // mentre si personalizza il pulsante lascia il posto alla barra
        if (_myPageEdit is not null) return SelfTestTiles();
        if (_rowsTargets.Count == 0)
        {
            var regions = _editPage is { } p ? PageEditor.RowRegions(p).Count : 0;
            var why = regions == 0 ? "-" : _editNav is "NavNetOverview" or "NavSysOverview" ? "Panoramica: solo nascondere" : PageEditor.LastRowsFailure ?? "-";
            return $"nessuna riga ({regions} riquadri; {why}; {TreeReport(_editPage)})";
        }
        return SelfTestEditRows();
    }

    /// <summary>Le righe che si stanno sistemando adesso in «Personalizza», e quelle tenute da parte per un'altra vista.</summary>
    internal string SelfTestEditRows() => !_editing ? "fuori da «Personalizza»" : _rowsTargets.Count == 0 ? "nessuna riga" :
        string.Join("; ", _rowsTargets.Select(t => (t.Board is null ? "pagina" : "grafici") + " " + RowsText(t.Rows) +
                                                   (t.Kept.Count > 0 ? $" (da parte: {RowsText(t.Kept)})" : "")));

    /// <summary>Le righe come si leggono: i riquadri di ognuna, le proporzioni se non sono uguali e l'altezza se è scelta a mano.</summary>
    private static string RowsText(IEnumerable<LayoutRow> rows) => string.Join(" | ", rows.Select(r =>
        string.Join(", ", r.Cards) +
        (r.Weights is { } w ? $" ({string.Join(":", w.Select(v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)))})" : "") +
        (r.Height is { } h ? $" h{h:0}" : "")));

    /// <summary>La disposizione salvata della scheda e come stanno davvero i riquadri adesso, fuori da «Personalizza».</summary>
    internal string SelfTestSaved(string nav)
    {
        var edit = _settings.PageEdits.GetValueOrDefault(nav);
        var saved = edit is null
            ? "nessuna voce"
            : "righe " + (edit.Rows is { Count: > 0 } rows ? RowsText(rows) : "-") +
              (edit.Hidden.Count > 0 ? ", nascosti " + string.Join(", ", edit.Hidden) : "") +
              (edit.Density is { } density ? $", tabelle {density}" : "") +
              (edit.Style is { } style ? $", stile {style}" : "") +
              (edit.LegacyHeights is { Count: > 0 } ? ", ALTEZZE DI PRIMA NON ANCORA NELLE RIGHE" : "");
        return saved + " · a schermo: " + SelfTestShown();
    }

    /// <summary>Come stanno i riquadri della pagina aperta: nelle righe dei grafici, nelle righe della pagina o al loro posto.</summary>
    internal string SelfTestShown()
    {
        if (CurrentPage() is not { } page) return "nessuna pagina";
        page.UpdateLayout();
        if (CardBoard.Live().FirstOrDefault(b => IsInsidePage(b.Host, page)) is { } board)
            return "grafici, " + board.RowsPanel.DebugReport() + SelfTestRowsCut(board.RowsPanel);
        return PageEditor.RowsOf(page) is { } panel ? "righe, " + panel.DebugReport() + SelfTestRowsCut(panel) : "posti originali";
    }

    /// <summary>
    /// Le righe si vedono tutte, fino in fondo? Dal pannello in su, fino a chi fa scorrere la pagina, nessuno deve essere
    /// più alto del posto che gli dà chi lo contiene: quello che sporge viene tagliato, e senza una barra di scorrimento
    /// le righe in fondo non si raggiungono più. E la pagina deve scorrere in un posto solo: due barre di scorrimento
    /// affiancate non si capiscono. Niente se è tutto a posto.
    /// </summary>
    private string SelfTestRowsCut(RowsPanel panel)
    {
        if (CutBy(panel) is null && Scrolling(panel) < 2) return "";
        SelfTestSettle(); // la pagina può stare ancora rifacendo i conti dopo l'ultima mossa
        return (CutBy(panel) is { } cut ? " · RIGHE TAGLIATE: " + cut : "") +
               (Scrolling(panel) is > 1 and var bars ? $" · {bars} BARRE DI SCORRIMENTO UNA DENTRO L'ALTRA" : "");

        // Quante delle cornici che contengono le righe stanno scorrendo in altezza: più di una vuol dire due barre affiancate.
        static int Scrolling(RowsPanel panel)
        {
            var count = 0;
            for (var e = VisualTreeHelper.GetParent(panel); e is not null; e = VisualTreeHelper.GetParent(e))
                if (e is ScrollViewer { ScrollableHeight: > 0.5, ComputedVerticalScrollBarVisibility: Visibility.Visible }) count++;
            return count;
        }

        static string? CutBy(RowsPanel panel)
        {
            for (DependencyObject? e = panel; e is not null; e = VisualTreeHelper.GetParent(e))
            {
                if (e is ScrollViewer or ScrollContentPresenter) break; // da qui in su la pagina scorre
                if (e is not FrameworkElement f) continue;
                var room = LayoutInformation.GetLayoutSlot(f).Height - f.Margin.Top - f.Margin.Bottom;
                if (f.RenderSize.Height > room + 1.5) return $"{f.GetType().Name} alto {f.RenderSize.Height:0} in un posto di {room:0}";
            }
            return null;
        }
    }

    /// <summary>
    /// I riquadri della pagina aperta con il nome con cui si salvano: quello dato dalla pagina di grafici o dalla pagina
    /// stessa. Uno a cui nessuno ha dato un nome è segnato: si salva con il titolo, e lo perde se il titolo cambia.
    /// </summary>
    internal string SelfTestRegionKeys()
    {
        if (CurrentPage() is not { } page) return "nessuna pagina";
        var regions = PageEditor.Regions(page);
        return regions.Count == 0 ? "nessuno" : string.Join(", ", regions.Select(r =>
            (r.InBoard ? "grafico " : SelfTestUnnamed(r) ? "SENZA NOME FISSO " : "") + $"«{r.Key}»" + (r.Element.IsVisible ? "" : " (non a schermo)")));
    }

    /// <summary>Riquadri della pagina aperta a cui nessuno ha dato un nome fisso, o che ne hanno uno già usato nella pagina.</summary>
    internal List<string> SelfTestUnnamedCards() =>
        CurrentPage() is { } page ? PageEditor.Regions(page).Where(SelfTestUnnamed).Select(r => r.Key).ToList() : [];

    private static bool SelfTestUnnamed(PageRegion r) =>
        !r.InBoard && (r.Key.StartsWith(PageEditor.UnnamedPrefix, StringComparison.Ordinal) || r.Key.Contains('#'));

    /// <summary>Quanti riquadri della pagina aperta sono a schermo, e quanti ne ha in tutto.</summary>
    internal (int Visible, List<string> Keys) SelfTestCards()
    {
        if (CurrentPage() is not { } page) return (0, []);
        page.UpdateLayout();
        var regions = PageEditor.Regions(page);
        return (regions.Count(r => r.Element.IsVisible), regions.Select(r => r.Key).ToList());
    }

    /// <summary>Mette (o toglie, con null) la disposizione salvata di una scheda e, se è quella aperta, la applica per la via di sempre.</summary>
    internal void SelfTestStore(string nav, PageEdit? edit)
    {
        if (edit is null) _settings.PageEdits.Remove(nav);
        else _settings.PageEdits[nav] = edit;
        if (CurrentNav() != nav || CurrentPage() is not { } page) return;
        _editedPages.Add(page);
        ApplyPageEdits();
    }

    /// <summary>
    /// In «Personalizza» nasconde i riquadri uno alla volta, finché l'app lo permette, poi annulla: dice quanti ne restano
    /// a schermo e quante volte la × era spenta.
    /// </summary>
    internal string SelfTestHideAll()
    {
        StartEdit();
        if (!_editing || _editPage is not { } page) return "non si è aperta";
        var refused = 0;
        foreach (var region in PageEditor.Regions(page))
        {
            _editRegions = PageEditor.Regions(page); // come dopo ogni cambio, senza aspettare il ridisegno
            if (!region.Element.IsVisible) continue;
            if (CanHide(region)) ShowRegion(region, false);
            else refused++;
            page.UpdateLayout();
        }
        var left = PageEditor.Regions(page).Count(r => r.Element.IsVisible);
        FinishEdit(save: false);
        return $"ne restano a schermo {left}, × spenta {refused} volte";
    }

    /// <summary>In «Personalizza» dà un'altezza alla prima riga della pagina aperta e salva. Dice che cosa è rimasto salvato.</summary>
    internal string SelfTestRowHeight(double height)
    {
        StartEdit();
        if (_rowsTargets.FirstOrDefault() is not { } t || t.Rows.Count == 0)
        {
            FinishEdit(save: false);
            return "nessuna riga (" + (PageEditor.LastRowsFailure ?? "-") + ")";
        }
        RowsSetHeight(t, 0, height, refresh: true);
        FinishEdit(save: true);
        return CurrentNav() is { } nav ? SelfTestSaved(nav) : "nessuna scheda";
    }

    /// <summary>Quanti riquadri si vedono nell'albero visivo e in quello logico (per capire perché una pagina non ne ha).</summary>
    private static string TreeReport(FrameworkElement? page)
    {
        if (page is null) return "nessuna pagina";
        var cardStyle = Application.Current?.TryFindResource("Card") as Style;
        int visual = 0, borders = 0, cards = 0, otherCards = 0, notFe = 0;
        void Walk(DependencyObject node)
        {
            var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < n; i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                visual++;
                if (c is not FrameworkElement) notFe++;
                if (c is Border b)
                {
                    borders++;
                    if (ReferenceEquals(b.Style, cardStyle)) cards++;
                    else if (b.Style is { } st && b.ReadLocalValue(StyleProperty) is not null && st.Setters.Count > 3 && b.Child is not null) otherCards++;
                }
                Walk(c);
            }
        }
        Walk(page);
        int logical = 0;
        void WalkLogical(object node)
        {
            if (node is Border { Style: var s } && ReferenceEquals(s, cardStyle)) logical++;
            if (node is DependencyObject d)
                foreach (var c in LogicalTreeHelper.GetChildren(d)) WalkLogical(c);
        }
        WalkLogical(page);
        var content = (page as ContentControl)?.Content;
        return $"{page.GetType().Name}/{content?.GetType().Name} visibile {page.IsVisible}: visivi {visual} (non FE {notFe}), bordi {borders}, " +
               $"riquadri {cards} (altri stili {otherCards}), riquadri logici {logical}, regioni {PageEditor.Regions(page).Count}";
    }

    // ---------------- La nuova «Personalizza»: mouse, bordi, lista dei nascosti, tastiera ----------------

    /// <summary>
    /// Lascia finire all'app quello che ha in coda (cornici rifatte, disposizione, ordine dei riquadri): come aspettare un
    /// attimo, ma senza perdere tempo.
    /// </summary>
    private void SelfTestSettle()
    {
        UpdateLayout();
        Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        UpdateLayout();
    }

    private RegionAdorner? SelfTestCard(string key) =>
        _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().FirstOrDefault(a => a.Region.Key == key);

    /// <summary>La cornice del primo riquadro a schermo in «Personalizza»: da lì si apre il menu del riquadro.</summary>
    internal UIElement? SelfTestCardFrame()
    {
        SelfTestSettle();
        return CardOrder().FirstOrDefault();
    }

    /// <summary>Come si chiama, per chi legge il registro, l'elemento che ha la tastiera.</summary>
    private static string SelfTestName(object? element) => element switch
    {
        null => "niente",
        RegionAdorner card => $"riquadro «{card.Region.Key}»",
        FrameworkElement named when AutomationProperties.GetName(named) is { Length: > 0 } name => $"{named.GetType().Name} «{name}»",
        ContentControl { Content: string text } control => $"{control.GetType().Name} «{text}»",
        FrameworkElement { Name: { Length: > 0 } id } other => $"{other.GetType().Name} {id}",
        _ => element.GetType().Name,
    };

    /// <summary>Dove stanno i riquadri adesso: nelle righe, o nell'ordine in cui si leggono dove la pagina non ha righe.</summary>
    private string SelfTestPlaces()
    {
        if (_rowsTargets.FirstOrDefault() is not { } t) return string.Join(", ", CardOrder().Select(c => c.Region.Key));
        t.Panel.UpdateLayout();
        return t.Panel.DebugReport();
    }

    private static string MarkText(Rect? mark) => mark is { } m
        ? $"linea {(m.Width >= m.Height ? "orizzontale" : "verticale")} in {m.X:0},{m.Y:0} lunga {Math.Max(m.Width, m.Height):0}"
        : "nessuna linea";

    /// <summary>
    /// Trascina un riquadro per la via del mouse fino a un punto del pannello delle righe: parte, si muove (qui compare la
    /// linea) e viene lasciato, oppure riportato indietro con Esc. Dice dov'era la linea.
    /// </summary>
    private string SelfTestDrag(string key, Func<RowsTarget, Point?> where, bool commit = true)
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { } t) return "nessuna riga";
        if (SelfTestCard(key) is not { } card) return $"«{key}» SENZA CORNICE";
        if (where(t) is not { } at) return "punto non trovato";
        BeginRegionDrag(card);
        MoveRegionDrag(t.Panel.PointToScreen(at));
        var mark = t.Chrome?.Mark;
        if (commit) EndRegionDrag(commit: true);
        else EditKey(Key.Escape, ModifierKeys.None, null);
        SelfTestSettle();
        return MarkText(mark);
    }

    /// <summary>
    /// Le due mosse di chi trascina, per la via del mouse: l'ultimo riquadro a schermo lasciato sopra la prima riga (riga
    /// nuova in cima), poi il primo lasciato sul lato destro di quello (gli va accanto). Dice dov'era la linea a ogni
    /// mossa, che cosa è cambiato e come stanno i riquadri dopo.
    /// </summary>
    internal string SelfTestChangeRows()
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { } t || t.Rows.Count == 0) return "niente";
        var shown = t.Rows.SelectMany(r => r.Cards).Where(t.Panel.IsShown).ToList();
        if (shown.Count == 0) return "niente a schermo";
        var before = RowsText(t.Rows);
        var last = shown[^1];
        var text = $"«{last}» lasciato sopra la prima riga ({SelfTestDrag(last, now => new Point(now.Panel.ActualWidth / 2, -4))})";
        if (shown.Count > 1)
            text += $", «{shown[0]}» lasciato sul suo lato destro (" + SelfTestDrag(shown[0], now => now.Panel.RectOf(last) is { } rect
                ? new Point(rect.Right - Math.Min(20, rect.Width * 0.1), rect.Top + rect.Height / 2)
                : null) + ")";
        if (_rowsTargets.FirstOrDefault() is not { } after) return text + ": RIGHE SPARITE";
        SelfTestSettle();
        var same = RowsText(after.Rows) == before;
        return $"{text}: {RowsText(after.Rows)} · {after.Panel.DebugReport()}{SelfTestPageHeight(after)}" +
               (!same ? "" : shown.Count == 1 ? " · un riquadro solo: non c'è dove spostarlo" : " · NIENTE DI CAMBIATO");
    }

    /// <summary>
    /// La pagina è alta quanto serve alle sue righe? Dove una cornice la fa scorrere (<see cref="LowWindowScroll"/>):
    /// l'altezza che ha adesso e quella che ha dopo averle fatto rifare i conti. Devono essere uguali: dopo un bordo
    /// trascinato o un riquadro spostato la pagina deve essersene già accorta, senza aspettare che cambi la finestra.
    /// In ogni pagina, poi, le righe non devono restare tagliate (<see cref="SelfTestRowsCut"/>).
    /// </summary>
    private string SelfTestPageHeight(RowsTarget t)
    {
        for (var e = VisualTreeHelper.GetParent(t.Panel); e is not null; e = VisualTreeHelper.GetParent(e))
            if (e is LowWindowScroll scroll)
            {
                var now = scroll.ExtentHeight;
                scroll.FloorChanged(t.Panel);
                SelfTestSettle();
                var due = scroll.ExtentHeight;
                return (Math.Abs(now - due) <= 1.5
                    ? $" · pagina alta {now:0} in una finestra di {scroll.ViewportHeight:0}{(now > scroll.ViewportHeight + 1.5 ? " (scorre)" : "")}"
                    : $" · PAGINA ALTA {now:0}, MA RIFATTI I CONTI {due:0} (finestra di {scroll.ViewportHeight:0})") + SelfTestRowsCut(t.Panel);
            }
        return SelfTestRowsCut(t.Panel);
    }

    /// <summary>
    /// Comincia a trascinare l'ultimo riquadro a schermo e si ferma a metà, per la foto: sul lato sinistro del primo
    /// riquadro (la linea verticale: gli andrà accanto) oppure nello spazio sotto la prima riga (la linea orizzontale:
    /// aprirà una riga nuova). Dice quale riquadro e dov'è la linea.
    /// </summary>
    internal string SelfTestDragHold(bool beside)
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { } t) return "nessuna riga";
        var shown = t.Rows.SelectMany(r => r.Cards).Where(t.Panel.IsShown).ToList();
        var lines = t.Panel.Lines;
        if (shown.Count < 2 || lines.Count == 0) return "meno di due riquadri a schermo";
        if (SelfTestCard(shown[^1]) is not { } card) return $"«{shown[^1]}» SENZA CORNICE";
        Point at;
        if (beside)
        {
            if (t.Panel.RectOf(shown[0]) is not { } rect) return $"«{shown[0]}» senza posto";
            at = new Point(rect.Left + Math.Min(20, rect.Width * 0.1), rect.Top + rect.Height / 2);
        }
        else
        {
            // Nello spazio sotto la prima riga, all'altezza del centro del suo primo riquadro: a metà pagina, con due
            // riquadri per riga, si è fra due riquadri, e lì la linea è verticale (gli va accanto).
            var x = t.Panel.RectOf(lines[0].Cards[0]) is { } first ? first.Left + first.Width / 2 : t.Panel.ActualWidth / 4;
            at = new Point(x, lines[0].Top + lines[0].Height + RowsPanel.Gap / 2);
        }
        BeginRegionDrag(card);
        MoveRegionDrag(t.Panel.PointToScreen(at));
        UpdateLayout();
        var mark = MarkText(t.Chrome?.Mark);
        if (!beside && mark.StartsWith("linea verticale", StringComparison.Ordinal)) mark += " (ATTESA ORIZZONTALE)";
        return $"«{shown[^1]}» portato {(beside ? $"sul lato sinistro di «{shown[0]}»" : "sotto la prima riga")}: {mark}";
    }

    /// <summary>Lascia il riquadro che si stava trascinando, oppure lo riporta indietro con Esc. Dice come stanno le righe dopo.</summary>
    internal string SelfTestDragRelease(bool commit)
    {
        var dragging = _dragFrom is not null;
        var before = SelfTestEditRows();
        var taken = commit || EditKey(Key.Escape, ModifierKeys.None, null);
        if (commit) EndRegionDrag(commit: true);
        SelfTestSettle();
        var after = SelfTestEditRows();
        var line = _rowsTargets.FirstOrDefault()?.Chrome?.Mark is null ? "linea sparita" : "LINEA RIMASTA";
        if (!dragging) return "non si stava trascinando niente";
        return commit
            ? $"lasciato: {(after == before ? "RIGHE UGUALI A PRIMA" : after)} · {line}"
            : $"Esc {(taken ? "preso" : "NON PRESO")}, trascinamento {(_dragFrom is null ? "finito" : "ANCORA IN CORSO")}, righe {(after == before ? "uguali a prima" : "CAMBIATE: " + after)} · {line}";
    }

    /// <summary>
    /// Le linguette con il nome e la × e la barra in alto. Ogni linguetta deve stare sopra il suo riquadro senza coprirne
    /// nessuno, e avere il suo spazio anche in cima alla pagina (quelle della prima riga non devono restare tagliate). Della
    /// barra dice il nome della pagina e il suggerimento, che cambiano da pagina a pagina.
    /// </summary>
    /// <summary>
    /// Le tabelle a schermo nella pagina aperta: quante sono, se hanno le intestazioni comuni, se un'intestazione è più
    /// stretta del suo testo e se una tabella scorre di lato perché le colonne non ci stanno. I difetti sono in maiuscolo.
    /// </summary>
    internal string SelfTestTables()
    {
        if (CurrentPage() is not { } page) return "nessuna pagina";
        SelfTestSettle();
        var grids = new List<DataGrid>();
        void Walk(DependencyObject node)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is UIElement { IsVisible: false }) continue;
                if (child is DataGrid grid) grids.Add(grid);
                else Walk(child);
            }
        }
        Walk(page);
        if (grids.Count == 0) return "nessuna";
        var wrong = new List<string>();
        foreach (var grid in grids)
        {
            var name = grid.Columns.OrderBy(c => c.DisplayIndex).Select(c => c.Header as string).FirstOrDefault(h => h is { Length: > 0 }) ?? "?";
            if (!TableSetup.HasCommonHeaders(grid)) wrong.Add($"«{name}…»: INTESTAZIONI SENZA LO STILE COMUNE");
            var headers = new List<System.Windows.Controls.Primitives.DataGridColumnHeader>();
            ScrollViewer? scroll = null;
            void Inside(DependencyObject node)
            {
                for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is System.Windows.Controls.Primitives.DataGridColumnHeader { Column: not null, IsVisible: true } header) headers.Add(header);
                    else if (child is DataGridRow) continue; // le righe non servono: solo intestazioni e scorrimento
                    else
                    {
                        if (child is ScrollViewer s) scroll ??= s;
                        Inside(child);
                    }
                }
            }
            Inside(grid);
            foreach (var header in headers)
                if (header.Content is string { Length: > 0 } text && header.ActualWidth + 0.5 < TableSetup.HeaderWidth(grid, text))
                    wrong.Add($"«{name}…»: INTESTAZIONE STRETTA «{text}» ({header.ActualWidth:0} DI {TableSetup.HeaderWidth(grid, text):0})");
            if (scroll is not null && scroll.ExtentWidth > scroll.ViewportWidth + 0.5)
                wrong.Add($"«{name}…»: SCORRE DI LATO (COLONNE {scroll.ExtentWidth:0} IN {scroll.ViewportWidth:0})");
            // L'ultima riga a schermo deve essere intera (WholeRows): una riga che comincia dentro la zona che scorre e
            // finisce fuori è tagliata a metà.
            if (scroll is not null && PageEditor.Descendants(scroll).OfType<ScrollContentPresenter>().FirstOrDefault() is { } body)
                foreach (var row in PageEditor.Descendants(body).OfType<DataGridRow>().Where(r => r.IsVisible))
                {
                    var top = row.TranslatePoint(new Point(0, 0), body).Y;
                    if (top >= body.ActualHeight - 1 || top + row.ActualHeight <= body.ActualHeight + 1.5) continue;
                    wrong.Add($"«{name}…»: RIGA A METÀ IN FONDO ({body.ActualHeight - top:0} DI {row.ActualHeight:0})");
                    break;
                }
        }
        return wrong.Count == 0
            ? $"{grids.Count}, intestazioni comuni e intere, nessuna scorre di lato, nessuna riga a metà"
            : $"{grids.Count} · " + string.Join("; ", wrong);
    }

    internal string SelfTestTabs()
    {
        if (!_editing || _editPage is not { } page) return "fuori da «Personalizza»";
        SelfTestSettle();
        var cards = _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().ToList();
        Rect BoxOf(FrameworkElement e) => new(e.TranslatePoint(new Point(), this), e.RenderSize);
        var boxes = cards.Select(c => (c.Region.Key, Box: BoxOf(c.Region.Element))).ToList();
        var pageBox = BoxOf(page);
        var wrong = new List<string>();
        var tabs = 0;
        foreach (var card in cards)
        {
            if (card.TabBox(this) is not { } tab) continue;
            tabs++;
            var key = card.Region.Key;
            foreach (var (other, box) in boxes)
            {
                var over = Rect.Intersect(tab, box);
                // Sul suo riquadro la linguetta si appoggia per due punti (il bordo della cornice): di più vuol dire coprirlo.
                if (!over.IsEmpty && over.Width > 1 && over.Height > 2.5) wrong.Add($"LINGUETTA DI «{key}» SOPRA «{other}» PER {over.Height:0} PUNTI");
            }
            // Dentro una pagina che scorre: sopra l'inizio del contenuto non si arriva nemmeno scorrendo. Una linguetta
            // sopra il bordo della pagina è un difetto solo se la pagina è all'inizio: più giù è soltanto fuori vista.
            var scrolled = false;
            for (DependencyObject? e = card.Region.Element; e is not null; e = VisualTreeHelper.GetParent(e))
            {
                if (e is ScrollViewer { VerticalOffset: > 0.5 }) scrolled = true;
                if (e is ScrollContentPresenter { Content: UIElement content } && card.TabBox(content) is { } inside && inside.Top < -0.5)
                {
                    wrong.Add($"LINGUETTA DI «{key}» TAGLIATA IN CIMA ({-inside.Top:0} PUNTI)");
                    break;
                }
            }
            if (!scrolled && tab.Top < pageBox.Top - 0.5) wrong.Add($"LINGUETTA DI «{key}» FUORI DALLA PAGINA IN ALTO");
        }
        var bar = $"barra: «{EditPageName()}» · «{EditHint()}»" +
                  (_hiddenStrip is { Visibility: Visibility.Visible } ? "" : " · senza la lista dei nascosti") +
                  (_editResetButton is { IsVisible: true, IsEnabled: false } ? " · «Ripristina la pagina» spento" : "");
        return (tabs == 0 ? "linguette: nessuna" : wrong.Count == 0 ? $"linguette: {tabs}, tutte sopra il loro riquadro" : $"linguette: {tabs} · " + string.Join("; ", wrong)) + "\n  " + bar;
    }

    /// <summary>
    /// Nasconde con la × tutti i riquadri a schermo, uno dopo l'altro, finché la × lo permette: dove la pagina ha altro da
    /// mostrare (la mappa di Rete › Panoramica) devono poter sparire tutti, e la lista in basso deve averli tutti.
    /// </summary>
    internal string SelfTestHideEvery()
    {
        if (!_editing) return "fuori da «Personalizza»";
        var hidden = 0;
        for (var i = 0; i < 12; i++)
        {
            SelfTestSettle();
            if (CardOrder().FirstOrDefault(c => CanHide(c.Region)) is not { } card) break;
            ShowRegion(card.Region, false);
            hidden++;
        }
        SelfTestSettle();
        var left = CardOrder().Count;
        var listed = _hiddenStripItems?.Children.OfType<ButtonBase>().Count() ?? 0;
        return $"{hidden} nascosti, {left} rimasti a schermo, {listed} nella lista · barra: «{EditHint()}»";
    }

    /// <summary>
    /// La promessa di «Personalizza»: ogni riquadro della vista aperta o è a schermo con la sua cornice, o sta nella lista
    /// dei riquadri nascosti. Dice quanti sono; quelli che la pagina non mostra adesso (un'altra vista, o dati che non ci
    /// sono) sono elencati a parte, e quelli che non tornano sono scritti in maiuscolo.
    /// </summary>
    internal string SelfTestCardsAccounted()
    {
        if (!_editing || _editPage is not { } page) return "fuori da «Personalizza»";
        SelfTestSettle();
        var regions = PageEditor.Regions(page);
        var framed = _editAdorners.Select(a => a.Adorner).OfType<RegionAdorner>().Select(a => a.Region.Element).ToHashSet();
        var listed = _hiddenStripItems?.Children.OfType<ButtonBase>().Select(AutomationProperties.GetName).ToList() ?? [];
        var hidden = HiddenHere();
        var wrong = new List<string>();
        var onScreen = regions.Where(r => r.Element.IsVisible).ToList();
        wrong.AddRange(onScreen.Where(r => !framed.Contains(r.Element)).Select(r => $"«{r.Key}» A SCHERMO SENZA CORNICE"));
        if (framed.Count != onScreen.Count) wrong.Add($"CORNICI {framed.Count} PER {onScreen.Count} RIQUADRI A SCHERMO");
        wrong.AddRange(hidden.Where(r => !listed.Contains($"Rimetti {r.Title} nella pagina")).Select(r => $"«{r.Key}» NASCOSTO MA NON NELLA LISTA"));
        if (listed.Count != hidden.Count) wrong.Add($"NELLA LISTA {listed.Count} PULSANTI PER {hidden.Count} NASCOSTI");
        var elsewhere = regions.Where(r => !r.Element.IsVisible && !hidden.Any(h => ReferenceEquals(h.Element, r.Element))).Select(r => r.Key).ToList();
        return $"{regions.Count} riquadri: {onScreen.Count} a schermo con cornice, {hidden.Count} nella lista dei nascosti" +
               (elsewhere.Count > 0 ? $", {elsewhere.Count} che la pagina non mostra adesso ({string.Join(", ", elsewhere)})" : "") +
               (wrong.Count > 0 ? " · " + string.Join("; ", wrong) : " · tornano tutti");
    }

    /// <summary>
    /// Nasconde il primo riquadro con la sua × e lo rimette con un clic nella lista dei riquadri nascosti, come con il
    /// mouse. Dice se nel frattempo stava nella lista e se è tornato esattamente dov'era, con le stesse misure.
    /// </summary>
    internal string SelfTestHideAndRestore()
    {
        if (!_editing) return "fuori da «Personalizza»";
        SelfTestSettle();
        var cards = CardOrder();
        if (cards.FirstOrDefault(c => CanHide(c.Region)) is not { } card)
            return cards.Count == 0 ? "nessun riquadro a schermo" : "la × è spenta: è l'ultimo riquadro a schermo";
        var key = card.Region.Key;
        var name = $"Rimetti {card.Region.Title} nella pagina";
        var before = SelfTestPlaces();
        if (PageEditor.Descendants(card).OfType<Button>().FirstOrDefault() is not { IsEnabled: true } close) return $"«{key}»: × NON TROVATA";
        close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SelfTestSettle();
        var gone = !card.Region.Element.IsVisible;
        var accounted = SelfTestCardsAccounted();
        if (_hiddenStripItems?.Children.OfType<ButtonBase>().FirstOrDefault(b => AutomationProperties.GetName(b) == name) is not { } back)
            return $"«{key}» nascosto con la × {(gone ? "sì" : "NO")}, NELLA LISTA DEI NASCOSTI NON C'È · {accounted}";
        back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SelfTestSettle();
        var after = SelfTestPlaces();
        return $"«{key}» nascosto con la × {(gone ? "sì" : "NO")}, rimesso dalla lista dov'era {(after == before ? "sì" : $"NO (prima {before}; dopo {after})")}, " +
               $"tastiera sul riquadro tornato {((Keyboard.FocusedElement as RegionAdorner)?.Region.Key == key ? "sì" : "no")} · con lui nascosto: {accounted}";
    }

    /// <summary>
    /// I bordi da trascinare: quanti ce ne sono (uno sotto ogni riga a schermo, uno fra due riquadri affiancati) e che cosa
    /// succede trascinandone uno per tipo, per la via del mouse: 40 pixel più in basso quello sotto la prima riga, 60 più a
    /// destra il primo fra due riquadri. Poi lo stesso bordo trascinato indietro e lasciato con Esc: deve restare tutto com'era.
    /// </summary>
    internal string SelfTestGrips()
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { Chrome: { } chrome } t) return "nessuno (in questa pagina i riquadri non si spostano)";
        var lines = t.Panel.Lines;
        var (heights, widths) = chrome.GripCount;
        var wanted = lines.Where(l => !l.Wrapped).Sum(l => Math.Max(0, l.Cards.Count - 1));
        var text = $"{heights} sotto le righe (righe a schermo {lines.Count}), {widths} fra riquadri (attesi {wanted})" +
                   (heights != lines.Count || widths != wanted ? " NON TORNA" : "");
        if (lines.Count == 0) return text;

        var first = lines[0];
        var high = SelfTestDragGrip(t, $"h:{first.Row}:{first.Line}", new Vector(0, 40), cancel: false);
        var now = t.Panel.Lines.FirstOrDefault(l => l.Row == first.Row && l.Line == first.Line).Height;
        text += $" · bordo sotto la prima riga 40 px più giù: altezza da {first.Height:0} a {now:0}{(Math.Abs(now - first.Height - 40) > 1.5 ? " NON TORNA" : "")} ({high}){SelfTestPageHeight(t)}";

        var pair = t.Panel.Lines.FirstOrDefault(l => !l.Wrapped && l.Cards.Count > 1);
        if (pair.Cards is null) return text + " · nessuna riga con due riquadri affiancati";
        string Widths() => string.Join("+", pair.Cards.Select(k => t.Panel.RectOf(k) is { } r ? r.Width.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : "?"));
        var w0 = Widths();
        var wide = SelfTestDragGrip(t, "w:" + pair.Cards[0], new Vector(60, 0), cancel: false);
        var w1 = Widths();
        var weights = RowLayout.RowOf(t.Rows, pair.Cards[0]) is >= 0 and var row && t.Rows[row].Weights is { } w
            ? string.Join(":", w.Select(v => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture))) : "uguali";
        var back = SelfTestDragGrip(t, "w:" + pair.Cards[0], new Vector(-90, 0), cancel: true);
        var w2 = Widths();
        return text + $" · bordo fra «{pair.Cards[0]}» e «{pair.Cards[1]}» 60 px più a destra: larghezze da {w0} a {w1}{(w1 == w0 ? " NIENTE DI CAMBIATO" : "")}, " +
               $"proporzioni {weights} ({wide}) · lo stesso bordo 90 px più a sinistra e poi Esc: {w2}{(w2 == w1 ? " (com'era: bene)" : " NON È TORNATO")} ({back})";
    }

    /// <summary>
    /// Allunga la prima riga e poi l'accorcia, e dice quanto sono alti ogni volta il riquadro e quello che contiene
    /// (tabelle, grafo): il contenuto deve seguire il bordo.
    /// </summary>
    internal string SelfTestStretch(double by)
    {
        if (_rowsTargets.FirstOrDefault() is not { } t || t.Panel.Lines.Count == 0) return "NESSUNA RIGA";
        var first = t.Panel.Lines[0];
        var how = SelfTestDragGrip(t, $"h:{first.Row}:{first.Line}", new Vector(0, by), cancel: false);
        var line = t.Panel.Lines[0];
        var inside = PageEditor.Descendants(t.Panel).OfType<FrameworkElement>()
            .Where(e => e.IsVisible && e is DataGrid or FullHeightScroll)
            .Select(e => $"{e.GetType().Name} {e.ActualHeight:0}" + (e is FullHeightScroll s ? $" (grafo {s.ExtentHeight:0}{(s.ScrollableHeight > 0.5 ? ", scorre" : "")})" : ""));
        return $"bordo di {by:0} px: riga da {first.Height:0} a {line.Height:0} ({how}), dentro {string.Join(", ", inside)}{SelfTestPageHeight(t)}";
    }

    /// <summary>
    /// Trascina un bordo per la via del mouse: gli eventi sono quelli veri del bordo, il punto del mouse lo dà il collaudo.
    /// In due passi, come un mouse che si muove: al secondo la riga ha già cambiato misura sotto di lui.
    /// </summary>
    private string SelfTestDragGrip(RowsTarget t, string key, Vector by, bool cancel)
    {
        if (t.Chrome is not { } chrome || chrome.GripOf(key) is not { } found) return $"BORDO {key} NON TROVATO";
        var (grip, place) = found;
        var start = new Point(place.X + place.Width / 2, place.Y + place.Height / 2);
        try
        {
            chrome.PointerForTest = start;
            grip.RaiseEvent(new DragStartedEventArgs(0, 0));
            chrome.PointerForTest = start + by / 2;
            grip.RaiseEvent(new DragDeltaEventArgs(by.X / 2, by.Y / 2));
            t.Panel.UpdateLayout();
            chrome.PointerForTest = start + by;
            grip.RaiseEvent(new DragDeltaEventArgs(by.X / 2, by.Y / 2));
            t.Panel.UpdateLayout();
            grip.RaiseEvent(new DragCompletedEventArgs(by.X, by.Y, cancel));
        }
        finally { chrome.PointerForTest = null; }
        SelfTestSettle();
        return cancel ? "lasciato con Esc" : "lasciato";
    }

    /// <summary>
    /// Le voci del menu di un riquadro che cambiano la pagina, premute davvero. Prima i due bordi danno alla prima riga
    /// di due riquadri misure scelte a mano; poi «Larghezze uguali nella riga» e «Altezza automatica per la riga» le
    /// tolgono, e «Sposta a destra» scambia il riquadro con il vicino. Dopo ogni voce dice come stanno le righe e dov'è
    /// la tastiera (deve restare sul riquadro del menu).
    /// </summary>
    internal List<string> SelfTestCardMenu()
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { } t) return ["nessuna riga"];
        var pair = t.Panel.Lines.FirstOrDefault(l => !l.Wrapped && l.Cards.Count > 1);
        if (pair.Cards is null) return ["nessuna riga con due riquadri affiancati"];
        var key = pair.Cards[0];
        SelfTestDragGrip(t, "w:" + key, new Vector(60, 0), cancel: false);
        if (_rowsTargets.FirstOrDefault() is { } again) SelfTestDragGrip(again, $"h:{pair.Row}:{pair.Line}", new Vector(0, 40), cancel: false);

        LayoutRow? Row() => _rowsTargets.FirstOrDefault() is { } now && RowLayout.RowOf(now.Rows, key) is >= 0 and var at ? now.Rows[at] : null;
        var chosen = Row();
        var said = new List<string>
        {
            $"«{key}», con le misure scelte a mano: {(_rowsTargets.FirstOrDefault() is { } first ? RowsText(first.Rows) : "RIGHE SPARITE")}" +
            (chosen is { Weights: not null, Height: not null } ? "" : " (LE MISURE NON SONO ENTRATE)"),
        };
        void Press(string header, Func<LayoutRow, bool> done, string failed)
        {
            if (SelfTestCard(key) is not { } card) { said.Add($"«{header}»: «{key}» SENZA CORNICE"); return; }
            var item = RegionMenu(card).OfType<MenuItem>().FirstOrDefault(i => i.Header as string == header);
            if (item is null) { said.Add($"VOCE «{header}» NON TROVATA"); return; }
            if (!item.IsEnabled) { said.Add($"«{header}»: SPENTA"); return; }
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            SelfTestSettle();
            var row = Row();
            said.Add($"«{header}»: {(_rowsTargets.FirstOrDefault() is { } now ? RowsText(now.Rows) : "RIGHE SPARITE")}" +
                     (row is not null && done(row) ? "" : " " + failed) + $" · tastiera su {SelfTestName(Keyboard.FocusedElement)}");
        }
        Press("Larghezze uguali nella riga", r => r.Weights is null, "(LE LARGHEZZE SONO RIMASTE)");
        Press("Altezza automatica per la riga", r => r.Height is null, "(L'ALTEZZA È RIMASTA)");
        Press("Sposta a destra", r => r.Cards.IndexOf(key) > 0, "(NON SI È SPOSTATO)");
        return said;
    }

    /// <summary>Quanti bordi da trascinare ci sono adesso, per le prove che cambiano la larghezza della finestra.</summary>
    internal string SelfTestGripCount()
    {
        SelfTestSettle();
        if (_rowsTargets.FirstOrDefault() is not { Chrome: { } chrome } t) return "nessun bordo";
        var (heights, widths) = chrome.GripCount;
        var lines = t.Panel.Lines;
        return $"righe a schermo {lines.Count} (andate a capo {lines.Count(l => l.Wrapped)}), bordi {heights} sotto le righe e {widths} fra riquadri";
    }

    /// <summary>
    /// «Personalizza» con la tastiera, sulla pagina aperta: si apre per la via della scorciatoia, poi Alt con le frecce
    /// sposta il riquadro scelto, la freccia da sola passa al vicino, Canc nasconde, Tab fa il giro, Esc lascia un
    /// trascinamento a metà. Scrive una riga per mossa; <paramref name="photo"/> fotografa i momenti che contano. Alla
    /// fine annulla tutto.
    /// </summary>
    internal List<string> SelfTestKeyboard(Action<string> photo)
    {
        var said = new List<string>();
        if (_editing) FinishEdit(save: false);
        Activate();
        ToggleEditMode(byKeyboard: true);
        SelfTestSettle();
        if (!_editing) return ["la modalità non si è aperta"];
        try
        {
            var order = CardOrder();
            var focused = Keyboard.FocusedElement as RegionAdorner;
            said.Add($"aperta con la scorciatoia: riquadri nell'ordine {string.Join(", ", order.Select(c => c.Region.Key))}; tastiera su {SelfTestName(Keyboard.FocusedElement)}" +
                     (order.Count > 0 && ReferenceEquals(focused, order[0]) ? " (il primo: bene)" : " (NON SUL PRIMO RIQUADRO)") +
                     $"; finestra attiva {(IsActive ? "sì" : "no")}");
            if (order.Count == 0) return said;
            var key = order[0].Region.Key;
            if (focused is null) order[0].Focus(); // senza una scrivania attiva la tastiera non arriva da sola: il resto si prova lo stesso
            photo("1-aperta-con-la-scorciatoia");

            // Il riquadro si ritrova per nome a ogni mossa: dopo Canc e dopo certe mosse le cornici si rifanno.
            string Press(Key pressed, ModifierKeys with, string what)
            {
                var card = Keyboard.FocusedElement as RegionAdorner ?? SelfTestCard(key);
                var before = SelfTestEditRows();
                var taken = EditKey(pressed, with, card);
                SelfTestSettle();
                var after = SelfTestEditRows();
                var again = SelfTestCard(key);
                return $"{what}: {(taken ? "" : "TASTO NON PRESO, ")}{(after == before ? "righe uguali" : after)}" +
                       (again is null ? "" : $" · «{key}» {AutomationProperties.GetItemStatus(again)}") + $" · tastiera su {SelfTestName(Keyboard.FocusedElement)}";
            }
            said.Add(Press(Key.Right, ModifierKeys.Alt, "Alt+destra"));
            said.Add(Press(Key.Down, ModifierKeys.Alt, "Alt+giù"));
            said.Add(Press(Key.Down, ModifierKeys.Alt, "Alt+giù di nuovo"));
            photo("2-spostato-con-alt-e-le-frecce");
            said.Add(Press(Key.Up, ModifierKeys.Alt, "Alt+su"));
            said.Add(Press(Key.Left, ModifierKeys.Alt, "Alt+sinistra"));
            said.Add(Press(Key.Left, ModifierKeys.Alt, "Alt+sinistra di nuovo"));
            said.Add(Press(Key.Down, ModifierKeys.None, "freccia giù da sola"));
            said.Add(Press(Key.Right, ModifierKeys.None, "freccia destra da sola"));

            // Canc: il riquadro scelto va nella lista dei nascosti e la tastiera passa al vicino.
            var chosen = (Keyboard.FocusedElement as RegionAdorner ?? SelfTestCard(key))?.Region.Key ?? key;
            key = chosen;
            said.Add(Press(Key.Delete, ModifierKeys.None, $"Canc su «{chosen}»") + $" · a schermo {(SelfTestCard(chosen) is null ? "non più" : "ANCORA")} · {SelfTestCardsAccounted()}");
            photo("3-nascosto-con-canc");

            // Tab: prima i riquadri come si leggono, poi la lista dei nascosti, poi i pulsanti della barra.
            order = CardOrder();
            if (order.Count > 0) order[0].Focus();
            var tab = new List<string> { SelfTestName(Keyboard.FocusedElement) };
            var hiddenButtons = _hiddenStripItems?.Children.OfType<ButtonBase>().Count() ?? 0;
            for (var i = 0; i < order.Count + hiddenButtons + 5 && Keyboard.FocusedElement is UIElement at; i++)
            {
                if (!at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) { tab.Add("(fermo)"); break; }
                tab.Add(SelfTestName(Keyboard.FocusedElement));
            }
            said.Add("Tab dal primo riquadro: " + string.Join(" → ", tab));
            var wantedOrder = order.Select(c => SelfTestName(c)).ToList();
            said.Add("  attesi per primi i riquadri " + string.Join(", ", order.Select(c => c.Region.Key)) + ": " +
                     (tab.Take(wantedOrder.Count).SequenceEqual(wantedOrder) ? "sì" : "NO") +
                     $"; poi {hiddenButtons} pulsanti «Rimetti…» e la barra (Righe delle tabelle dove c'è, Ripristina la pagina, Annulla, Fine)");

            // Esc a metà di un trascinamento.
            said.Add("trascinamento lasciato con Esc: " + SelfTestDragHold(beside: true) + " · " + SelfTestDragRelease(commit: false));

            // Uscendo con la tastiera su un riquadro, la tastiera torna sul pulsante «Personalizza».
            order = CardOrder();
            if (order.Count > 0) order[0].Focus();
            var onCard = Keyboard.FocusedElement is RegionAdorner;
            FinishEdit(save: false);
            SelfTestSettle();
            said.Add($"Annulla con la tastiera su un riquadro ({(onCard ? "sì" : "no")}): tastiera su {SelfTestName(Keyboard.FocusedElement)}" +
                     (ReferenceEquals(Keyboard.FocusedElement, CustomizeButton) ? " (il pulsante «Personalizza»: bene)" : onCard ? " (NON SUL PULSANTE)" : ""));
        }
        finally
        {
            if (_editing) FinishEdit(save: false);
        }
        return said;
    }

    internal void SelfTestFinish(bool save) => FinishEdit(save);

    /// <summary>
    /// Grafici della pagina aperta con sopra il suggerimento di un loro contenitore (riquadro, scheda, pagina): passando
    /// sul grafico ne coprirebbe una parte. Dice quanti grafici ha guardato e quali non vanno.
    /// </summary>
    internal (int Charts, List<string> Covered) SelfTestChartTips()
    {
        var covered = new List<string>();
        var charts = 0;
        if (CurrentPage() is not { } page) return (0, covered);
        foreach (var chart in PageEditor.Descendants(page).OfType<FrameworkElement>()
                     .Where(e => e.IsVisible && e.GetType().Name.EndsWith("Chart", StringComparison.Ordinal)))
        {
            charts++;
            for (var d = VisualTreeHelper.GetParent(chart); d is not null && !ReferenceEquals(d, PagesHost); d = VisualTreeHelper.GetParent(d))
            {
                if (d is not FrameworkElement { ToolTip: { } tip } owner) continue;
                var text = (tip as string ?? tip.ToString() ?? "").ReplaceLineEndings(" ");
                covered.Add($"{chart.GetType().Name} sotto {owner.GetType().Name} «{(text.Length <= 50 ? text : text[..49] + "…")}»");
                break;
            }
        }
        return (charts, covered);
    }

    /// <summary>
    /// «Righe delle tabelle» nella barra di «Personalizza», sulla pagina aperta: sceglie le righe compatte, salva, poi
    /// ripristina la pagina. Dice se il pulsante c'era e che altezza minima avevano le righe a ogni passo.
    /// </summary>
    internal string SelfTestRowSpacing()
    {
        if (CurrentNav() is not { } nav || CurrentPage() is not { } page) return "nessuna pagina";
        var table = PageEditor.Descendants(page).OfType<DataGrid>().FirstOrDefault();
        if (table is null) return "la pagina non ha tabelle";
        var before = table.MinRowHeight;
        StartEdit();
        var button = _editDensityButton is { IsVisible: true };
        SetEditDensity("tight");
        var during = table.MinRowHeight;
        FinishEdit(save: true);
        var saved = _settings.PageEdits.GetValueOrDefault(nav)?.Density;
        var after = table.MinRowHeight;
        SelfTestReset();
        var kept = _settings.PageEdits.GetValueOrDefault(nav)?.Density;
        return $"pulsante nella barra {(button ? "sì" : "NO")}, righe da {before:0} a {during:0} px, salvate «{saved ?? "-"}» ({after:0} px), " +
               $"dopo «Ripristina la pagina» «{kept ?? "-"}» ({table.MinRowHeight:0} px)";
    }

    /// <summary>
    /// Apre il menu del tasto destro di un elemento per la via vera, quella del tasto Menu della tastiera: l'evento parte
    /// dall'elemento, risale la finestra e si apre il menu del primo elemento che ne ha uno. Se la tastiera finta non
    /// basta, ripiega sull'evento lanciato a mano. Dice anche per quale via il menu si è aperto.
    /// </summary>
    internal static (ContextMenu? Menu, string How) SelfTestOpenMenu(UIElement target)
    {
        foreach (var open in SelfTestOpenMenus()) open.IsOpen = false;
        if (PresentationSource.FromVisual(target) is { } source)
        {
            InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Apps) { RoutedEvent = Keyboard.KeyUpEvent, Source = target });
            if (SelfTestOpenMenus().FirstOrDefault() is { } byKey) return (byKey, "tasto Menu");
        }
        var constructor = typeof(ContextMenuEventArgs).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(object), typeof(bool), typeof(double), typeof(double)], null);
        if (constructor?.Invoke([target, true, -1.0, -1.0]) is not ContextMenuEventArgs args) return (null, "evento non disponibile");
        target.RaiseEvent(args);
        if (SelfTestOpenMenus().FirstOrDefault() is { } own) return (own, "evento");
        if (args.Handled) return (null, "evento gestito senza menu");
        for (DependencyObject? d = target; d is not null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
        {
            if (d is not FrameworkElement { ContextMenu: { } menu } owner) continue;
            menu.PlacementTarget = owner;
            menu.Placement = PlacementMode.Center;
            menu.IsOpen = true;
            return (menu, "evento");
        }
        return (null, "nessun menu");
    }

    /// <summary>I menu del tasto destro aperti in questo momento (ognuno sta in una finestrella sua).</summary>
    internal static List<ContextMenu> SelfTestOpenMenus()
    {
        var found = new List<ContextMenu>();
        foreach (PresentationSource source in PresentationSource.CurrentSources)
            if (source.RootVisual is { } root && PageEditor.Descendants(root).OfType<ContextMenu>().FirstOrDefault() is { IsOpen: true } menu)
                found.Add(menu);
        return found;
    }

    /// <summary>Le righe di un menu come le legge chi lo apre: «›» per i sottomenu, tra parentesi le voci spente.</summary>
    internal static List<string> SelfTestMenuLines(ItemsControl menu) =>
        menu.Items.Cast<object>().Select(item => item switch
        {
            Separator => "—",
            MenuItem m => (m.Header as string ?? m.Header?.ToString() ?? "?") + (m.HasItems ? " ›" : "") +
                          (m.InputGestureText.Length > 0 ? $" [{m.InputGestureText}]" : "") + (m.IsEnabled ? "" : " (spenta)"),
            _ => item.GetType().Name,
        }).ToList();

    /// <summary>
    /// La prima cella a schermo di una tabella con righe, nella pagina aperta: da lì parte il tasto destro di una riga.
    /// La riga viene scelta, come fa il tasto destro del mouse prima di aprire il menu.
    /// </summary>
    internal DataGridCell? SelfTestFirstCell()
    {
        if (CurrentPage() is not { } page) return null;
        foreach (var grid in PageEditor.Descendants(page).OfType<DataGrid>().Where(g => g.IsVisible && g.Items.Count > 0))
        {
            grid.BringIntoView();
            grid.UpdateLayout();
            grid.ScrollIntoView(grid.Items[0]);
            grid.UpdateLayout();
            if (grid.ItemContainerGenerator.ContainerFromIndex(0) is not DataGridRow row ||
                PageEditor.Descendants(row).OfType<DataGridCell>().FirstOrDefault(c => c.IsVisible) is not { } cell) continue;
            grid.SelectedItem = grid.Items[0];
            return cell;
        }
        return null;
    }

    /// <summary>Gli elementi di un tipo che in questo momento sono a schermo nella finestra, nell'ordine dell'albero visivo.</summary>
    internal List<T> SelfTestVisible<T>() where T : FrameworkElement
    {
        var found = new List<T>();
        void Walk(DependencyObject node)
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is UIElement { IsVisible: false }) continue;
                if (child is T match) found.Add(match);
                Walk(child);
            }
        }
        Walk(this);
        return found;
    }

    /// <summary>Per le foto di Impostazioni: scorre la sezione aperta fino in fondo. False se sta tutta nella finestra.</summary>
    internal bool SelfTestScrollSettingsToEnd() => (SettingsPage.Content as SettingsView)?.SelfTestScrollToEnd() == true;

    internal void SelfTestReset()
    {
        StartEdit();
        ResetEditedPage();
        FinishEdit(save: true);
    }
}
