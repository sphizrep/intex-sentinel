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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    private readonly AppUsageMonitor? _monitor;
    private readonly UiSettings _settings;
    private readonly TextBlock _subtitle = UiParts.Caption("");
    private int _range;

    private readonly LineChart _cpu = Chart(v => v.ToString("0", It) + " %", bytes: false);
    private readonly LineChart _memory = Chart(v => ByteFormat.Format((long)v), bytes: true);
    private readonly LineChart _disk = Chart(v => ByteFormat.Format((long)v) + "/s", bytes: true);
    private readonly LineChart _net = Chart(v => ByteFormat.Format((long)v) + "/s", bytes: true);
    private readonly TextBlock _cpuNow = UiParts.Caption(""), _memoryNow = UiParts.Caption(""),
        _diskNow = UiParts.Caption(""), _netNow = UiParts.Caption(""), _appsNow = UiParts.Caption("");

    private readonly RowSync<AppUsage, AppRow> _rows;
    private readonly DataGrid _grid = new();
    private readonly SearchField _search = new() { Width = 200 };
    private readonly TableSetup _table;
    private CardBoard? _cards;

    public AppUsageView(AppUsageMonitor? monitor, UiSettings settings, LayoutStore layout)
    {
        _monitor = monitor;
        _settings = settings;
        _range = RangeSelector.Valid(settings.AppChartsRangeSeconds);
        SetLooks();
        _rows = new RowSync<AppUsage, AppRow>(a => a.Key, a => new AppRow(a, IsFollowed(a.Key)), (r, a) => r.Update(a, IsFollowed(a.Key)), paced: true);

        // ---- Intestazione: titolo, quante app, intervallo, Layout ----
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(right, Dock.Right);
        var topN = new ComboBox { MinWidth = 120, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Quante app mostrare nei grafici quando non ne segui nessuna" };
        foreach (var n in new[] { 3, 5, 8 }) topN.Items.Add(new ComboBoxItem { Content = $"Le {n} più attive", Tag = n });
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
        var layoutSlot = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Insert(0, layoutSlot);

        var header = new DockPanel { Margin = new Thickness(2, 0, 0, 12) };
        header.Children.Add(right);
        var title = new TextBlock { Text = "Consumi per applicazione", FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(title, Dock.Left);
        header.Children.Add(title);
        _subtitle.Margin = new Thickness(14, 4, 14, 0);
        header.Children.Add(_subtitle);

        // ---- Tabella delle app ----
        _grid.Columns.Add(TableCells.Named("App", nameof(AppRow.Name), new DataGridLength(1.4, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Text("Seguita", nameof(AppRow.FollowedText), nameof(AppRow.Followed), 70));
        _grid.Columns.Add(Text("Processi", nameof(AppRow.Processes), nameof(AppRow.Processes), 70));
        _grid.Columns.Add(TableCells.Bar("CPU", nameof(AppRow.CpuText), nameof(AppRow.Cpu), new DataGridLength(120), 100));
        _grid.Columns.Add(TableCells.Bar("Memoria", nameof(AppRow.MemoryText), nameof(AppRow.Memory), new DataGridLength(130), 8.0 * 1024 * 1024 * 1024,
            fill: ChartShapes.Solid(ThemeManager.ColorOf(Metric.Memory))));
        _grid.Columns.Add(Text("Disco", nameof(AppRow.DiskText), nameof(AppRow.Disk), 90));
        _grid.Columns.Add(Text("Rete", nameof(AppRow.NetworkText), nameof(AppRow.Network), 90));
        _table = new TableSetup(_grid, _rows.Rows, _search, nameof(AppRow.Cpu), ListSortDirection.Descending).Remember("apps");
        _table.CountChanged += () => _appsNow.Text = _table.CountText + " app" + _table.Note;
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
        var hint = UiParts.Caption("Doppio clic o tasto destro su un'app per seguirla nei grafici (al massimo " + MaxFollowed + "). " +
                                   "I processi dello stesso programma sono sommati.", wrap: true);
        hint.Margin = new Thickness(0, 6, 0, 0);
        var appsCard = UiParts.Card(UiParts.Stack(_grid, UiParts.Header("Applicazioni", _appsNow, tableRight), hint));

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("cpu", "CPU per app", ChartCard("CPU", _cpuNow, _cpu)),
            ("memory", "Memoria per app", ChartCard("Memoria", _memoryNow, _memory)),
            ("disk", "Disco per app", ChartCard("Disco", _diskNow, _disk)),
            ("net", "Rete per app", ChartCard("Rete", _netNow, _net)),
            ("apps", "Tabella delle app", appsCard),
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
            _cards = new CardBoard(settings, layout, "appcharts", host, 2, cards);
            layoutSlot.Content = _cards.CreateButton();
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

    private static LineChart Chart(Func<double, string> format, bool bytes) => new()
    {
        Margin = new Thickness(0, 10, 0, 0),
        ByteScale = bytes,
        Format = format,
        EmptyText = "Nessun consumo nel periodo",
    };

    private static Border ChartCard(string title, TextBlock now, LineChart chart) =>
        UiParts.Card(UiParts.Stack(chart, UiParts.Header(title, now)));

    private static DataGridTextColumn Text(string header, string path, string sortBy, double width) =>
        new() { Header = header, Binding = new System.Windows.Data.Binding(path), SortMemberPath = sortBy, Width = new DataGridLength(width) };

    private void Refresh()
    {
        if (_monitor is null)
        {
            _subtitle.Text = "Dati dei processi non disponibili.";
            return;
        }
        var history = _monitor.History;
        var span = MetricChart.Span(_range);
        var followed = _settings.FollowedApps.Where(history.Contains).ToList();
        _subtitle.Text = _monitor.Error
            ?? (followed.Count > 0 ? $"{followed.Count} app seguite" : $"le {_settings.AppChartsTopN} più attive di ogni risorsa") +
               (history.SecondsCollected >= _range
                   ? $" · ultimi {span}"
                   : $" · ultimi {span}, disponibili finora {MetricChart.Span(Math.Max(1, history.SecondsCollected))}" +
                     (history.SeededSeconds > 0 ? " (le app più attive anche dallo storico salvato)" : ""));

        Plot(_cpu, _cpuNow, UsageMetric.Cpu, followed, v => v.ToString("0.#", It) + " %");
        Plot(_memory, _memoryNow, UsageMetric.Memory, followed, v => ByteFormat.Format((long)v));
        Plot(_disk, _diskNow, UsageMetric.Disk, followed, v => ByteFormat.Rate(v));
        Plot(_net, _netNow, UsageMetric.Network, followed, v => ByteFormat.Rate(v));

        _rows.Apply(_monitor.LatestApps);
    }

    private void Plot(LineChart chart, TextBlock now, UsageMetric metric, IReadOnlyList<string> followed, Func<double, string> format)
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
        chart.TimeSpanLabel = $"{MetricChart.Span(_range)} fa";
        chart.RangeSeconds = _range;
        chart.StepSeconds = SampleSteps.For(_range);
        chart.Series = series;
        chart.InvalidateVisual();

        // Tuple (tipo valore): MaxBy su un elenco vuoto lancia un'eccezione, quindi se non c'è nulla si usa default.
        var withStats = keys.Select(k => (Key: k, Stats: history.Stats(k, metric, _range))).Where(t => t.Stats is not null).ToList();
        var top = withStats.Count == 0 ? default : withStats.MaxBy(t => t.Stats!.Value.Average);
        now.Text = top.Stats is { } stats
            ? $"più alta in media: {Label(history.NameOf(top.Key))} · media {format(stats.Average)} · picco {format(stats.Max)}"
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
            Header = followed ? $"Smetti di seguire {row.Name}" : $"Segui {row.Name} nei grafici",
            IsEnabled = followed || _settings.FollowedApps.Count < MaxFollowed,
        };
        follow.Click += (_, _) => ToggleFollow(row.Key);
        menu.Items.Add(follow);
        if (_settings.FollowedApps.Count > 0)
        {
            var clear = new MenuItem { Header = "Non seguire più nessuna app (torna alle più attive)" };
            clear.Click += (_, _) =>
            {
                _settings.FollowedApps.Clear();
                _settings.Save();
                RefreshFollowed();
            };
            menu.Items.Add(clear);
        }
        menu.Items.Add(new Separator());
        var open = new MenuItem { Header = "Apri percorso del file", IsEnabled = row.Path is not null };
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
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Impossibile aprire la cartella: {ex.Message}", "InteX Sentinel",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

/// <summary>Una riga della tabella di Sistema · App.</summary>
public sealed class AppRow(AppUsage app, bool followed) : LiveRow, ISearchable
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private AppUsage _app = app;

    public string Key => _app.Key;
    public string Name => _app.Name;
    public string? Path => _app.Path;
    public int Processes => _app.Processes;
    public bool Followed { get; private set; } = followed;
    public string FollowedText => Followed ? "★" : "";

    public double Cpu => _app.Cpu;
    public string CpuText => _app.Cpu < 0.05 ? "0" : _app.Cpu.ToString(_app.Cpu < 10 ? "0.0" : "0", It) + " %";
    public double Memory => _app.Memory;
    public string MemoryText => ByteFormat.Format((long)_app.Memory);
    public double Disk => _app.Disk;
    public string DiskText => _app.Disk < 1 ? "0" : ByteFormat.Rate(_app.Disk);
    public double Network => _app.Network;
    public string NetworkText => _app.Network < 1 ? "0" : ByteFormat.Rate(_app.Network);

    public string ToolTipText =>
        $"{Name} · {Processes} {(Processes == 1 ? "processo" : "processi")}\n" +
        (Path ?? "Percorso non leggibile (processo di sistema o protetto)") +
        (Followed ? "\nSeguita nei grafici (doppio clic per smettere)" : "\nDoppio clic per seguirla nei grafici");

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
