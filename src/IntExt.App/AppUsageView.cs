using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Processes;

namespace IntExt.App;

/// <summary>
/// Sistema · App: consumo di risorse per applicazione nel tempo (CPU, memoria, disco, rete), con i processi della
/// stessa app sommati (es. tutti i firefox.exe). I grafici mostrano le app che segui oppure, se non ne segui
/// nessuna, le più attive dell'intervallo. Sotto, la tabella di tutte le app con i valori di adesso.
/// Lo storico è in memoria e riparte a ogni avvio dell'app, come negli altri grafici.
/// </summary>
public sealed class AppUsageView : UserControl
{
    public const int MaxFollowed = 8;
    private static CultureInfo It => L.Culture;

    private readonly AppUsageMonitor? _monitor;
    private readonly UiSettings _settings;
    private readonly TextBlock _subtitle = UiParts.Caption("");
    private int _range;

    private readonly LineChart _cpu = Chart(v => v.ToString("0", It) + "%", bytes: false);
    private readonly LineChart _memory = Chart(v => ByteFormat.Format((long)v), bytes: true);
    private readonly LineChart _disk = Chart(v => ByteFormat.Format((long)v) + "/s", bytes: true);
    private readonly LineChart _net = Chart(v => ByteFormat.Format((long)v) + "/s", bytes: true);
    private readonly TextBlock _cpuNow = UiParts.Caption(""), _memoryNow = UiParts.Caption(""),
        _diskNow = UiParts.Caption(""), _netNow = UiParts.Caption(""), _appsNow = UiParts.Caption("");

    private readonly RowSync<AppUsage, AppRow> _rows;
    private readonly DataGrid _grid = new();
    private readonly SearchField _search = new() { MaxWidth = 200 };
    private readonly TableSetup _table;
    private CardBoard? _cards;

    public AppUsageView(AppUsageMonitor? monitor, UiSettings settings)
    {
        _monitor = monitor;
        _settings = settings;
        _range = RangeSelector.Valid(settings.AppChartsRangeSeconds);
        SetLooks();
        _rows = new RowSync<AppUsage, AppRow>(a => a.Key, a => new AppRow(a, IsFollowed(a.Key)), (r, a) => r.Update(a, IsFollowed(a.Key)), paced: true);

        // ---- Intestazione: titolo, quante app, intervallo ----
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        var topN = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = L.T("app-usage.how-many-apps-charts-show-when") };
        foreach (var n in new[] { 3, 5, 8 }) topN.Items.Add(new ComboBoxItem { Content = L.T("app-usage.busiest", n), Tag = n });
        topN.SelectedIndex = settings.AppChartsTopN switch { <= 3 => 0, >= 8 => 2, _ => 1 };
        topN.SelectionChanged += (_, _) =>
        {
            _settings.AppChartsTopN = (int)((ComboBoxItem)topN.SelectedItem).Tag;
            _settings.Save();
            Refresh();
        };
        right.Children.Add(topN);
        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(rangeBar);

        var header = new DockPanel { Margin = new Thickness(2, 0, 0, 12) };
        header.Children.Add(right);
        var title = new TextBlock { Text = L.T("app-usage.usage-by-application"), FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);
        _subtitle.Margin = new Thickness(14, 4, 14, 0);
        header.Children.Add(_subtitle);

