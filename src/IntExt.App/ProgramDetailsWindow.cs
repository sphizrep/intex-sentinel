using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.Core;
using IntExt.Core.Ipc;

namespace IntExt.App;

/// <summary>Dettagli di un programma: traffico nel tempo (intervallo selezionabile), totali e connessioni aperte.</summary>
public sealed class ProgramDetailsWindow : Window
{
    private readonly DashboardModel _model;
    private readonly string _program;
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
    private readonly TextBlock _subtitle = new() { Opacity = 0.7, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly LineChart _chart = new() { Height = 220, Margin = new Thickness(0, 8, 0, 0), LookKey = "details.program" };
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly TableSetup _table;
    private readonly TextBlock _tableCount = new() { Opacity = 0.7, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private int _range;

    public ProgramDetailsWindow(DashboardModel model, UiSettings settings, string program, Window owner)
    {
        _model = model;
        _program = program;
        Owner = owner;
        Icon = owner.Icon;
        Title = L.T("program-details.program-details", program);
        Width = 860;
        Height = 700;
        MinWidth = 560;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        _range = RangeSelector.Valid(settings.TrafficRangeSeconds);

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal };
        var rangeRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(rangeBar, Dock.Right);
        rangeRow.Children.Add(rangeBar);
        rangeRow.Children.Add(new TextBlock { Text = L.T("program-details.traffic-over-time"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        rangeRow.Children.Add(_subtitle);

        _grid.Columns.Add(Column(L.T("program-details.remote-ip"), nameof(ConnectionRow.RemoteAddress), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Column(L.T("program-details.port"), nameof(ConnectionRow.RemotePort), 65));
        _grid.Columns.Add(Column("Host", nameof(ConnectionRow.Host), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Column(L.T("program-details.state"), nameof(ConnectionRow.State), 105));
        _grid.Columns.Add(Column(L.T("program-details.sent"), nameof(ConnectionRow.Sent), 85, nameof(ConnectionRow.BytesSent)));
        _grid.Columns.Add(Column(L.T("program-details.received"), nameof(ConnectionRow.Received), 85, nameof(ConnectionRow.BytesReceived)));
        _grid.Columns.Add(Column("Blacklist", nameof(ConnectionRow.Blacklists), 110));

        // Le stesse righe della pagina Connessioni, in una vista propria filtrata sul programma: si aggiornano
        // sul posto (niente elenco ricostruito ogni 2 secondi), con ordinamento, selezione e scorrimento che restano.
        _table = new TableSetup(_grid, model.Connections.Rows, null, nameof(ConnectionRow.RemoteAddress),
            System.ComponentModel.ListSortDirection.Ascending, ownView: true);
        _table.SetExtraFilter(o => o is ConnectionRow r && string.Equals(r.Program, _program, StringComparison.OrdinalIgnoreCase));
        _table.CountChanged += UpdateCount;
        _grid.MouseDoubleClick += (_, _) =>
        {
            if (_grid.SelectedItem is ConnectionRow row) new ConnectionDetailsWindow(_model, row.Dto, this).Show();
        };
        _grid.ToolTip = L.T("program-details.double-click-connection-for-its-chart");

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = program, FontSize = 22, FontWeight = FontWeights.SemiBold });
        header.Children.Add(_info);
        header.Children.Add(rangeRow);
        header.Children.Add(_chart);
        var tableRow = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var pace = new TablePaceBar();
        DockPanel.SetDock(pace, Dock.Right);
        tableRow.Children.Add(pace);
        tableRow.Children.Add(new TextBlock { Text = L.T("program-details.open-connections"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        tableRow.Children.Add(_tableCount);
        header.Children.Add(tableRow);

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(_grid);
        Content = root;

        RangeSelector.Build(rangeBar, "programRange", _range, seconds => { _range = seconds; Refresh(); });
        model.Updated += OnUpdated;
        Closed += (_, _) => model.Updated -= OnUpdated;
        Loaded += (_, _) => Refresh();
    }

    private static DataGridTextColumn Column(string header, string path, DataGridLength width, string? sortBy = null) =>
        new() { Header = header, Binding = new Binding(path), Width = width, SortMemberPath = sortBy ?? path };

    private void OnUpdated(Snapshot s) => Refresh();

    private void UpdateCount() =>
        _table.ShowCount(_tableCount, _model.Connections.Rows.Count(r => !r.IsGone && string.Equals(r.Program, _program, StringComparison.OrdinalIgnoreCase))
            .ToString("N0"));

    private void Refresh()
    {
        var connections = _model.Connections.Rows
            .Where(r => !r.IsGone && string.Equals(r.Program, _program, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var path = connections.Select(c => c.ProgramPath).FirstOrDefault(p => p is not null);
        var pids = connections.Select(c => c.ProcessId).Distinct().OrderBy(p => p).ToList();
        _model.Rates.Totals.TryGetValue(_program, out var totals);
        _info.Text =
            L.T("program-details.since-app-was-opened-sent-received", path is null ? "" : path + "\n", pids.Count == 0 ? L.T("program-details.no-open-connections-at-moment") : $"PID {string.Join(", ", pids)} · {L.N("program-details.open-connection", connections.Count)}", ByteFormat.Format(totals.Sent), ByteFormat.Format(totals.Received));

        var span = MetricChart.Span(_range);
        _subtitle.Text = L.T("program-details.last", span);
        var r = _model.Rates.ProgramRange(_program, _range);
        _chart.TimeSpanLabel = L.T("common.ago", span);
        _chart.RangeSeconds = _range;
        if (r is { } v)
        {
            _chart.Capacity = v.Sent.Capacity;
            _chart.StepSeconds = v.Sent.StepSeconds;
            _chart.Series =
            [
                ChartSeries.From(L.T("program-details.sent"), v.Sent, ChartPalette.Sent),
                ChartSeries.From(L.T("program-details.received"), v.Received, ChartPalette.Received),
            ];
        }
        else
        {
            _chart.Series = [];
        }
        UpdateCount();
    }
}
