using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using IntExt.Core;

namespace IntExt.App;

/// <summary>
/// Collaudo di La mia pagina in «Personalizza», per «--self-test-layout»: le stesse vie di chi usa l'app (il pulsante, il
/// trascinamento, i bordi, la tastiera, i menu, la lista dei riquadri tolti), con il mouse dato dal collaudo. Come nel
/// resto del collaudo, una parola in maiuscolo in una riga vuol dire che qualcosa non va.
/// </summary>
public partial class MainWindow
{
    private MyPageView? _selfTestMy;

    /// <summary>La mia pagina, anche mentre sta in una finestra a parte.</summary>
    private MyPageView? SelfTestMy => _selfTestMy = MyPagePage.Content as MyPageView ?? _selfTestMy;

    private static string SelfTestTileTitles(MyPageView my) => string.Join(", ", my.EditTiles().Select(t => t.Title));

    /// <summary>Riquadri, colonne, altezze scelte e righe, senza i pixel a schermo (quelli cambiano con il contenuto): per i confronti prima e dopo.</summary>
    private static string SelfTestTilePlaces(MyPageView my) => PixelSize().Replace(my.EditReport(), "");

    private static Dictionary<string, FrameworkElement> SelfTestTileFrames(MyPageView my) => my.EditRegions().ToDictionary(r => r.Key, r => r.Element);

    /// <summary>Dopo una mossa i riquadri devono essere gli stessi elementi di prima, con le loro cornici: la pagina non si ricostruisce.</summary>
    private string SelfTestSameTiles(MyPageView my, Dictionary<string, FrameworkElement> before)
    {
        SelfTestSettle();
        var now = SelfTestTileFrames(my);
        var same = now.Count == before.Count && now.All(p => before.TryGetValue(p.Key, out var was) && ReferenceEquals(was, p.Value));
        var framed = now.Keys.All(k => SelfTestCard(k) is not null);
        return (same ? "riquadri gli stessi di prima" : "RIQUADRI RICOSTRUITI") + (framed ? "" : ", CORNICI MANCANTI");
    }

    /// <summary>Il posto di un riquadro personale nella griglia della pagina.</summary>
    private static Rect? SelfTestTileBox(MyPageView my, string key) =>
        my.EditRegions().FirstOrDefault(r => r.Key == key) is { } region
            ? new Rect(region.Element.TranslatePoint(new Point(), my.EditGrid), region.Element.RenderSize) : null;

    private static string Px(double value) => value.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>
    /// Dove sta il pulsante «Personalizza» adesso, e quanto è alta la riga delle schede sopra la pagina. Con
    /// <paramref name="inPage"/> e <paramref name="enabled"/> dice anche se è dove e come ci si aspetta.
    /// </summary>
    internal string SelfTestButtonPlace(bool? inPage = null, bool? enabled = null)
    {
        SelfTestSettle();
        var page = IsOrInside(CustomizeButton, PagesHost);
        var tabs = IsOrInside(CustomizeButton, TabBar);
        var where = page ? "nella pagina" : tabs ? "nella riga delle schede" : "FUORI DALLA FINESTRA";
        if (inPage is { } wanted && wanted != page) where += wanted ? " (ATTESO NELLA PAGINA)" : " (ATTESO NELLA RIGA DELLE SCHEDE)";
        var on = CustomizeButton.IsEnabled ? "acceso" : "spento";
        if (enabled is { } lit && lit != CustomizeButton.IsEnabled) on += lit ? " (ATTESO ACCESO)" : " (ATTESO SPENTO)";
        var at = "";
        if (CustomizeButton.IsVisible && Content is FrameworkElement root)
        {
            var corner = CustomizeButton.TranslatePoint(new Point(), root);
            at = $", a {Px(root.ActualWidth - corner.X - CustomizeButton.ActualWidth)} px dal bordo destro e {Px(corner.Y)} dall'alto";
        }
        return $"{where}, {(CustomizeButton.IsVisible ? "a schermo" : "non a schermo")}, {on}{at}; riga delle schede alta {Px(TabBar.ActualHeight)}";
    }

    /// <summary>
    /// La mia pagina com'è adesso: riquadri, pulsanti «⋯», cornici e bordi. Fuori da «Personalizza» deve stare ferma (niente
    /// cornici né bordi, un «⋯» per riquadro); dentro, ogni riquadro ha la sua cornice e i suoi due bordi, e i «⋯» non ci sono.
    /// </summary>
    internal string SelfTestTiles()
    {
        if (SelfTestMy is not { } my) return "LA MIA PAGINA NON C'È";
        SelfTestSettle();
        var tiles = my.EditTileCount;
        var more = PageEditor.Descendants(my).OfType<Button>().Count(b => b.IsVisible && b.Content as string == "⋯");
        var frames = _editAdorners.Count(a => a.Adorner is RegionAdorner);
        var (widths, heights) = my.EditGripCount;
        var text = $"riquadri {tiles}, pulsanti «⋯» a schermo {more}, cornici {frames}, bordi {widths} a destra e {heights} sotto";
        if (!_editing)
            return text + (more == tiles && frames == 0 && widths + heights == 0 ? " (pagina ferma: bene)" : " (FUORI DA «PERSONALIZZA» DOVEVA ESSERE FERMA)");
        return text + (more == 0 && frames == tiles && widths == tiles && heights == tiles ? "" : " (NON TORNA)") + " · " + SelfTestEditBar();
    }

