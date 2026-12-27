using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core.Ipc;
using IntExt.Core.Security;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// La pagina «Avvisi» con le sue due viste (1.2.8): il centro avvisi e il registro delle azioni. A ogni apertura si parte
/// dagli avvisi.
/// </summary>
public sealed class AlertsPageView : UserControl, ICustomizeHost
{
    /// <summary>Il posto del pulsante «Personalizza»: in fondo alla riga delle due viste.</summary>
    private readonly Border _customizeSlot = new()
    {
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Visibility = Visibility.Collapsed,
    };
    Decorator ICustomizeHost.CustomizeSlot => _customizeSlot;

    public AlertsPageView(AlertsView alerts, ActionLogView actions)
    {
        actions.Visibility = Visibility.Collapsed;
        var showAlerts = View("Avvisi", true);
        var showActions = View("Registro azioni", false);
        showActions.ToolTip = "Che cosa è stato bloccato, sbloccato, fermato o cambiato, quando e da chi";
        showAlerts.Checked += (_, _) => Show(alerts, actions);
        showActions.Checked += (_, _) => Show(actions, alerts);
        var views = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        views.Children.Add(showAlerts);
        views.Children.Add(showActions);
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_customizeSlot, Dock.Right);
        row.Children.Add(_customizeSlot);
        row.Children.Add(views);
        var body = new Grid();
        body.Children.Add(alerts);
        body.Children.Add(actions);
        Content = Stack(body, row);
        IsVisibleChanged += (_, _) => { if (!IsVisible) showAlerts.IsChecked = true; };
        _showActions = showActions;
    }

    private readonly RadioButton _showActions;

    /// <summary>Passa al registro delle azioni.</summary>
    public void ShowActions() => _showActions.IsChecked = true;

    private static RadioButton View(string label, bool selected)
    {
        var b = new RadioButton { Content = label, GroupName = "alertsView", IsChecked = selected, Margin = new Thickness(0, 0, 4, 0) };
        b.SetResourceReference(StyleProperty, "Segment");
        return b;
    }

    private static void Show(UIElement shown, UIElement hidden)
    {
        hidden.Visibility = Visibility.Collapsed;
        shown.Visibility = Visibility.Visible;
    }
}

/// <summary>
/// Registro delle azioni (1.2.8): che cosa è stato fatto con i permessi del servizio, da chi e con quale esito. Lo scrive il
/// servizio in una cartella che solo gli amministratori possono aprire: qui si può solo leggere.
/// </summary>
public sealed class ActionLogView : UserControl
{
    private readonly DashboardModel _model;
    private readonly ObservableCollection<ActionListRow> _rows = new();
    private readonly TextBlock _count = Caption("");
    private readonly TextBlock _empty = Caption("", wrap: true);
    private readonly SearchField _search = new() { MaxWidth = 220 };
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private IReadOnlyList<ActionEntry> _entries = [];
    private string? _problem;
    private int _days = 30;
    private int _reading;

    private static readonly (int Days, string Label)[] Periods = [(1, "Oggi"), (7, "7 giorni"), (30, "30 giorni"), (0, "Tutto")];

    public ActionLogView(DashboardModel model)
    {
        _model = model;
        var periods = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (days, label) in Periods)
        {
            var b = new RadioButton { Content = label, GroupName = "actionsPeriod", IsChecked = days == _days, Margin = new Thickness(0, 0, 4, 0) };
            b.SetResourceReference(StyleProperty, "Segment");
            b.Checked += (_, _) => { _days = days; Fill(); };
            periods.Children.Add(b);
        }
        var refresh = Button("Aggiorna", () => _ = LoadAsync());
        var header = Header("Registro azioni", _count, Inline(periods, _search, refresh));

