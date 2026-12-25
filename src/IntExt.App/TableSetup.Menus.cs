using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>Colonne nascoste e ordine delle colonne di una tabella (UiSettings.TableColumns[chiave]).</summary>
public sealed class TableColumnState
{
    /// <summary>Intestazioni delle colonne nascoste.</summary>
    public List<string> Hidden { get; set; } = new();

    /// <summary>Intestazioni nell'ordine scelto (vuoto = ordine originale).</summary>
    public List<string> Order { get; set; } = new();
}

/// <summary>
/// Menu A sulle tabelle: tasto destro sull'intestazione (ordina, colonne mostrate, sposta, larghezza) e le fasce
/// comuni aggiunte al menu delle righe di ogni pagina (copia, aspetto della tabella, preferenze).
/// </summary>
public sealed partial class TableSetup
{
    /// <summary>Segna le voci aggiunte qui, per toglierle prima di rimetterle a ogni apertura.</summary>
    private static readonly object CommonTag = new();

    private string? _key;
    private List<DataGridColumn> _originalOrder = new();
    private ContextMenu? _hookedMenu;
    private DataGridCell? _menuCell;

    /// <summary>Chiamato dal costruttore: aggancia i menu e ricorda l'ordine originale delle colonne.</summary>
    private void SetupMenus()
    {
        _originalOrder = _grid.Columns.ToList();
        // Prima dei gestori delle pagine (anche se segnano l'evento come gestito): così l'intestazione ha il suo menu.
        _grid.AddHandler(FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler(OnMenuOpening), true);
        _grid.ColumnReordered += (_, _) => SaveColumnState();
        // Tabelle senza menu proprio: hanno comunque copia, colonne e preferenze.
        _grid.ContextMenu ??= new ContextMenu();
    }