    /// <summary>La barra di «Personalizza» e la lista in basso, come si leggono adesso.</summary>
    internal string SelfTestEditBar()
    {
        if (!_editing) return "fuori da «Personalizza»";
        SelfTestSettle();
        var banner = _editBannerTitle is { } title ? string.Concat(title.Inlines.OfType<Run>().Select(r => r.Text)).Trim() : "";
        var extra = new List<string>();
        if (_editDensityButton?.IsVisible == true) extra.Add("Righe delle tabelle");
        if (_editResetButton?.IsVisible == true) extra.Add("Ripristina la pagina");
        var back = _hiddenStripItems?.Children.OfType<ButtonBase>().Select(b => b.Content as string ?? "?").ToList() ?? [];
        var strip = _hiddenStrip is { IsVisible: true }
            ? $"lista in basso «{_hiddenStripLabel?.Text}»: {(back.Count == 0 ? "vuota" : string.Join(", ", back))}"
            : "lista in basso non a schermo";
        return $"barra «{banner}», pulsanti oltre ad Annulla e Fine: {(extra.Count == 0 ? "nessuno" : string.Join(", ", extra))} · {strip}";
    }

    /// <summary>Le voci di prima («Dimensione», «Sposta prima», «Sposta dopo») non devono esserci; la riga di «Personalizza» una volta sola, o mai.</summary>
    private static string SelfTestTileMenuCheck(List<string> lines, bool customize)
    {
        var old = lines.Where(l => l.StartsWith("Dimensione", StringComparison.Ordinal) || l.StartsWith("Sposta ", StringComparison.Ordinal)).ToList();
        var count = lines.Count(l => l.StartsWith(CustomizeHeader, StringComparison.Ordinal));
        return (old.Count == 0 ? "senza «Dimensione» e «Sposta»: bene" : "VOCI DI PRIMA ANCORA LÌ: " + string.Join(", ", old)) +
               (count == (customize ? 1 : 0)
                   ? customize ? $", «{CustomizeHeader}» una volta" : $", senza «{CustomizeHeader}»: bene"
                   : $", «{CustomizeHeader}» {count} VOLTE (ATTESE {(customize ? 1 : 0)})");
    }

    /// <summary>
    /// Il menu del primo riquadro personale fuori da «Personalizza», per le due vie: il tasto destro e il pulsante «⋯».
    /// <paramref name="customize"/>: ci si aspetta la riga «Personalizza questa pagina» (non quando la pagina sta in una
    /// finestra a parte).
    /// </summary>
    internal List<string> SelfTestTileMenus(bool customize)
    {
        if (SelfTestMy?.EditTileParts(0) is not { } parts) return ["nessun riquadro"];
        var said = new List<string>();
        var (right, how) = SelfTestOpenMenu(parts.Frame);
        if (right is null) said.Add($"tasto destro: IL MENU NON SI È APERTO ({how})");
        else
        {
            var lines = SelfTestMenuLines(right);
            right.IsOpen = false;
            said.Add($"tasto destro (via {how}): {string.Join(" | ", lines)} · {SelfTestTileMenuCheck(lines, customize)}");
        }
        foreach (var open in SelfTestOpenMenus()) open.IsOpen = false;
        if (!parts.More.IsVisible) said.Add("pulsante «⋯»: NON A SCHERMO");
        else
        {
            parts.More.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if (SelfTestOpenMenus().FirstOrDefault() is not { } menu) said.Add("pulsante «⋯»: IL MENU NON SI È APERTO");
            else
            {
                var lines = SelfTestMenuLines(menu);
                menu.IsOpen = false;
                said.Add($"pulsante «⋯»: {string.Join(" | ", lines)} · {SelfTestTileMenuCheck(lines, customize)}");
            }
        }
        return said;
    }

    /// <summary>La cornice del primo riquadro personale (fuori da «Personalizza»): da lì si apre il suo menu per la foto.</summary>
    internal UIElement? SelfTestTileFrame() => SelfTestMy?.EditTileParts(0)?.Frame;