        _grid.AutoGenerateColumns = false;
        _grid.IsReadOnly = true;
        _grid.Columns.Add(TableCells.Text("Quando", nameof(ActionListRow.TimeText), nameof(ActionListRow.Time), new DataGridLength(150)));
        _grid.Columns.Add(TableCells.PillColumn("Chi", nameof(ActionListRow.Who), nameof(ActionListRow.WhoTone), nameof(ActionListRow.Who), new DataGridLength(90)));
        _grid.Columns.Add(TableCells.Text("Azione", nameof(ActionListRow.Action), nameof(ActionListRow.Action), new DataGridLength(260)));
        var target = TableCells.Text("Su cosa", nameof(ActionListRow.Target), nameof(ActionListRow.Target), new DataGridLength(1, DataGridLengthUnitType.Star));
        target.MinWidth = 220;
        _grid.Columns.Add(target);
        _grid.Columns.Add(TableCells.PillColumn("Esito", nameof(ActionListRow.Outcome), nameof(ActionListRow.OutcomeTone), nameof(ActionListRow.Outcome), new DataGridLength(120)));
        _grid.ItemsSource = _rows;
        TableSetup.ApplyHeaderLook(_grid);
        TableSetup.StyleRows(_grid, nameof(ActionListRow.Details));
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not ActionListRow row) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            _grid.ContextMenu.Items.Add(MenuGrammar.Item("Copia la riga", () => QuickActions.Copy(row.Details), MenuBand.Copy));
        };
        _search.Box.TextChanged += (_, _) => Fill();

        var note = Caption("Lo scrive il servizio e resta per un anno: dall'app si può solo leggere, non cancellare. " +
                           "«Tu» è chi usa InteX Sentinel su questo PC, «Scudo» e «Quota» sono i blocchi scattati da soli.", wrap: true);
        note.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(note, Dock.Bottom);
        _empty.Margin = new Thickness(4, 48, 4, 0);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.IsHitTestVisible = false;
        var gridHost = new Grid();
        gridHost.Children.Add(_grid);
        gridHost.Children.Add(_empty);
        var body = Stack(gridHost, header);
        body.Children.Insert(0, note);
        Content = body;

        IsVisibleChanged += (_, _) => { if (IsVisible) _ = LoadAsync(); };
    }

    private async Task LoadAsync()
    {
        var reading = ++_reading;
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetActionLog));
        if (reading != _reading) return; // nel frattempo è partita una lettura più recente
        _problem = response switch
        {
            null => "Il servizio non risponde: il registro si può leggere solo quando è in esecuzione.",
            { Ok: false } => response.Error ?? "Il registro non è leggibile.",
            _ => null,
        };
        _entries = response?.Actions ?? [];
        Fill();
    }

    private void Fill()
    {
        var since = _days == 0 ? DateTimeOffset.MinValue : _days == 1 ? new DateTimeOffset(DateTime.Today) : DateTimeOffset.Now.AddDays(-_days);
        var inPeriod = _entries.Where(e => e.Time >= since).Select(e => new ActionListRow(e)).ToList();
        var text = _search.Box.Text.Trim();
        _rows.Clear();
        foreach (var row in inPeriod)
            if (text.Length == 0 || $"{row.Who} {row.Details}".Contains(text, StringComparison.CurrentCultureIgnoreCase))
                _rows.Add(row);
        _count.Text = _rows.Count == 1 ? "1 azione" : $"{_rows.Count:N0} azioni";
        _empty.Text = _rows.Count > 0 ? ""
            : _problem ?? (inPeriod.Count == 0
                ? "Nessuna azione nel periodo scelto. Qui arrivano blocchi, sblocchi, servizi fermati e le altre modifiche."
                : "Nessuna azione con questo filtro.");
    }
}

/// <summary>Una riga del registro delle azioni.</summary>
public sealed class ActionListRow(ActionEntry entry)
{
    public DateTimeOffset Time => entry.Time;
    public string TimeText => DisplayUnits.When(entry.Time);
    public string Who => entry.Origin switch { ActionOrigin.Shield => "Scudo", ActionOrigin.Quota => "Quota", _ => "Tu" };
    public string WhoTone => entry.Origin switch { ActionOrigin.Shield => "#B28CFF", ActionOrigin.Quota => "#F59E0B", _ => "#3987E5" };
    public string Action => entry.Action;
    public string Target => entry.Target;
    public string Outcome => entry.Error is null ? "Riuscita" : "Non riuscita";
    public string OutcomeTone => entry.Error is null ? "#2FA36B" : "#E03E3E";
    public string Details => $"{TimeText} · {Action}: {Target}" + (entry.Error is null ? "" : $"\nNon riuscita: {entry.Error}");
}
