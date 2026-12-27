using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using IntExt.Core.Alerts;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Centro avvisi (0.23.0): un solo elenco, salvato sul PC per 90 giorni, con gli avvisi di blacklist, traffico, quote,
/// sensori, dischi, rete di casa e Wi-Fi (prima 9 elenchi separati, con 3 nomi diversi e alcuni solo "da quando l'app è
/// aperta"). Filtro per periodo e per tipo; «Apri» porta alla pagina da cui viene l'avviso; gli eventi ripetuti del Wi-Fi
/// diventano una riga sola.
/// </summary>
public sealed class AlertsView : UserControl
{
    private readonly DashboardModel _model;
    private readonly TextBlock _empty = Caption("", wrap: true);
    private readonly Action<AlertEntry> _open;
    private readonly Action<string> _allow;
    private readonly Func<string, Task> _block;
    private readonly ObservableCollection<AlertListRow> _rows = new();
    private readonly WrapPanel _types = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _count = Caption("");
    private readonly SearchField _search = new() { MaxWidth = 220 };
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private AlertCategory? _category;
    private int _days = 7;

    private static readonly (int Days, string Label)[] Periods = [(1, "Oggi"), (7, "7 giorni"), (30, "30 giorni"), (0, "Tutto")];

    /// <param name="open">«Apri»: la pagina da cui viene l'avviso.</param>
    /// <param name="allow">«Consenti» su un blocco della blacklist.</param>
    /// <param name="block">«Blocca» su una destinazione da vagliare.</param>
    public AlertsView(DashboardModel model, Action<AlertEntry> open, Action<string> allow, Func<string, Task> block)
    {
        _model = model;
        _open = open;
        _allow = allow;
        _block = block;

        var periods = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (days, label) in Periods)
        {
            var b = new RadioButton { Content = label, GroupName = "alertsPeriod", IsChecked = days == _days, Margin = new Thickness(0, 0, 4, 0) };
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => { _days = days; Reload(); };
            periods.Children.Add(b);
        }
        var clear = Button("Svuota…", ClearAll);
        clear.ToolTip = "Toglie tutti gli avvisi dal centro avvisi (le pagine di origine tengono i loro elenchi)";
        var header = Header("Avvisi", _count, Inline(periods, _search, clear));