    private void OnMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (Ancestor<DataGridColumnHeader>(e.OriginalSource) is { Column: { } column } header)
        {
            e.Handled = true;
            ShowHeaderMenu(header, column);
            return;
        }
        if (_grid.ContextMenu is not { } menu) return;
        _menuCell = Ancestor<DataGridCell>(e.OriginalSource);
        // Aperto da tastiera (tasto Menu o Maiusc+F10) con il fuoco sulla tabella: vale la riga scelta.
        if (_menuCell is null && e.CursorLeft < 0 && _grid.CurrentCell.Column is { } current && _grid.CurrentCell.Item is { } currentItem)
            _menuCell = CellOf(currentItem, current);
        if (!ReferenceEquals(_hookedMenu, menu))
        {
            menu.Opened += OnMenuOpened;
            _hookedMenu = menu;
        }
    }

    /// <summary>Dopo che la pagina ha costruito il suo menu: aggiunge le fasce comuni e mette tutto in ordine.</summary>
    private void OnMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        foreach (var old in menu.Items.OfType<FrameworkElement>().Where(i => ReferenceEquals(i.Tag, CommonTag)).ToList())
            menu.Items.Remove(old);

        var item = _menuCell?.DataContext;
        if (item is not null && item != CollectionView.NewItemPlaceholder && !_grid.SelectedItems.Contains(item))
            _grid.SelectedItem = item;
        var rows = SelectedRows();

        // Niente doppione se la pagina offre già «Copia <questo stesso testo>» (1.1.3).
        if (_menuCell?.Column is { } column && item is not null && CellText(column, item) is { Length: > 0 } text &&
            !menu.Items.OfType<MenuItem>().Any(i => i.Header is string h && h == "Copia " + text))
            Add(menu, MenuGrammar.Item($"Copia «{Shorten(text)}»", () => QuickActions.Copy(text), MenuBand.Copy));
        if (rows.Count > 0)
        {
            Add(menu, MenuGrammar.Item(rows.Count == 1 ? "Copia la riga" : $"Copia le {rows.Count} righe",
                () => QuickActions.Copy(RowsText(rows, headers: false)), MenuBand.Copy, "Ctrl+C"));
        }
        Add(menu, MenuGrammar.Item(rows.Count > 1 ? "Copia le righe scelte come tabella (per Excel)" : "Copia la tabella visibile (per Excel)",
            () => QuickActions.Copy(RowsText(rows.Count > 1 ? rows : _view.Cast<object>().ToList(), headers: true)), MenuBand.Copy));

        // La mia pagina: il traffico di un programma (tabelle con le righe dei programmi).
        if (item is ProgramRow program && rows.Count <= 1)
            Add(menu, MyPage.MenuItemFor("program:" + program.Program, program.Program));

        var look = MenuGrammar.Sub("Aspetto di questa tabella", MenuBand.Look);
        FillColumnItems(look);
        Add(menu, look);
        AddPreferences(menu);
        MenuGrammar.Normalize(menu);
    }

    private static void Add(ItemsControl menu, MenuItem item)
    {
        item.Tag = CommonTag;
        menu.Items.Add(item);
    }

    private static void AddPreferences(ItemsControl menu)
    {
        if (Application.Current?.MainWindow is MainWindow main)
            Add(menu, MenuGrammar.Item(MenuGrammar.PreferencesHeader, main.OpenPreferences, MenuBand.Customize, Shortcuts.MenuText("preferences")));
    }

    // ---------------- Menu dell'intestazione ----------------

    private void ShowHeaderMenu(DataGridColumnHeader header, DataGridColumn column)
    {
        var menu = new ContextMenu { PlacementTarget = header, Placement = PlacementMode.Bottom };
        var name = HeaderOf(column);
        if (column.CanUserSort && column.SortMemberPath.Length > 0)
        {
            menu.Items.Add(MenuGrammar.Item("Ordina crescente", () => SortBy(column, ListSortDirection.Ascending), bold: column.SortDirection != ListSortDirection.Ascending));
            menu.Items.Add(MenuGrammar.Item("Ordina decrescente", () => SortBy(column, ListSortDirection.Descending)));
        }
        var visible = VisibleColumns().Count;
        menu.Items.Add(visible > 1
            ? MenuGrammar.Item($"Nascondi «{name}»", () => SetHidden(column, true), MenuBand.Look)
            : MenuGrammar.Unavailable($"Nascondi «{name}»", "è l'ultima colonna mostrata", MenuBand.Look));
        var columns = MenuGrammar.Sub("Colonne mostrate", MenuBand.Look);
        FillColumnChecks(columns);
        menu.Items.Add(columns);
        var ordered = _grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
        if (column.DisplayIndex > 0 && column.CanUserReorder)
            menu.Items.Add(MenuGrammar.Item("Sposta a sinistra", () => Move(column, -1), MenuBand.Look));
        if (column.DisplayIndex < ordered.Count - 1 && column.CanUserReorder)
            menu.Items.Add(MenuGrammar.Item("Sposta a destra", () => Move(column, +1), MenuBand.Look));
        menu.Items.Add(MenuGrammar.Item("Adatta la larghezza al contenuto", () => column.Width = new DataGridLength(1, DataGridLengthUnitType.Auto), MenuBand.Look));
        menu.Items.Add(new Separator());
        menu.Items.Add(ResetColumnsItem());
        AddPreferences(menu);
        MenuGrammar.Normalize(menu);
        menu.IsOpen = true;
    }

    /// <summary>Voci "Colonne mostrate" e "Ripristina colonne" per il sottomenu "Aspetto di questa tabella".</summary>
    private void FillColumnItems(MenuItem root)
    {
        var columns = new MenuItem { Header = "Colonne mostrate" };
        FillColumnChecks(columns);
        root.Items.Add(columns);
        root.Items.Add(ResetColumnsItem());
    }

    private void FillColumnChecks(MenuItem root)
    {
        foreach (var c in _grid.Columns.OrderBy(c => c.DisplayIndex))
        {
            var name = HeaderOf(c);
            if (name.Length == 0) continue;
            var column = c;
            root.Items.Add(MenuGrammar.Check(name, c.Visibility == Visibility.Visible, on =>
            {
                if (!on && VisibleColumns().Count <= 1)
                {
                    // L'ultima colonna mostrata non si nasconde: la spunta torna com'era.
                    foreach (var check in root.Items.OfType<MenuItem>().Where(i => (string)i.Header == name)) check.IsChecked = true;
                    return;
                }
                SetHidden(column, !on);
            }, staysOpen: true));
        }
    }

    private MenuItem ResetColumnsItem()
    {
        var item = MenuGrammar.Item("Ripristina colonne (tutte, ordine originale)", ResetColumns, MenuBand.Look);
        item.IsEnabled = _grid.Columns.Any(c => c.Visibility != Visibility.Visible) ||
                         _originalOrder.Select((c, i) => c.DisplayIndex != i).Any(moved => moved);
        return item;
    }

    private void SortBy(DataGridColumn column, ListSortDirection direction)
    {
        var property = column.SortMemberPath;
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(property, direction));
        _view.LiveSortingProperties.Clear();
        _view.LiveSortingProperties.Add(property);
        foreach (var c in _grid.Columns) c.SortDirection = c == column ? direction : null;
        if (_key is not null && UiSettings.Current is { } settings)
        {
            settings.TableSorts[_key] = IntExt.Core.Preferences.TableSortText.Format(property, direction == ListSortDirection.Descending);
            settings.Save();
        }
    }

    private void SetHidden(DataGridColumn column, bool hidden)
    {
        column.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        SaveColumnState();
    }

    private void Move(DataGridColumn column, int step)
    {
        var target = Math.Clamp(column.DisplayIndex + step, 0, _grid.Columns.Count - 1);
        column.DisplayIndex = target;
        SaveColumnState();
    }

    private void ResetColumns()
    {
        for (var i = 0; i < _originalOrder.Count; i++)
        {
            _originalOrder[i].DisplayIndex = i;
            _originalOrder[i].Visibility = Visibility.Visible;
        }
        if (_key is not null && UiSettings.Current is { } settings && settings.TableColumns.Remove(_key)) settings.Save();
    }

    private List<DataGridColumn> VisibleColumns() =>
        _grid.Columns.Where(c => c.Visibility == Visibility.Visible).OrderBy(c => c.DisplayIndex).ToList();

    // ---------------- Colonne ricordate ----------------

    /// <summary>Rimette colonne nascoste e ordine salvati per questa tabella (chiamato da Remember).</summary>
    private void ApplyColumnState(string key)
    {
        _key = key;
        if (UiSettings.Current is not { } settings || !settings.TableColumns.TryGetValue(key, out var state) || state is null) return;
        var byName = _grid.Columns.Where(c => HeaderOf(c).Length > 0).GroupBy(HeaderOf).ToDictionary(g => g.Key, g => g.First());
        var index = 0;
        foreach (var name in state.Order)
            if (byName.TryGetValue(name, out var column) && index < _grid.Columns.Count)
                column.DisplayIndex = index++;
        foreach (var name in state.Hidden)
            if (byName.TryGetValue(name, out var column)) column.Visibility = Visibility.Collapsed;
        if (!_grid.Columns.Any(c => c.Visibility == Visibility.Visible) && _grid.Columns.Count > 0)
            _grid.Columns[0].Visibility = Visibility.Visible;
    }

    private void SaveColumnState()
    {
        if (_key is null || UiSettings.Current is not { } settings) return;
        var state = new TableColumnState
        {
            Hidden = _grid.Columns.Where(c => c.Visibility != Visibility.Visible).Select(HeaderOf).Where(h => h.Length > 0).ToList(),
            Order = _grid.Columns.OrderBy(c => c.DisplayIndex).Select(HeaderOf).Where(h => h.Length > 0).ToList(),
        };
        var original = _originalOrder.Select(HeaderOf).Where(h => h.Length > 0).ToList();
        if (state.Hidden.Count == 0 && state.Order.SequenceEqual(original)) settings.TableColumns.Remove(_key);
        else settings.TableColumns[_key] = state;
        settings.Save();
    }

    // ---------------- Copia ----------------

    private List<object> SelectedRows()
    {
        var chosen = _grid.SelectedItems.Cast<object>().Where(o => o != CollectionView.NewItemPlaceholder).ToHashSet();
        return _view.Cast<object>().Where(chosen.Contains).ToList();
    }

    private string RowsText(IReadOnlyList<object> rows, bool headers)
    {
        var columns = VisibleColumns();
        var text = new StringBuilder();
        if (headers) text.AppendLine(string.Join("\t", columns.Select(HeaderOf)));
        foreach (var row in rows)
            text.AppendLine(string.Join("\t", columns.Select(c =>
                headers ? IntExt.Core.Tables.SpreadsheetText.Safe(Clean(CellText(c, row))) : Clean(CellText(c, row)))));
        return text.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>Testo di una cella: quello che la colonna copierebbe con Ctrl+C, altrimenti il valore della proprietà ordinata.</summary>
    private static string CellText(DataGridColumn column, object item)
    {
        try
        {
            if (column.OnCopyingCellClipboardContent(item) is { } content && Convert.ToString(content) is { Length: > 0 } text) return text;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { }
        return column.SortMemberPath.Length > 0 ? ValueOf(item, column.SortMemberPath).Value ?? "" : "";
    }

    private static string Clean(string text) => text.Replace('\t', ' ').Replace("\r", " ").Replace("\n", " ");

    private static string Shorten(string text)
    {
        text = Clean(text).Trim();
        return text.Length <= 40 ? text : text[..39] + "…";
    }

    private static string HeaderOf(DataGridColumn column) => column.Header as string ?? "";

    private DataGridCell? CellOf(object item, DataGridColumn column) =>
        column.GetCellContent(item)?.Parent as DataGridCell;

    private static T? Ancestor<T>(object source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T found) return found;
        return null;
    }
}