    /// <summary>
    /// Comincia a trascinare l'ultimo riquadro personale e si ferma sulla metà destra del primo, per la foto: la linea deve
    /// stare nello spazio fra il primo e il secondo, alta quanto la riga.
    /// </summary>
    internal string SelfTestTileDragHold()
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return "fuori da «Personalizza»";
        SelfTestSettle();
        var tiles = my.EditTiles();
        if (tiles.Count < 3) return "meno di tre riquadri";
        if (SelfTestCard(tiles[^1].Key) is not { } card) return $"«{tiles[^1].Title}» SENZA CORNICE";
        if (SelfTestTileBox(my, tiles[0].Key) is not { } first) return "primo riquadro senza posto";
        BeginRegionDrag(card);
        MoveRegionDrag(my.EditGrid.PointToScreen(new Point(first.Right - first.Width / 4, first.Top + first.Height / 2)));
        UpdateLayout();
        var mark = my.EditMark;
        var between = mark is { } m && m.Width < m.Height && Math.Abs(m.X + m.Width / 2 - (first.Right + MyPageView.Gap / 2)) <= 1.5;
        return $"«{tiles[^1].Title}» portato sulla metà destra di «{tiles[0].Title}»: {MarkText(mark)}" +
               (between ? " (fra il primo e il secondo: bene)" : " (ATTESA FRA IL PRIMO E IL SECONDO)");
    }

    /// <summary>Lascia il riquadro che si stava trascinando, oppure lo riporta indietro con Esc. Dice l'ordine dopo.</summary>
    internal string SelfTestTileDragRelease(bool commit)
    {
        if (SelfTestMy is not { } my) return "LA MIA PAGINA NON C'È";
        var dragging = _dragFrom is not null;
        var before = SelfTestTileTitles(my);
        var frames = SelfTestTileFrames(my);
        var taken = commit || EditKey(Key.Escape, ModifierKeys.None, null);
        if (commit) EndRegionDrag(commit: true);
        SelfTestSettle();
        var after = SelfTestTileTitles(my);
        var line = my.EditMark is null ? "linea sparita" : "LINEA RIMASTA";
        if (!dragging) return "non si stava trascinando niente";
        return commit
            ? $"lasciato: {(after == before ? "ORDINE UGUALE A PRIMA" : after)} · {line} · {SelfTestSameTiles(my, frames)} · " +
              $"elenco della pagina nello stesso ordine {(my.EditOrderSaved ? "sì" : "NO")}"
            : $"Esc {(taken ? "preso" : "NON PRESO")}, trascinamento {(_dragFrom is null ? "finito" : "ANCORA IN CORSO")}, " +
              $"ordine {(after == before ? "uguale a prima" : "CAMBIATO: " + after)} · {line}";
    }

    /// <summary>Trascina un riquadro personale per la via del mouse fino a un punto della griglia e lo lascia. Dice dov'era la linea.</summary>
    private string SelfTestTileDrag(MyPageView my, string key, Point at, bool commit = true)
    {
        SelfTestSettle();
        if (SelfTestCard(key) is not { } card) return $"«{key}» SENZA CORNICE";
        BeginRegionDrag(card);
        MoveRegionDrag(my.EditGrid.PointToScreen(at));
        UpdateLayout();
        var mark = MarkText(my.EditMark);
        if (commit) EndRegionDrag(commit: true);
        else EditKey(Key.Escape, ModifierKeys.None, null);
        SelfTestSettle();
        return mark + (my.EditMark is null ? "" : " (LINEA RIMASTA)");
    }

    /// <summary>
    /// Altre mosse col mouse: un riquadro lasciato su se stesso (nessuna linea, niente cambia), il primo portato in fondo
    /// alla pagina, sotto l'ultima riga, e un trascinamento lasciato con Esc.
    /// </summary>
    internal List<string> SelfTestTileMoves()
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return ["fuori da «Personalizza»"];
        SelfTestSettle();
        var said = new List<string>();
        var tiles = my.EditTiles();
        if (tiles.Count < 3) return ["meno di tre riquadri"];

        var second = tiles[1];
        var before = SelfTestTileTitles(my);
        if (SelfTestTileBox(my, second.Key) is { } own)
        {
            var mark = SelfTestTileDrag(my, second.Key, new Point(own.Left + own.Width / 4, own.Top + own.Height / 2));
            said.Add($"«{second.Title}» lasciato su se stesso: {mark}{(mark == "nessuna linea" ? "" : " (ATTESA NESSUNA LINEA)")}, " +
                     $"ordine {(SelfTestTileTitles(my) == before ? "uguale a prima" : "CAMBIATO: " + SelfTestTileTitles(my))}");
        }

        var first = my.EditTiles()[0];
        var frames = SelfTestTileFrames(my);
        var boxes = my.EditTiles().Select(t => SelfTestTileBox(my, t.Key)).OfType<Rect>().ToList();
        var end = new Point(my.EditGrid.ActualWidth - 6, boxes.Max(b => b.Bottom) + 30);
        var toEnd = SelfTestTileDrag(my, first.Key, end);
        var now = my.EditTiles();
        said.Add($"«{first.Title}» lasciato in fondo alla pagina, sotto l'ultima riga: {toEnd}; ordine: {SelfTestTileTitles(my)}" +
                 (now.Count > 0 && now[^1].Key == first.Key ? " (ultimo: bene)" : " (NON È L'ULTIMO)") + $" · {SelfTestSameTiles(my, frames)} · {my.EditReport()}");

        before = SelfTestTileTitles(my);
        var last = my.EditTiles()[^1];
        if (SelfTestTileBox(my, my.EditTiles()[0].Key) is { } target)
        {
            var mark = SelfTestTileDrag(my, last.Key, new Point(target.Left + target.Width / 4, target.Top + target.Height / 2), commit: false);
            said.Add($"«{last.Title}» portato sulla metà sinistra del primo e lasciato con Esc: {mark}{(mark == "nessuna linea" ? " (ATTESA UNA LINEA)" : "")}, " +
                     $"ordine {(SelfTestTileTitles(my) == before ? "uguale a prima" : "CAMBIATO: " + SelfTestTileTitles(my))}, " +
                     $"trascinamento {(_dragFrom is null ? "finito" : "ANCORA IN CORSO")}");
        }
        return said;
    }

    /// <summary>
    /// Trascina un bordo di un riquadro personale per la via del mouse: gli eventi sono quelli veri del bordo, il punto del
    /// mouse lo dà il collaudo. In due passi, come un mouse che si muove: al secondo il riquadro ha già cambiato misura.
    /// </summary>
    private string SelfTestTileGrip(MyPageView my, string name, Vector by, bool cancel, bool move = true)
    {
        if (my.EditGrip(name) is not { } found) return $"BORDO {name} NON TROVATO";
        var (grip, place) = found;
        var start = new Point(place.X + place.Width / 2, place.Y + place.Height / 2);
        try
        {
            my.EditPointer = start;
            grip.RaiseEvent(new DragStartedEventArgs(0, 0));
            if (move)
            {
                my.EditPointer = start + by / 2;
                grip.RaiseEvent(new DragDeltaEventArgs(by.X / 2, by.Y / 2));
                my.EditGrid.UpdateLayout();
                my.EditPointer = start + by;
                grip.RaiseEvent(new DragDeltaEventArgs(by.X / 2, by.Y / 2));
                my.EditGrid.UpdateLayout();
            }
            grip.RaiseEvent(new DragCompletedEventArgs(move ? by.X : 0, move ? by.Y : 0, cancel));
        }
        finally { my.EditPointer = null; }
        SelfTestSettle();
        return cancel ? "lasciato con Esc" : "lasciato";
    }

    /// <summary>
    /// I due bordi del primo riquadro personale. Quello a destra: due colonne più largo, poi più stretto e lasciato con Esc
    /// (deve restare com'era), poi tutto a sinistra (non scende sotto le due colonne) e tutto a destra (non esce dalla riga).
    /// Quello sotto: 60 pixel più alto, poi più basso e lasciato con Esc, un clic senza trascinare (non cambia niente) e il
    /// doppio clic, che ridà l'altezza automatica. A ogni mossa i riquadri devono restare gli stessi.
    /// </summary>
    internal List<string> SelfTestTileGrips()
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return ["fuori da «Personalizza»"];
        SelfTestSettle();
        var tiles = my.EditTiles();
        if (tiles.Count == 0) return ["nessun riquadro"];
        var (key, title) = tiles[0];
        if (my.EditSize(key) is not { } start) return ["primo riquadro senza misure"];
        var said = new List<string>();
        var frames = SelfTestTileFrames(my);
        var column = my.EditGrid.ActualWidth / TileFlow.Columns;
        int Span() => my.EditSize(key)?.Span ?? -1;
        double Chosen() => my.EditSize(key)?.Height ?? -1;
        double Shown() => my.EditSize(key)?.Shown.Height ?? -1;

        var how = SelfTestTileGrip(my, "w:" + key, new Vector(column * 2, 0), cancel: false);
        var wide = Span();
        said.Add($"bordo a destra di «{title}», due colonne più in là: da {start.Span} a {wide} colonne su 12" +
                 (wide == Math.Min(TileFlow.Columns, start.Span + 2) ? "" : " NON TORNA") + $" ({how}) · {SelfTestSameTiles(my, frames)} · {my.EditReport()}");
        var report = SelfTestTilePlaces(my);
        how = SelfTestTileGrip(my, "w:" + key, new Vector(-column * 3, 0), cancel: true);
        said.Add($"lo stesso bordo tre colonne più a sinistra e poi Esc: {Span()} colonne" +
                 (Span() == wide && SelfTestTilePlaces(my) == report ? " (com'era: bene)" : " NON È TORNATO: " + my.EditReport()) + $" ({how})");
        SelfTestTileGrip(my, "w:" + key, new Vector(-4000, 0), cancel: false);
        var narrow = Span();
        SelfTestTileGrip(my, "w:" + key, new Vector(8000, 0), cancel: false);
        var widest = Span();
        said.Add($"tutto a sinistra: {narrow} colonne{(narrow == TileFlow.MinSpan ? " (il minimo: bene)" : " (ATTESE " + TileFlow.MinSpan + ")")}; " +
                 $"tutto a destra: {widest} colonne{(widest == TileFlow.Columns ? " (tutta la riga: bene)" : " (ATTESE " + TileFlow.Columns + ")")} · {SelfTestSameTiles(my, frames)}");
        SelfTestTileGrip(my, "w:" + key, new Vector(-column * (widest - start.Span), 0), cancel: false);
        said.Add($"riportato a {Span()} colonne{(Span() == start.Span ? "" : " (ATTESE " + start.Span + ")")}: {my.EditReport()}");

        var tall = Shown();
        how = SelfTestTileGrip(my, "h:" + key, new Vector(0, 60), cancel: false);
        var chosen = Chosen();
        said.Add($"bordo sotto «{title}», 60 px più giù: altezza da automatica ({Px(tall)}) a {Px(chosen)}, a schermo {Px(Shown())}" +
                 (Math.Abs(chosen - tall - 60) <= 1.5 && Math.Abs(Shown() - chosen) <= 1.5 ? "" : " NON TORNA") + $" ({how}) · {SelfTestSameTiles(my, frames)}");
        how = SelfTestTileGrip(my, "h:" + key, new Vector(0, -40), cancel: true);
        said.Add($"lo stesso bordo 40 px più su e poi Esc: altezza {Px(Chosen())}, a schermo {Px(Shown())}" +
                 (Math.Abs(Chosen() - chosen) <= 0.5 && Math.Abs(Shown() - chosen) <= 1.5 ? " (com'era: bene)" : " NON È TORNATA") + $" ({how})");
        SelfTestTileGrip(my, "h:" + key, new Vector(), cancel: false, move: false);
        said.Add($"un clic sul bordo senza trascinare: altezza {Px(Chosen())}{(Math.Abs(Chosen() - chosen) <= 0.5 ? " (niente di cambiato: bene)" : " CAMBIATA")}");
        SelfTestTileGrip(my, "h:" + key, new Vector(0, -4000), cancel: false);
        said.Add($"tutto in su: altezza {Px(Chosen())}{(Math.Abs(Chosen() - MyPageView.MinTileHeight) <= 0.5 ? " (il minimo: bene)" : " (ATTESA " + Px(MyPageView.MinTileHeight) + ")")}");
        if (my.EditGrip("h:" + key) is { } bottom)
        {
            bottom.Grip.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
            SelfTestSettle();
            // Il contenuto può essere cresciuto di qualche pixel nel frattempo: l'errore è restare all'altezza minima di un attimo fa.
            var stuck = tall > MyPageView.MinTileHeight + 10 && Shown() <= MyPageView.MinTileHeight + 1.5;
            said.Add($"doppio clic sul bordo sotto: altezza {(Chosen() == 0 ? "automatica" : Px(Chosen()) + " (ATTESA AUTOMATICA)")}, a schermo {Px(Shown())}" +
                     (stuck ? " (È RIMASTA BASSA)" : Math.Abs(Shown() - tall) <= 1.5 ? " (come all'inizio: bene)" : $" (all'inizio {Px(tall)})") + $" · {SelfTestSameTiles(my, frames)}");
        }
        else said.Add("BORDO SOTTO NON TROVATO");
        return said;
    }

    /// <summary>
    /// Le voci del menu di un riquadro personale in «Personalizza», premute davvero: «Dimensione» (le larghezze pronte, e
    /// quella libera dopo un bordo trascinato), «Altezza automatica», «Sposta a destra». Dopo ogni voce dice com'è il
    /// riquadro e dov'è la tastiera (deve restare sul riquadro del menu).
    /// </summary>
    internal List<string> SelfTestTileMenu()
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return ["fuori da «Personalizza»"];
        SelfTestSettle();
        var tiles = my.EditTiles();
        if (tiles.Count < 2) return ["meno di due riquadri"];
        var (key, title) = tiles[0];
        var said = new List<string>();
        List<object> Menu() => SelfTestCard(key) is { } card ? RegionMenu(card) : [];
        string Lines(IEnumerable<object> items) => string.Join(" | ", items.Select(i => i switch
        {
            Separator => "—",
            MenuItem m => (m.Header as string ?? "?") + (m.HasItems ? " ›" : "") + (m.IsCheckable && m.IsChecked ? " ✓" : "") +
                          (m.InputGestureText.Length > 0 ? $" [{m.InputGestureText}]" : "") + (m.IsEnabled ? "" : " (spenta)"),
            _ => i.GetType().Name,
        }));
        MenuItem? Find(IEnumerable<object> items, string header) =>
            items.OfType<MenuItem>().FirstOrDefault(i => (i.Header as string)?.StartsWith(header, StringComparison.Ordinal) == true);
        string State() => my.EditSize(key) is { } s ? $"{s.Span} colonne, altezza {(s.Height == 0 ? "automatica" : Px(s.Height))}" : "SPARITO";
        void Press(MenuItem? item, string what, Func<bool> done)
        {
            if (item is null) { said.Add($"VOCE «{what}» NON TROVATA"); return; }
            if (!item.IsEnabled) { said.Add($"«{what}»: SPENTA"); return; }
            SelfTestCard(key)?.Focus();
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            SelfTestSettle();
            said.Add($"«{what}»: {State()}{(done() ? "" : " (NON HA FATTO NIENTE)")} · tastiera su {SelfTestName(Keyboard.FocusedElement)}");
        }

        var menu = Menu();
        said.Add($"menu di «{title}»: {Lines(menu)}");
        if (Find(menu, "Dimensione") is { } size) said.Add($"  Dimensione › {Lines(size.Items.Cast<object>())}");
        Press(Find(Find(Menu(), "Dimensione")?.Items.Cast<object>() ?? [], "Grande"), "Dimensione › Grande (metà)", () => my.EditSize(key)?.Span == 6);
        Press(Find(Find(Menu(), "Dimensione")?.Items.Cast<object>() ?? [], "Piccolo"), "Dimensione › Piccolo (un quarto)", () => my.EditSize(key)?.Span == 3);

        // Con il bordo trascinato la larghezza è libera: il menu la deve dire, accanto a quelle pronte.
        var column = my.EditGrid.ActualWidth / TileFlow.Columns;
        SelfTestTileGrip(my, "w:" + key, new Vector(column * 2, 0), cancel: false);
        var free = Find(Menu(), "Dimensione")?.Items.Cast<object>().ToList() ?? [];
        said.Add($"dopo il bordo trascinato di due colonne: {State()} · Dimensione › {Lines(free)}" +
                 (Find(free, "Libera (5 colonne su 12)") is { IsChecked: true } ? "" : " (MANCA «Libera (5 colonne su 12)» SCELTA)"));
        Press(Find(Find(Menu(), "Dimensione")?.Items.Cast<object>() ?? [], "Medio"), "Dimensione › Medio (un terzo)", () => my.EditSize(key)?.Span == 4);

        said.Add($"«Altezza automatica» con l'altezza automatica: {(Find(Menu(), "Altezza automatica") is { IsEnabled: false } ? "spenta (bene)" : "ACCESA")}");
        SelfTestTileGrip(my, "h:" + key, new Vector(0, 50), cancel: false);
        Press(Find(Menu(), "Altezza automatica"), "Altezza automatica (dopo il bordo sotto trascinato di 50 px)", () => my.EditSize(key)?.Height == 0);

        var before = SelfTestTileTitles(my);
        var frames = SelfTestTileFrames(my);
        Press(Find(Menu(), "Sposta a destra"), "Sposta a destra", () => SelfTestTileTitles(my) != before);
        said.Add($"  ordine: {SelfTestTileTitles(my)} · {SelfTestSameTiles(my, frames)} · «{title}» {(SelfTestCard(key) is { } again ? AutomationProperties.GetItemStatus(again) : "SENZA CORNICE")}");
        said.Add($"  «Sposta a sinistra» sul primo riquadro: {(SelfTestCard(my.EditTiles()[0].Key) is { } head && Find(RegionMenu(head), "Sposta a sinistra") is { IsEnabled: false } ? "spenta (bene)" : "ACCESA")}");
        return said;
    }

    /// <summary>
    /// Toglie il secondo riquadro personale con la sua × e lo rimette con un clic nella lista «Riquadri tolti». Dice se nel
    /// frattempo era davvero fuori dalla pagina e nella lista, e se è tornato dov'era con le sue misure.
    /// <paramref name="photo"/> fotografa il momento in cui è nella lista.
    /// </summary>
    internal string SelfTestTileRemoveRestore(Action photo)
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return "fuori da «Personalizza»";
        SelfTestSettle();
        var tiles = my.EditTiles();
        if (tiles.Count < 2) return "meno di due riquadri";
        var (key, title) = tiles[1];
        if (SelfTestCard(key) is not { } card) return $"«{title}» SENZA CORNICE";
        var before = SelfTestTilePlaces(my);
        var count = MyPage.Active?.Widgets.Count ?? -1;
        if (PageEditor.Descendants(card).OfType<Button>().FirstOrDefault() is not { IsEnabled: true } close) return $"«{title}»: × NON TROVATA";
        close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SelfTestSettle();
        var gone = my.EditTiles().All(t => t.Title != title) && MyPage.Active?.Widgets.Count == count - 1;
        var state = SelfTestTiles();
        photo();
        var name = $"Rimetti {title} nella pagina";
        if (_hiddenStripItems?.Children.OfType<ButtonBase>().FirstOrDefault(b => AutomationProperties.GetName(b) == name) is not { } back)
            return $"«{title}» tolto con la × {(gone ? "sì" : "NO")}, NELLA LISTA DEI RIQUADRI TOLTI NON C'È · {state}";
        back.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        SelfTestSettle();
        var after = SelfTestTilePlaces(my);
        var focus = Keyboard.FocusedElement as RegionAdorner;
        return $"«{title}» tolto con la × {(gone ? "sì" : "NO")}, rimesso dalla lista dov'era {(after == before ? "sì" : $"NO (prima {before}; dopo {after})")}, " +
               $"tastiera sul riquadro tornato {(focus is not null && focus.Region.Title == title ? "sì" : "no")} · con lui tolto: {state} · dopo: {SelfTestTiles()}";
    }

    /// <summary>Com'è salvata ogni pagina personale: riquadri nell'ordine, con colonne e altezza. Per i confronti prima e dopo.</summary>
    internal static string SelfTestTileState() => string.Join(" | ", MyPage.Pages.Select(p =>
        p.Name + ": " + string.Join(", ", p.Widgets.Select(w => $"{w.Kind}:{w.Ref}/{w.Span}c" + (w.Height > 0 ? $"/h{Px(w.Height)}" : "")))));

    /// <summary>
    /// «Fine» tiene tutto: prima toglie l'ultimo riquadro con Canc, poi preme «Fine». Il riquadro tolto non deve tornare, la
    /// pagina resta com'era un attimo prima e torna ferma.
    /// </summary>
    internal string SelfTestTileDone()
    {
        if (SelfTestMy is not { } my || _myPageEdit is null) return "fuori da «Personalizza»";
        SelfTestSettle();
        var tiles = my.EditTiles();
        if (tiles.Count < 2) return "meno di due riquadri";
        var (key, title) = tiles[^1];
        var taken = EditKey(Key.Delete, ModifierKeys.None, SelfTestCard(key));
        SelfTestSettle();
        var removed = my.EditTiles().All(t => t.Key != key);
        var before = SelfTestTileState();
        FinishEdit(save: true);
        SelfTestSettle();
        var after = SelfTestTileState();
        return $"«{title}» tolto con Canc {(taken && removed ? "sì" : "NO")}, poi «Fine»: pagine salvate {(after == before ? "com'erano un attimo prima" : $"CAMBIATE (prima {before}; dopo {after})")}, " +
               $"«{title}» {(my.EditTiles().Any(t => t.Title == title) ? "È TORNATO" : "non c'è più")} · {SelfTestTiles()} · pulsante: {SelfTestButtonPlace()}";
    }

    /// <summary>
    /// «Annulla» rimette tutto com'era entrando, anche in un'altra pagina personale guardata nel frattempo: nella pagina
    /// <paramref name="home"/> sposta un riquadro, ne allarga uno e ne toglie uno; passa alla pagina <paramref name="other"/>
    /// e lì sposta un riquadro; poi «Annulla». Le pagine salvate devono essere quelle di prima, riquadro per riquadro.
    /// </summary>
    internal List<string> SelfTestTileCancel(int home, int other)
    {
        if (SelfTestMy is not { } my) return ["LA MIA PAGINA NON C'È"];
        if (_editing) FinishEdit(save: true);
        MyPage.SetActive(home);
        SelfTestSettle();
        var said = new List<string>();
        var before = SelfTestTileState();
        var shown = SelfTestTilePlaces(my);
        ToggleEditMode(byKeyboard: false);
        SelfTestSettle();
        if (_myPageEdit is null) return ["la modalità non si è aperta"];
        try
        {
            var tiles = my.EditTiles();
            if (tiles.Count < 3) return ["meno di tre riquadri"];
            EditKey(Key.Right, ModifierKeys.Alt, SelfTestCard(tiles[0].Key));
            SelfTestSettle();
            SelfTestTileGrip(my, "w:" + tiles[1].Key, new Vector(my.EditGrid.ActualWidth / TileFlow.Columns * 2, 0), cancel: false);
            SelfTestTileGrip(my, "h:" + tiles[1].Key, new Vector(0, 45), cancel: false);
            EditKey(Key.Delete, ModifierKeys.None, SelfTestCard(tiles[2].Key));
            SelfTestSettle();
            var first = SelfTestTileState();
            said.Add($"nella prima pagina, spostato «{tiles[0].Title}», allargato e alzato «{tiles[1].Title}», tolto «{tiles[2].Title}»: " +
                     (first == before ? "NIENTE DI CAMBIATO" : my.EditReport()));

            MyPage.SetActive(other);
            SelfTestSettle();
            var there = my.EditTiles();
            if (there.Count >= 2)
            {
                EditKey(Key.Right, ModifierKeys.Alt, SelfTestCard(there[0].Key));
                SelfTestSettle();
            }
            var second = SelfTestTileState();
            said.Add($"passato all'altra pagina personale ({MyPage.Active?.Name}), cornici sui suoi riquadri: {SelfTestTiles()}");
            said.Add($"  lì spostato «{(there.Count > 0 ? there[0].Title : "-")}»: {(second == first ? "NIENTE DI CAMBIATO" : SelfTestTileTitles(my))}" +
                     // Anche il grafico delle temperature, qui dove i sensori non si leggono.
                     (my.EditTiles().Any(t => string.IsNullOrWhiteSpace(t.Title)) ? " (UN RIQUADRO SENZA NOME)" : " · ogni riquadro ha un nome"));

            FinishEdit(save: false);
            SelfTestSettle();
            var after = SelfTestTileState();
            said.Add($"«Annulla»: pagine salvate {(after == before ? "tutte e due com'erano entrando: bene" : $"NON SONO TORNATE (prima {before}; dopo {after})")} · {SelfTestTiles()}");
        }
        finally
        {
            if (_editing) FinishEdit(save: false);
        }
        MyPage.SetActive(home);
        SelfTestSettle();
        said.Add($"  a schermo, tornati alla prima pagina: {(SelfTestTilePlaces(my) == shown ? "com'era" : "DIVERSA: " + my.EditReport())}");

        // Annulla senza aver toccato niente: la pagina non si ricostruisce (un ping in corso o un grafico non ripartono).
        var frames = SelfTestTileFrames(my);
        ToggleEditMode(byKeyboard: false);
        SelfTestSettle();
        FinishEdit(save: false);
        SelfTestSettle();
        var now = SelfTestTileFrames(my);
        said.Add("entrare e «Annulla» senza toccare niente: " +
                 (now.Count == frames.Count && now.Values.Zip(frames.Values).All(p => ReferenceEquals(p.First, p.Second)) ? "riquadri gli stessi di prima (bene)" : "RIQUADRI RICOSTRUITI"));
        return said;
    }

    /// <summary>
    /// «Personalizza» con la tastiera in La mia pagina: si apre per la via della scorciatoia, poi Alt con le frecce sposta il
    /// riquadro scelto, la freccia da sola passa al vicino, Canc lo toglie, Tab fa il giro (riquadri, lista dei tolti, barra).
    /// Scrive una riga per mossa; <paramref name="photo"/> fotografa i momenti che contano. Alla fine annulla tutto.
    /// </summary>
    internal List<string> SelfTestTileKeyboard(Action<string> photo)
    {
        if (SelfTestMy is not { } my) return ["LA MIA PAGINA NON C'È"];
        var said = new List<string>();
        if (_editing) FinishEdit(save: false);
        var state = SelfTestTileState();
        Activate();
        ToggleEditMode(byKeyboard: true);
        SelfTestSettle();
        if (_myPageEdit is null) return ["la modalità non si è aperta"];
        try
        {
            var order = CardOrder();
            var focused = Keyboard.FocusedElement as RegionAdorner;
            said.Add($"aperta con la scorciatoia: {string.Join(", ", my.EditTiles().Select(t => $"{t.Key} = {t.Title}"))}; tastiera su {SelfTestName(Keyboard.FocusedElement)}" +
                     (order.Count > 0 && ReferenceEquals(focused, order[0]) ? " (il primo: bene)" : " (NON SUL PRIMO RIQUADRO)") +
                     $"; finestra attiva {(IsActive ? "sì" : "no")}");
            if (order.Count < 3) return said;
            var key = order[0].Region.Key;
            if (focused is null) order[0].Focus(); // senza una scrivania attiva la tastiera non arriva da sola: il resto si prova lo stesso
            photo("1-aperta-con-la-scorciatoia");

            string Press(Key pressed, ModifierKeys with, string what, bool moves)
            {
                var card = Keyboard.FocusedElement as RegionAdorner ?? SelfTestCard(key);
                var before = SelfTestTileTitles(my);
                var frames = SelfTestTileFrames(my);
                var taken = EditKey(pressed, with, card);
                SelfTestSettle();
                var after = SelfTestTileTitles(my);
                var again = SelfTestCard(key);
                return $"{what}: {(taken ? "" : "TASTO NON PRESO, ")}{(after == before ? moves ? "ORDINE UGUALE" : "ordine uguale" : after)}" +
                       (again is null ? "" : $" · «{key}» {AutomationProperties.GetItemStatus(again)}") +
                       (moves ? " · " + SelfTestSameTiles(my, frames) : "") + $" · tastiera su {SelfTestName(Keyboard.FocusedElement)}";
            }
            said.Add(Press(Key.Right, ModifierKeys.Alt, "Alt+destra", moves: true));
            said.Add(Press(Key.Down, ModifierKeys.Alt, "Alt+giù", moves: true));
            photo("2-spostato-con-alt-e-le-frecce");
            said.Add(Press(Key.Up, ModifierKeys.Alt, "Alt+su", moves: true));
            said.Add(Press(Key.Left, ModifierKeys.Alt, "Alt+sinistra", moves: true));
            said.Add(Press(Key.Left, ModifierKeys.Alt, "Alt+sinistra di nuovo (è già il primo: non c'è dove andare)", moves: false));
            said.Add(Press(Key.Down, ModifierKeys.None, "freccia giù da sola", moves: false));
            said.Add(Press(Key.Right, ModifierKeys.None, "freccia destra da sola", moves: false));

            // Canc: il riquadro scelto esce dalla pagina, va nella lista dei tolti e la tastiera passa al vicino.
            var chosen = Keyboard.FocusedElement as RegionAdorner ?? SelfTestCard(key);
            var gone = chosen?.Region.Title ?? "?";
            key = chosen?.Region.Key ?? key;
            var taken = EditKey(Key.Delete, ModifierKeys.None, chosen);
            SelfTestSettle();
            said.Add($"Canc su «{gone}»: {(taken ? "" : "TASTO NON PRESO, ")}a schermo {(SelfTestCard(key) is null ? "non più" : "ANCORA")} · {SelfTestTiles()} · tastiera su {SelfTestName(Keyboard.FocusedElement)}");
            photo("3-tolto-con-canc");

            // Tab: prima i riquadri nell'ordine dell'elenco, poi la lista dei tolti, poi Annulla e Fine.
            order = CardOrder();
            if (order.Count > 0) order[0].Focus();
            var tab = new List<string> { SelfTestName(Keyboard.FocusedElement) };
            var back = _hiddenStripItems?.Children.OfType<ButtonBase>().Count() ?? 0;
            for (var i = 0; i < order.Count + back + 3 && Keyboard.FocusedElement is UIElement at; i++)
            {
                if (!at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) { tab.Add("(fermo)"); break; }
                tab.Add(SelfTestName(Keyboard.FocusedElement));
            }
            said.Add("Tab dal primo riquadro: " + string.Join(" → ", tab));
            var wanted = order.Select(c => SelfTestName(c)).ToList();
            said.Add("  attesi per primi i riquadri " + string.Join(", ", order.Select(c => c.Region.Key)) + ": " +
                     (tab.Take(wanted.Count).SequenceEqual(wanted) ? "sì" : "NO") + $"; poi {back} pulsanti «Rimetti…», Annulla e Fine");

            // Uscendo con la tastiera su un riquadro, la tastiera torna sul pulsante «Personalizza» (qui dentro la pagina).
            order = CardOrder();
            if (order.Count > 0) order[0].Focus();
            var onCard = Keyboard.FocusedElement is RegionAdorner;
            FinishEdit(save: false);
            SelfTestSettle();
            said.Add($"Annulla con la tastiera su un riquadro ({(onCard ? "sì" : "no")}): tastiera su {SelfTestName(Keyboard.FocusedElement)}" +
                     (ReferenceEquals(Keyboard.FocusedElement, CustomizeButton) ? " (il pulsante «Personalizza»: bene)" : onCard ? " (NON SUL PULSANTE)" : "") +
                     $" · pagine salvate {(SelfTestTileState() == state ? "com'erano" : "CAMBIATE: " + SelfTestTileState())}");
        }
        finally
        {
            if (_editing) FinishEdit(save: false);
        }
        return said;
    }

    /// <summary>Porta una pagina in una finestra a parte, come «Apri in una finestra a parte» dal menu della sua scheda.</summary>
    internal string SelfTestDetach(string nav)
    {
        if (FindName(nav) is not RadioButton tab) return "SCHEDA NON TROVATA";
        DetachPage(tab, nav, PageLabel(nav));
        SelfTestSettle();
        return _detached.ContainsKey(nav) ? "aperta in una finestra a parte" : "NON SI È STACCATA";
    }

    /// <summary>La riporta nella finestra principale, come «Riporta qui».</summary>
    internal string SelfTestReturn(string nav)
    {
        ReturnPage(nav);
        SelfTestSettle();
        Activate();
        return _detached.ContainsKey(nav) ? "È RIMASTA FUORI" : "riportata nella finestra";
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"@\d+x\d+")]
    private static partial System.Text.RegularExpressions.Regex PixelSize();
}
