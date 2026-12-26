using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using IntExt.Core.Preferences;

namespace IntExt.App;

/// <summary>
/// Gestione delle tre barre di navigazione con il tasto destro (1.2.6): sezioni, schede e sotto-schede. Il menu si apre
/// in qualsiasi punto della barra, anche nello spazio vuoto, ed elenca sempre tutte le voci di quella barra con una
/// spunta: così una scheda nascosta non «sparisce», basta rimettere la spunta. Una riga con voci nascoste mostra in
/// fondo un «⋯» tenue che apre lo stesso elenco.
/// </summary>
public partial class MainWindow
{
    private const string HiddenNote = "nascosta";
    private readonly Dictionary<Panel, TextBlock> _moreMarks = new();
    private TextBlock? _sectionMark;

    /// <summary>All'avvio: menu sulle barre, sulle schede con seconda riga e su La mia pagina.</summary>
    private void SetupBarMenus()
    {
        // Barra delle sezioni: spazio vuoto e logo. Sui pulsanti a destra (Avvisi, Impostazioni…) non compare.
        AttachBarMenu(HeaderBar, source => !Within<ButtonBase>(source, HeaderBar) && !IsOrInside(source, ServiceChip), AddSectionManageItems);
        // Riga di schede della sezione aperta e seconde righe. Il pulsante «Personalizza» in fondo alla riga non è una scheda.
        AttachBarMenu(TabBar, source => !IsOrInside(source, CustomizeButton), menu =>
        {
            if (new Panel[] { NetTabs, HomeTabs, SysTabs, OpsTabs }.FirstOrDefault(r => r.Visibility == Visibility.Visible && IsOrInside(r, TabBar)) is { } row)
                AddRowManageItems(menu, row);
        });
        foreach (var g in Groups())
        {
            var row = g.Row;
            AttachBarMenu(row, _ => true, menu => AddRowManageItems(menu, row));
            AttachGroupMenu(g.Group);
        }
        SectionMine.ContextMenu = new ContextMenu();
        SectionMine.ContextMenuOpening += (_, _) =>
        {
            var menu = SectionMine.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuGrammar.Item("Apri La mia pagina", () => SectionMine.IsChecked = true, bold: true));
            menu.Items.Add(StartPageChoice.Item(_settings, StartPageChoice.MyPageNav));
            AddSectionManageItems(menu);
            MenuGrammar.Normalize(menu);
        };
    }

    /// <summary>
    /// Menu del tasto destro di una barra. Vale dove nessun elemento più interno ha già il suo menu (le schede e i
    /// pulsanti delle sezioni lo hanno); dove <paramref name="allowed"/> dice di no, o non c'è nulla da mostrare, non si apre.
    /// </summary>
    private static void AttachBarMenu(FrameworkElement area, Func<DependencyObject, bool> allowed, Action<ContextMenu> build)
    {
        var menu = new ContextMenu();
        area.ContextMenu = menu;
        area.ContextMenuOpening += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source) return;
            for (var d = source; d is not null && !ReferenceEquals(d, area); d = ParentOf(d))
                if (d is FrameworkElement { ContextMenu: not null }) return; // si apre il suo, non questo
            menu.Items.Clear();
            if (allowed(source)) build(menu);
            if (menu.Items.Count == 0)
            {
                e.Handled = true;
                return;
            }
            MenuGrammar.Normalize(menu);
        };
    }

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)
            : LogicalTreeHelper.GetParent(d);

    private static bool IsOrInside(DependencyObject? d, DependencyObject ancestor)
    {
        for (; d is not null; d = ParentOf(d))
            if (ReferenceEquals(d, ancestor)) return true;
        return false;
    }

    /// <summary>Tra l'elemento e la barra c'è un elemento del tipo dato?</summary>
    private static bool Within<T>(DependencyObject? d, DependencyObject area) where T : DependencyObject
    {
        for (; d is not null && !ReferenceEquals(d, area); d = ParentOf(d))
            if (d is T) return true;
        return false;
    }

    /// <summary>Tasto destro su una scheda che apre una seconda riga: apri, rinomina, sposta, nascondi, elenco della riga.</summary>
    private void AttachGroupMenu(RadioButton group)
    {
        group.ContextMenu = new ContextMenu();
        group.ContextMenuOpening += (_, _) =>
        {
            var menu = group.ContextMenu;
            menu.Items.Clear();
            var label = _tabOriginalNames.GetValueOrDefault(group.Name)?.ToString() ?? group.Content?.ToString() ?? "";
            menu.Items.Add(MenuGrammar.Item($"Apri {group.Content}", () => group.IsChecked = true, bold: true));
            menu.Items.Add(StartPageChoice.Item(_settings, StartTabOf(group).Name));
            AddTabCustomItems(menu, group, group.Name, label, detach: false);
            MenuGrammar.Normalize(menu);
        };
    }

    /// <summary>
    /// Pagina da cui parte una sezione o una scheda con seconda riga scelta come iniziale: la sua prima scheda, o la prima
    /// visibile se quella è nascosta. Non dipende da dove si era rimasti, così a ogni avvio si apre sempre la stessa.
    /// </summary>
    private RadioButton StartTabOf(RadioButton button)
    {
        static RadioButton Visible(RadioButton first, Panel row) =>
            first.Visibility == Visibility.Visible ? first
            : row.Children.OfType<RadioButton>().FirstOrDefault(t => t.Visibility == Visibility.Visible && t.IsEnabled) ?? first;

        var tab = button;
        if (HideableSections().Contains(button))
        {
            var parts = PartsOf(button);
            tab = Visible(parts.First, parts.Row);
        }
        return Groups().FirstOrDefault(g => g.Group == tab) is { Group: not null } group ? Visible(group.First, group.Row) : tab;
    }

    private string RowLabel(Panel row) =>
        row == NetTabs ? "Rete" : row == HomeTabs ? "Rete di casa" : row == SysTabs ? "Sistema" : row == OpsTabs ? "Strumenti"
        : Groups().FirstOrDefault(g => g.Row == row).Group?.Content?.ToString() ?? "questa riga";

    private static List<string> TabNamesOf(Panel row) => row.Children.OfType<RadioButton>().Select(t => t.Name).ToList();

    /// <summary>Mostra o nasconde una scheda della riga (mai l'ultima visibile). Ritorna true se è cambiato qualcosa.</summary>
    private bool SetTabVisible(Panel row, string name, bool visible)
    {
        if (!TabRowReset.SetVisible(_settings.HiddenTabs, TabNamesOf(row), name, visible)) return false;
        SaveTabs();
        return true;
    }

    /// <summary>
    /// Elenco con le spunte di tutte le schede della riga (visibili e nascoste), «Mostra tutte» e «Rimetti come
    /// all'inizio» per la sola riga. Le spunte lasciano il menu aperto, per cambiarne più d'una.
    /// </summary>
    private void AddRowManageItems(ContextMenu menu, Panel row)
    {
        var label = RowLabel(row);
        var tabs = row.Children.OfType<RadioButton>().ToList();
        if (tabs.Count == 0) return;
        menu.Items.Add(new MenuItem { Header = $"Schede di {label}", IsEnabled = false, FontWeight = FontWeights.SemiBold }.In(MenuBand.Page));
        foreach (var tab in tabs)
        {
            var name = tab.Name;
            var shown = !_settings.HiddenTabs.Contains(name);
            MenuItem? item = null;
            item = MenuGrammar.Check(tab.Content?.ToString() ?? name, shown, visible =>
            {
                if (!SetTabVisible(row, name, visible) && !visible)
                {
                    // L'ultima scheda visibile resta: la spunta torna al suo posto.
                    item!.IsChecked = true;
                    return;
                }
                item!.InputGestureText = visible ? "" : HiddenNote;
            }, MenuBand.Page, staysOpen: true);
            item.InputGestureText = shown ? "" : HiddenNote;
            item.ToolTip = "Con la spunta la scheda è nella riga; senza è nascosta. L'ultima scheda visibile non si può togliere.";
            menu.Items.Add(item);
        }
        var names = tabs.Select(t => t.Name).ToList();
        if (names.Any(_settings.HiddenTabs.Contains))
            menu.Items.Add(MenuGrammar.Item("Mostra tutte le schede", () =>
            {
                _settings.HiddenTabs.RemoveAll(names.Contains);
                SaveTabs();
            }, MenuBand.Page));
        if (TabRowReset.HasCustom(_settings.TabNames, _settings.HiddenTabs, _settings.TabOrder, row.Name, names))
            menu.Items.Add(MenuGrammar.Item($"Rimetti le schede di {label} come all'inizio", () =>
            {
                TabRowReset.Apply(_settings.TabNames, _settings.TabNameOrigins, _settings.HiddenTabs, _settings.TabOrder, row.Name, names);
                RestoreRowOrder(row);
                SaveTabs();
            }, MenuBand.Page));
    }

    /// <summary>
    /// Elenco con le spunte delle quattro sezioni che si possono nascondere: la stessa impostazione di
    /// Impostazioni › Generale › Sezioni nella barra. La mia pagina resta sempre.
    /// </summary>
    private void AddSectionManageItems(ContextMenu menu)
    {
        menu.Items.Add(new MenuItem { Header = "Sezioni nella barra", IsEnabled = false, FontWeight = FontWeights.SemiBold }.In(MenuBand.Page));
        foreach (var id in MainSections.BarOrder)
        {
            var section = MainSections.All.First(s => s.Id == id);
            var shown = !_settings.HiddenSections.Contains(id);
            MenuItem? item = null;
            item = MenuGrammar.Check(section.Name, shown, visible =>
            {
                if (MainSections.Set(_settings.HiddenSections, id, visible))
                {
                    _settings.Save();
                    ApplyHiddenSections();
                }
                item!.InputGestureText = visible ? "" : HiddenNote;
            }, MenuBand.Page, staysOpen: true);
            item.InputGestureText = shown ? "" : HiddenNote;
            item.ToolTip = section.Description + "\nNascondere una sezione toglie solo il pulsante: protezione, avvisi e storici continuano.";
            menu.Items.Add(item);
        }
        if (_settings.HiddenSections.Count > 0)
            menu.Items.Add(MenuGrammar.Item("Mostra tutte le sezioni", () =>
            {
                _settings.HiddenSections.Clear();
                _settings.Save();
                ApplyHiddenSections();
            }, MenuBand.Page));
    }

    // ---------------- «⋯» in fondo alle righe con voci nascoste ----------------

    private static TextBlock MoreMark(Action<TextBlock> open)
    {
        var mark = new TextBlock
        {
            Text = "⋯", FontSize = 16, Opacity = 0.55, Padding = new Thickness(6, 0, 6, 5), Cursor = System.Windows.Input.Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent,
        };
        mark.MouseLeftButtonUp += (_, e) =>
        {
            open(mark);
            e.Handled = true;
        };
        return mark;
    }

    private static void OpenBelow(TextBlock mark, Action<ContextMenu> build)
    {
        var menu = new ContextMenu { PlacementTarget = mark, Placement = PlacementMode.Bottom };
        build(menu);
        if (menu.Items.Count == 0) return;
        MenuGrammar.Normalize(menu);
        menu.IsOpen = true;
    }

    private static void Describe(TextBlock mark, string text)
    {
        mark.ToolTip = text;
        AutomationProperties.SetName(mark, text);
    }

    /// <summary>
    /// «⋯» in fondo a un pannello: visibile solo se c'è qualcosa di nascosto. Una volta creato resta nel pannello
    /// (invisibile ma al suo posto), così un menu aperto da lì non perde l'elemento a cui è agganciato.
    /// </summary>
    private static void PlaceMark(Panel panel, TextBlock mark, int hidden, string one, string many)
    {
        if (panel.Children.Count == 0 || !ReferenceEquals(panel.Children[^1], mark))
        {
            panel.Children.Remove(mark);
            panel.Children.Add(mark);
        }
        mark.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Hidden;
        if (hidden > 0) Describe(mark, hidden == 1 ? one : string.Format(many, hidden));
    }

    /// <summary>Mette in fondo a ogni riga di schede il «⋯», secondo le schede nascoste.</summary>
    private void UpdateMoreMarks()
    {
        foreach (var row in TabRows())
        {
            var hidden = row.Children.OfType<RadioButton>().Count(t => _settings.HiddenTabs.Contains(t.Name));
            if (!_moreMarks.TryGetValue(row, out var mark))
            {
                if (hidden == 0) continue;
                _moreMarks[row] = mark = MoreMark(m => OpenBelow(m, menu => AddRowManageItems(menu, row)));
            }
            PlaceMark(row, mark, hidden, "1 scheda nascosta in questa riga: clic per rimetterla", "{0} schede nascoste in questa riga: clic per rimetterle");
        }
    }

    /// <summary>Lo stesso «⋯» dopo i pulsanti delle sezioni, quando qualcuna è nascosta.</summary>
    private void UpdateSectionMark()
    {
        var hidden = _settings.HiddenSections.Count;
        if (_sectionMark is null)
        {
            if (hidden == 0) return;
            _sectionMark = MoreMark(m => OpenBelow(m, AddSectionManageItems));
            _sectionMark.Padding = new Thickness(8, 0, 8, 0);
        }
        PlaceMark(SectionBar, _sectionMark, hidden, "1 sezione nascosta: clic per rimetterla", "{0} sezioni nascoste: clic per rimetterle");
    }
}