        // ---- Tabella delle app ----
        _grid.Columns.Add(TableCells.Named("App", nameof(AppRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Text(L.T("app-usage.followed"), nameof(AppRow.FollowedText), nameof(AppRow.Followed), 70));
        _grid.Columns.Add(Text(L.T("app-usage.processes"), nameof(AppRow.Processes), nameof(AppRow.Processes), 70));
        _grid.Columns.Add(TableCells.Bar("CPU", nameof(AppRow.CpuText), nameof(AppRow.Cpu), new DataGridLength(120), 100));
        _grid.Columns.Add(TableCells.Bar(L.T("app-usage.memory"), nameof(AppRow.MemoryText), nameof(AppRow.Memory), new DataGridLength(130), 8.0 * 1024 * 1024 * 1024,
            fill: ChartShapes.Solid(ThemeManager.ColorOf(Metric.Memory))));
        _grid.Columns.Add(Text(L.T("app-usage.disk"), nameof(AppRow.DiskText), nameof(AppRow.Disk), 90));
        _grid.Columns.Add(Text(L.T("app-usage.network"), nameof(AppRow.NetworkText), nameof(AppRow.Network), 90));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(AppRow.Cpu), ListSortDirection.Descending).Remember("apps");
        _table.CountChanged += () => _table.ShowCount(_appsNow, _table.Counted(L.T("common.app"), L.T("common.apps")));
        TableSetup.StyleRows(_grid, nameof(AppRow.ToolTipText), highlightPath: nameof(AppRow.Followed));
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += OnContextMenuOpening;
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && _grid.SelectedItem is AppRow row) ToggleFollow(row.Key);
        };
        _grid.Margin = new Thickness(0, 10, 0, 0);
        var tableRight = new StackPanel { Orientation = Orientation.Horizontal };
        tableRight.Children.Add(new ColumnFilterButton(_table, "apps") { Margin = new Thickness(0, 0, 8, 0) });
        tableRight.Children.Add(new TablePaceBar { Margin = new Thickness(0, 0, 8, 0) });
        tableRight.Children.Add(_search);
        var appsCard = UiParts.Card(UiParts.Stack(_grid, UiParts.Header(L.T("app-usage.applications"), _appsNow, tableRight)));

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("cpu", "CPU", ChartCard("CPU", _cpuNow, _cpu)),
            ("memory", L.T("app-usage.memory"), ChartCard(L.T("app-usage.memory"), _memoryNow, _memory)),
            ("disk", L.T("app-usage.disk"), ChartCard(L.T("app-usage.disk"), _diskNow, _disk)),
            ("net", L.T("app-usage.network"), ChartCard(L.T("app-usage.network"), _netNow, _net)),
            ("apps", L.T("app-usage.applications"), appsCard),
        };
        var host = new Grid();
        Content = UiParts.Stack(host, header);

        // Le risorse dell'app (stili dei segmenti) sono raggiungibili solo quando la pagina è nell'albero visivo.
        Loaded += (_, _) =>
        {
            if (_cards is not null) return;
            RangeSelector.Build(rangeBar, "appChartsRange", _range, seconds =>
            {
                _range = seconds;
                _settings.AppChartsRangeSeconds = seconds;
                _settings.Save();
                Refresh();
            });
            _cards = new CardBoard(settings, "NavApps", host, 2, cards);
        };

        if (monitor is not null) monitor.Updated += () => { if (IsVisible) Refresh(); };
        ThemeManager.Changed += () => { if (IsVisible) Refresh(); };
        IsVisibleChanged += async (_, _) =>
        {
            _monitor?.Watch(this, IsVisible);
            if (!IsVisible) return;
            Refresh();
            if (_monitor is not null) await _monitor.PollAsync();
        };
    }

    private bool IsFollowed(string key) => _settings.FollowedApps.Contains(key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Chiavi dei grafici per il tasto destro; i colori di un'app valgono in tutti e quattro.</summary>
    private void SetLooks()
    {
        foreach (var (chart, key) in new[] { (_cpu, "apps.cpu"), (_memory, "apps.memory"), (_disk, "apps.disk"), (_net, "apps.net") })
        {
            chart.LookKey = key;
            chart.ColorScope = "apps";
        }
    }

    // Altezza minima: sul portatile i quattro grafici si dividevano quello che restava sopra la tabella, circa 45 px
    // l'uno, con i numeri dell'asse uno sopra l'altro. Adesso tengono la loro altezza e la pagina scorre.
    private static LineChart Chart(Func<double, string> format, bool bytes) => new()
    {
        MinHeight = 150,
        Margin = new Thickness(0, 10, 0, 0),
        ByteScale = bytes,
        Format = format,
        EmptyText = L.T("app-usage.no-usage-in-this-period"),
    };

    private static Border ChartCard(string title, TextBlock now, LineChart chart) =>
        UiParts.Card(UiParts.Stack(chart, UiParts.Header(title, now)));

    private static DataGridTextColumn Text(string header, string path, string sortBy, double width) =>
        new() { Header = header, Binding = new System.Windows.Data.Binding(path), SortMemberPath = sortBy, Width = new DataGridLength(width) };

    private void Refresh()
    {
        if (_monitor is null)
        {
            _subtitle.Text = L.T("app-usage.process-data-not-available");
            return;
        }
        var history = _monitor.History;
        var span = MetricChart.Span(_range);
        var followed = _settings.FollowedApps.Where(history.Contains).ToList();
        _subtitle.Text = _monitor.Error
            ?? (followed.Count > 0 ? L.N("app-usage.app-followed", followed.Count) : L.T("app-usage.busiest-for-each-resource", _settings.AppChartsTopN)) +
               (history.SecondsCollected >= _range
                   ? L.T("app-usage.last", span)
                   : L.T("app-usage.last-available-so-far", span, MetricChart.Span(Math.Max(1, history.SecondsCollected)), history.SeededSeconds > 0 ? L.T("app-usage.busiest-apps-from-saved-history-too") : ""));

        Plot(_cpu, _cpuNow, UsageMetric.Cpu, followed, v => v.ToString("0.#", It) + "%");
        Plot(_memory, _memoryNow, UsageMetric.Memory, followed, v => ByteFormat.Format((long)v));
        Plot(_disk, _diskNow, UsageMetric.Disk, followed, v => ByteFormat.Rate(v));
        Plot(_net, _netNow, UsageMetric.Network, followed, v => ByteFormat.Rate(v));

        _rows.Apply(_monitor.LatestApps);
    }

    private void Plot(LineChart chart, TextBlock now, UsageMetric metric, List<string> followed, Func<double, string> format)
    {
        var history = _monitor!.History;
        var keys = followed.Count > 0 ? followed : history.Top(metric, _range, _settings.AppChartsTopN);
        var colors = ThemeManager.Series;
        var series = new List<ChartSeries>();
        var capacity = 2;
        foreach (var key in keys)
        {
            if (history.Range(key, metric, _range) is not { } range) continue;
            capacity = Math.Max(capacity, range.Capacity);
            series.Add(ChartSeries.From(Label(history.NameOf(key)), range, colors[series.Count % colors.Length]));
        }
        chart.Capacity = capacity;
        chart.TimeSpanLabel = L.T("common.ago", MetricChart.Span(_range));
        chart.RangeSeconds = _range;
        chart.StepSeconds = SampleSteps.For(_range);
        chart.Series = series;
        chart.InvalidateVisual();

        // Tuple (tipo valore): MaxBy su un elenco vuoto lancia un'eccezione, quindi se non c'è nulla si usa default.
        var withStats = keys.Select(k => (Key: k, Stats: history.Stats(k, metric, _range))).Where(t => t.Stats is not null).ToList();
        var top = withStats.Count == 0 ? default : withStats.MaxBy(t => t.Stats!.Value.Average);
        now.Text = top.Stats is { } stats
            ? L.T("app-usage.highest-average-average-peak", Label(history.NameOf(top.Key)), format(stats.Average), format(stats.Max))
            : "";
    }

    /// <summary>"firefox.exe" → "firefox", per legende più corte.</summary>
    private static string Label(string name) =>
        name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    // ---------------- Seguire le app ----------------

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_grid.SelectedItem is not AppRow row) { e.Handled = true; return; }
        var menu = _grid.ContextMenu!;
        menu.Items.Clear();
        var followed = IsFollowed(row.Key);
        var follow = new MenuItem
        {
            Header = followed ? L.T("app-usage.stop-following", row.Name) : L.T("app-usage.follow-in-charts", row.Name),
            IsEnabled = followed || _settings.FollowedApps.Count < MaxFollowed,
        };
        follow.Click += (_, _) => ToggleFollow(row.Key);
        menu.Items.Add(follow);
        if (_settings.FollowedApps.Count > 0)
        {
            var clear = new MenuItem { Header = L.T("app-usage.stop-following-all-apps-back-to") };
            clear.Click += (_, _) =>
            {
                _settings.FollowedApps.Clear();
                _settings.Save();
                RefreshFollowed();
            };
            menu.Items.Add(clear);
        }
        menu.Items.Add(new Separator());
        var open = new MenuItem { Header = L.T("app-usage.open-file-location"), IsEnabled = row.Path is not null };
        open.Click += (_, _) => OpenFolder(row.Path);
        menu.Items.Add(open);
    }

    private void ToggleFollow(string key)
    {
        var existing = _settings.FollowedApps.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) _settings.FollowedApps.Remove(existing);
        else if (_settings.FollowedApps.Count < MaxFollowed) _settings.FollowedApps.Add(key);
        else return;
        _settings.Save();
        RefreshFollowed();
    }

    private void RefreshFollowed()
    {
        foreach (var row in _rows.Rows) row.SetFollowed(IsFollowed(row.Key));
        if (_monitor is not null) _monitor.History.Pinned = _settings.FollowedApps;
        Refresh();
    }

    private void OpenFolder(string? path)
    {
        if (path is null) return;
        try
        {
            Process.Start(new ProcessStartInfo(WindowsPrograms.Explorer, $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("app-usage.couldnt-open-folder", ex.Message), "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

/// <summary>Una riga della tabella di Sistema · App.</summary>
public sealed class AppRow(AppUsage app, bool followed) : LiveRow, ISearchable
{
    private static CultureInfo It => L.Culture;
    private AppUsage _app = app;

    public string Key => _app.Key;
    public string Name => _app.Name;
    public string? Path => _app.Path;
    public int Processes => _app.Processes;
    public bool Followed { get; private set; } = followed;
    public string FollowedText => Followed ? "★" : "";

    public double Cpu => _app.Cpu;
    public string CpuText => _app.Cpu < 0.05 ? "0" : _app.Cpu.ToString(_app.Cpu < 10 ? "0.0" : "0", It) + "%";
    public double Memory => _app.Memory;
    public string MemoryText => ByteFormat.Format((long)_app.Memory);
    public double Disk => _app.Disk;
    public string DiskText => _app.Disk < 1 ? "0" : ByteFormat.Rate(_app.Disk);
    public double Network => _app.Network;
    public string NetworkText => _app.Network < 1 ? "0" : ByteFormat.Rate(_app.Network);

    public string ToolTipText =>
        $"{Name} · {Processes} {(Processes == 1 ? L.T("app-usage.process") : L.T("app-usage.processes-2"))}\n" +
        (Path ?? L.T("app-usage.path-cant-be-read-system-or")) +
        (Followed ? L.T("app-usage.followed-in-charts") : "");

    public string SearchText => $"{Name} {Path}";

    public void Update(AppUsage app, bool followed)
    {
        if (app == _app && followed == Followed) return;
        _app = app;
        Followed = followed;
        RaiseAll();
    }

    public void SetFollowed(bool followed)
    {
        if (followed == Followed) return;
        Followed = followed;
        RaiseAll();
    }
}
