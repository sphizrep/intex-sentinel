using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

/// <summary>Comandi per il collaudo delle righe (App.SelfTestLayout, solo build di prova).</summary>
public partial class MainWindow
{
    /// <summary>Il pulsante «Personalizza» in fondo alla riga delle schede.</summary>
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
              (edit.LegacyHeights is { Count: > 0 } ? ", ALTEZZE DI PRIMA NON ANCORA NELLE RIGHE" : "");
        return saved + " · a schermo: " + SelfTestShown();
    }

    /// <summary>Come stanno i riquadri della pagina aperta: nelle righe dei grafici, nelle righe della pagina o al loro posto.</summary>
    internal string SelfTestShown()
    {
        if (CurrentPage() is not { } page) return "nessuna pagina";
        page.UpdateLayout();
        if (CardBoard.Live().FirstOrDefault(b => IsInsidePage(b.Host, page)) is { } board) return "grafici, " + board.RowsPanel.DebugReport();
        return PageEditor.RowsOf(page) is { } panel ? "righe, " + panel.DebugReport() : "posti originali";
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

    /// <summary>
    /// Mette l'ultimo riquadro a schermo in una riga nuova in cima e gli affianca il primo: le due mosse di chi trascina
    /// (fra due righe, accanto a un riquadro). Dice che cosa è cambiato e come stanno i riquadri dopo.
    /// </summary>
    internal string SelfTestChangeRows()
    {
        if (_rowsTargets.FirstOrDefault() is not { } t || t.Rows.Count == 0) return "niente";
        var shown = t.Rows.SelectMany(r => r.Cards).Where(t.Panel.IsShown).ToList();
        if (shown.Count == 0) return "niente a schermo";
        var last = shown[^1];
        var top = RowsChange(t, rows => RowLayout.MoveToNewRow(rows, last, 0, t.Panel.IsShown));
        var beside = shown.Count > 1 && RowsChange(t, rows => RowLayout.PlaceBeside(rows, shown[0], last, after: true, t.Panel.IsShown));
        t.Panel.UpdateLayout();
        return $"«{last}» {(top ? "in una riga nuova in cima" : "era già da solo in cima")}" + (beside ? $", «{shown[0]}» accanto" : "") +
               $": {RowsText(t.Rows)} · {t.Panel.DebugReport()}";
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