        _grid.AutoGenerateColumns = false;
        _grid.IsReadOnly = true;
        _grid.Columns.Add(TableCells.Text("Quando", nameof(AlertListRow.TimeText), nameof(AlertListRow.Time), new DataGridLength(200))); // ci sta anche «dal … al …» degli avvisi uniti
        _grid.Columns.Add(TableCells.PillColumn("Tipo", nameof(AlertListRow.Type), nameof(AlertListRow.Tone), nameof(AlertListRow.Type), new DataGridLength(120)));
        var what = TableCells.Text("Cosa è successo", nameof(AlertListRow.What), nameof(AlertListRow.What), new DataGridLength(1, DataGridLengthUnitType.Star));
        what.MinWidth = 260;
        _grid.Columns.Add(what);
        _grid.Columns.Add(TableCells.Text("Dove", nameof(AlertListRow.Place), nameof(AlertListRow.Place), new DataGridLength(270))); // «Rete › Protezione › Programmi e quote» per intero
        _grid.Columns.Add(ActionColumn());
        _grid.ItemsSource = _rows;
        TableSetup.ApplyHeaderLook(_grid);
        TableSetup.StyleRows(_grid, nameof(AlertListRow.Details));
        _grid.MouseDoubleClick += (_, _) => { if (_grid.SelectedItem is AlertListRow r) _open(r.Entry); };
        _grid.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnAction));
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not AlertListRow row) { e.Handled = true; return; }
            var menu = _grid.ContextMenu;
            menu.Items.Clear();
            menu.Items.Add(MenuGrammar.Item("Apri dove è successo", () => _open(row.Entry), bold: true));
            if (row.Entry.Address is { } address && row.Action != AlertAction.Allow &&
                System.Net.IPAddress.TryParse(address, out var ip) && IntExt.Core.Blacklists.IpClassifier.IsPublic(ip))
                menu.Items.Add(MenuGrammar.Item(DestinationBlock.MenuText, () => _ = _block(address)));
            if (row.Entry.Category == AlertCategory.NewProgram && row.Entry.Program is { } program)
            {
                var owner = Window.GetWindow(this);
                if (row.Action == AlertAction.BlockProgram && owner is not null)
                {
                    menu.Items.Add(MenuGrammar.Item($"Blocca {System.IO.Path.GetFileName(program)} in rete…", () => _ = ProgramActions.BlockAsync(owner, _model, program)));
                    menu.Items.Add(MenuGrammar.Item("Va bene (segna come conosciuto)", () => _ = ProgramActions.AcceptAsync(owner, _model, program)));
                }
                ProgramActions.AddVirusTotalItem(menu, owner, program);
                menu.Items.Add(MenuGrammar.Item("Copia il percorso del programma", () => QuickActions.Copy(program), MenuBand.Copy));
            }
            if (row.Entry.Address is { } copy)
                menu.Items.Add(MenuGrammar.Item($"Copia l'indirizzo {copy}", () => QuickActions.Copy(copy), MenuBand.Copy));
            menu.Items.Add(MenuGrammar.Item("Copia il testo dell'avviso", () => QuickActions.Copy(row.Details), MenuBand.Copy));
        };
        _grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d is not null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                if (d is DataGridRow r) { _grid.SelectedItem = r.Item; break; }
        };
        _search.Box.TextChanged += (_, _) => Reload();

        var note = Caption("Gli avvisi restano sul PC per 90 giorni, anche dopo un riavvio. Doppio clic o «Apri» per andare alla pagina da cui vengono. " +
                           "Le soglie si regolano in Impostazioni › Avvisi e soglie.", wrap: true);
        note.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(note, Dock.Bottom);
        _empty.Margin = new Thickness(4, 48, 4, 0);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.IsHitTestVisible = false;
        var gridHost = new Grid();
        gridHost.Children.Add(_grid);
        gridHost.Children.Add(_empty);
        var body = Stack(gridHost, header, _types);
        body.Children.Insert(0, note);
        Content = body;

        AlertLog.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Reload(); });
        IsVisibleChanged += (_, _) => { if (IsVisible) Reload(); };
        Reload();
    }

    private static DataGridTemplateColumn ActionColumn()
    {
        var button = new FrameworkElementFactory(typeof(Button));
        button.SetBinding(ContentControl.ContentProperty, new Binding(nameof(AlertListRow.ActionText)));
        button.SetValue(Control.PaddingProperty, new Thickness(10, 2, 10, 2));
        button.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        return new DataGridTemplateColumn
        {
            Header = "Azione", Width = new DataGridLength(110), CanUserSort = false,
            CellTemplate = new DataTemplate { VisualTree = button },
        };
    }

    /// <summary>Il centro avvisi visto da fuori (es. «Apri tutti gli avvisi» dalla Panoramica) mostra subito un tipo.</summary>
    public void ShowCategory(AlertCategory? category)
    {
        _category = category;
        Reload();
    }

    private void OnAction(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { DataContext: AlertListRow row }) return;
        e.Handled = true;
        switch (row.Action)
        {
            case AlertAction.Allow when row.Entry.Address is { } a: _allow(a); break;
            case AlertAction.Block when row.Entry.Address is { } b: _ = _block(b); break;
            case AlertAction.BlockProgram when row.Entry.Program is { } p && Window.GetWindow(this) is { } owner:
                _ = ProgramActions.BlockAsync(owner, _model, p);
                break;
            default: _open(row.Entry); break;
        }
    }

    private void ClearAll()
    {
        if (MessageBox.Show(Window.GetWindow(this)!, "Togliere tutti gli avvisi dal centro avvisi?\n\nLe decisioni prese (destinazioni bloccate o consentite) restano.",
                "InteX Sentinel", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        AlertLog.Clear();
    }

    private void Reload()
    {
        var since = _days == 0 ? DateTimeOffset.MinValue : _days == 1 ? new DateTimeOffset(DateTime.Today) : DateTimeOffset.Now.AddDays(-_days);
        var inPeriod = AlertLog.Shared.Entries.Where(e => e.Time >= since).ToList();
        BuildTypes(inPeriod);
        var text = _search.Box.Text.Trim();
        var shown = inPeriod.Where(e => (_category is null || e.Category == _category) &&
                                        (text.Length == 0 || $"{e.Title} {e.Text} {AlertLog.Label(e.Category)}".Contains(text, StringComparison.CurrentCultureIgnoreCase)));
        var pending = _model.Last?.Alerts
            .Where(a => a.Status == IntExt.Core.Ipc.VettedStatus.Pending).Select(a => a.RemoteAddress).ToHashSet() ?? [];
        var blocked = _model.Last?.Vetted
            .Where(v => v.Status == IntExt.Core.Ipc.VettedStatus.Blocked).Select(v => v.Address).ToHashSet() ?? [];
        var pendingPrograms = _model.Last?.ProgramAlerts
            .Where(a => a.Status == IntExt.Core.Programs.ProgramDecision.Pending)
            .Select(a => a.Path).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        _rows.Clear();
        foreach (var g in AlertJournal.Grouped(shown)) _rows.Add(new AlertListRow(g, pending, blocked, pendingPrograms));
        _count.Text = _rows.Count == 1 ? "1 avviso" : $"{_rows.Count:N0} avvisi";
        _empty.Text = _rows.Count > 0 ? ""
            : inPeriod.Count == 0 ? "Nessun avviso nel periodo scelto. Qui arrivano tutti gli avvisi dell'app, anche a dashboard chiusa."
            : "Nessun avviso con questo filtro.";
    }

    private void BuildTypes(List<AlertEntry> entries)
    {
        _types.Children.Clear();
        // I numeri contano le righe che la tabella mostrerebbe con quel filtro: gli avvisi uguali e vicini sono una riga sola.
        // Prima contavano gli avvisi uno per uno, e «Tutti · 19» stava sopra una tabella da «18 avvisi».
        AddType(null, $"Tutti · {AlertJournal.Grouped(entries).Count}");
        foreach (var c in Enum.GetValues<AlertCategory>())
        {
            var count = AlertJournal.Grouped(entries.Where(e => e.Category == c)).Count;
            if (c == AlertCategory.Confirmation && count == 0 && _category != c) continue; // quasi mai: solo quando serve
            AddType(c, $"{AlertLog.Label(c)} · {count}");
        }
    }

    private void AddType(AlertCategory? category, string label)
    {
        var b = new RadioButton { Content = label, GroupName = "alertsType", IsChecked = _category == category, Margin = new Thickness(0, 0, 4, 4) };
        b.SetResourceReference(StyleProperty, "Segment");
        b.Checked += (_, _) =>
        {
            if (_category == category) return;
            _category = category;
            Dispatcher.BeginInvoke(Reload);
        };
        _types.Children.Add(b);
    }
}

public enum AlertAction { Open, Allow, Block, BlockProgram }

/// <summary>Una riga del centro avvisi.</summary>
public sealed class AlertListRow
{
    public AlertListRow(AlertGroup group, IReadOnlySet<string> pending, IReadOnlySet<string> blocked, IReadOnlySet<string>? pendingPrograms = null)
    {
        Entry = group.Latest;
        Time = group.Latest.Time;
        TimeText = group.Count > 1 ? $"{DisplayUnits.When(group.First, seconds: false)} – {DisplayUnits.When(Time, seconds: false)}" : DisplayUnits.When(Time);
        Type = AlertLog.Label(Entry.Category);
        Tone = Entry.Category switch
        {
            AlertCategory.Blacklist or AlertCategory.Confirmation => "#E03E3E",
            AlertCategory.Traffic or AlertCategory.Quota => "#F59E0B",
            AlertCategory.Sensor or AlertCategory.Disk => "#B28CFF",
            AlertCategory.NewProgram => "#E8590C",
            _ => "#3987E5",
        };
        What = $"{group.Title}: {Entry.Text}";
        Details = group.Count > 1 ? $"{What}\n{group.Count} eventi uguali tra {group.First.ToLocalTime():HH:mm} e {Time.ToLocalTime():HH:mm}" : What;
        Place = AlertLog.Place(Entry);
        Action = Entry.Category == AlertCategory.Blacklist && Entry.Address is { } a
            ? pending.Contains(a) ? AlertAction.Block : blocked.Contains(a) ? AlertAction.Allow : AlertAction.Open
            : Entry.Category == AlertCategory.NewProgram && Entry.Program is { } program && pendingPrograms?.Contains(program) == true
                ? AlertAction.BlockProgram
                : AlertAction.Open;
        ActionText = Action switch { AlertAction.Allow => "Consenti", AlertAction.Block or AlertAction.BlockProgram => "Blocca…", _ => "Apri" };
    }

    public AlertEntry Entry { get; }
    public DateTimeOffset Time { get; }
    public string TimeText { get; }
    public string Type { get; }
    public string Tone { get; }
    public string What { get; }
    public string Details { get; }
    public string Place { get; }
    public AlertAction Action { get; }
    public string ActionText { get; }
}
