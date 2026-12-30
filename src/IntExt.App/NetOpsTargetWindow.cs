using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using IntExt.Core;
using IntExt.Core.NetOps;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>Grafico della latenza storica costruito dalle prove del registro: lo usano il Registro e la sua mini finestra.</summary>
public static class LatencyHistoryView
{
    /// <summary>
    /// Riempie i grafici della latenza e dei pacchetti persi con le prove date (dalla più vecchia), su un asse del tempo vero
    /// da <paramref name="from"/> a <paramref name="to"/>: ogni prova sta nel momento in cui è stata fatta. Restituisce il riepilogo.
    /// </summary>
    public static string Fill(TimePointChart latency, TimePointChart loss, IReadOnlyList<NetOpsEntry> points, DateTimeOffset from, DateTimeOffset to)
    {
        var times = points.Select(e => e.Time).ToArray();
        var avg = points.Select(e => e.AvgMs).ToArray();
        var min = points.Select(e => e.MinMs ?? e.AvgMs).ToArray();
        var max = points.Select(e => e.MaxMs ?? e.AvgMs).ToArray();
        var lost = points.Select(e => (double?)(e.LossPercent ?? 0)).ToArray();
        latency.Show(times, points.Count == 0 ? [] : [new TimePointChart.Series(L.T("net-ops-target.average-time"), ThemeManager.ColorOf(Metric.Download), avg, min, max)], from, to);
        loss.Show(times, points.Count == 0 ? [] : [new TimePointChart.Series(L.T("net-ops-target.lost"), WarnColor, lost)], from, to);
        loss.EmptyText = points.Count == 0 ? "" : L.T("net-ops-target.no-packets-lost-in-this-period");
        var measured = points.Where(e => e.AvgMs is not null).ToList();
        return measured.Count == 0 ? (points.Count > 0 ? L.T("net-ops-target.no-replies-in-this-periods-tests") : "")
            : L.T("net-ops-target.average-best-worst-average-loss", NetTarget.Ms(measured.Average(e => e.AvgMs!.Value)), NetTarget.Ms(measured.Min(e => e.MinMs ?? e.AvgMs!.Value)), NetTarget.Ms(measured.Max(e => e.MaxMs ?? e.AvgMs!.Value)), points.Average(e => e.LossPercent ?? 0), points.Where(e => e.Hops is not null).Select(e => e.Hops!.Value).Distinct().Count() is > 1 and var n
                  ? L.T("net-ops-target.route-has-changed-different-lengths", n) : "");
    }

    /// <summary>I passaggi di un traceroute del registro, uno per riga ("" se la prova non ne ha).</summary>
    public static string Hops(NetOpsEntry entry)
    {
        if (entry.HopDetails is not { Count: > 0 } hops) return "";
        var lines = hops.Select(h =>
            $"{h.Ttl,2}. {h.Address ?? "*"}" + (h.HostName is { } n ? $" ({n})" : "") + (h.Network is { } net ? $" · {net}" : "") +
            $" · {(h.AvgMs is { } ms ? NetTarget.Ms(ms) : L.T("net-ops-target.no-reply"))}" + (h.LossPercent > 0 ? L.T("net-ops-target.lost-2", h.LossPercent) : "") +
            (h.Destination ? L.T("net-ops-target.destination") : ""));
        return L.T("net-ops-target.traceroute-to", entry.Time.ToLocalTime(), entry.Target, string.Join("\n", lines));
    }
}

/// <summary>
/// Mini finestra di un bersaglio del Registro (doppio clic su una prova), come quella di una connessione: latenza storica
/// con la scelta del periodo (1 giorno … 3 mesi) e le ultime prove verso quel bersaglio, di ogni strumento.
/// Non lancia prove da sola: "Ripeti" rimanda al Net-Ops Center.
/// </summary>
public sealed class NetOpsTargetWindow : Window
{
    private const int MaxRows = 200;

    private readonly NetOpsLog _log;
    private readonly string _target;
    private readonly Action<NetOpsEntry>? _repeat;
    private readonly HistorySpanBar _span = new("netopsTargetRange", HistorySpan.Month, tabStyle: true);
    private readonly TimePointChart _latency = new() { LookKey = "netops.latency", AxisUnit = "ms", ShowTrend = true, BridgePauses = true, EmptyText = L.T("net-ops-target.no-pings-or-traceroutes-to-this"), Height = 170 };
    private readonly TimePointChart _loss = new() { LookKey = "netops.loss", PeriodLookKey = "netops.latency", DefaultStyle = HistoryChartStyle.Bars, AxisUnit = "%", Maximum = 100, EmptyText = "", Height = 80 };
    private readonly TextBlock _caption = Caption(""), _stats = Caption("", wrap: true), _hops = Caption("", wrap: true), _count = Caption("");
    /// <summary>Test di throughput verso il bersaglio (visibile solo se ce ne sono nel periodo).</summary>
    private readonly TimePointChart _throughput = new() { LookKey = "netops.throughputHistory", AxisUnit = "Mbit/s", ShowTrend = true, EmptyText = "", Height = 130 };
    private readonly TextBlock _throughputCaption = Caption("", wrap: true);
    private readonly StackPanel _throughputBox = new() { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ObservableCollection<NetOpsLogRow> _rows = new();
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 8, 0, 0) };

    public NetOpsTargetWindow(NetOpsLog log, string target, Window? owner, Action<NetOpsEntry>? repeat = null, HistorySpan? span = null)
    {
        _log = log;
        _target = target;
        _repeat = repeat;
        if (owner is not null)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        Title = L.T("net-ops-target.tests-and-latency", target);
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 820;
        Height = 680;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (span is { } s) _span.Set(s);
        _latency.HeightKey = "netopsTarget.latency";
        _loss.HeightKey = "netopsTarget.loss";
        // Zoom trascinando: i due grafici restano sullo stesso tratto.
        _latency.ZoomChanged += (f, t) => _loss.SetView(f, t);
        _loss.ZoomChanged += (f, t) => _latency.SetView(f, t);
        _latency.Format = v => NetTarget.Ms(v);
        _loss.Format = v => $"{v:0}%";
        _span.Changed += _ => Reload();
        // Intervalli reali o calendario cambiati altrove (staccato alla chiusura della finestra).
        Action periods = Reload;
        HistoryPeriods.Changed += periods;
        Closed += (_, _) => HistoryPeriods.Changed -= periods;

        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.when"), nameof(NetOpsLogRow.TimeText), nameof(NetOpsLogRow.Time), new DataGridLength(120)));
        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.tool"), nameof(NetOpsLogRow.Tool), nameof(NetOpsLogRow.Tool), new DataGridLength(110)));
        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.options"), nameof(NetOpsLogRow.Options), nameof(NetOpsLogRow.Options), new DataGridLength(100)));
        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.average"), nameof(NetOpsLogRow.AvgText), nameof(NetOpsLogRow.AvgOrder), new DataGridLength(65)));
        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.lost"), nameof(NetOpsLogRow.LossText), nameof(NetOpsLogRow.LossOrder), new DataGridLength(55)));
        _grid.Columns.Add(TableCells.Text(L.T("net-ops-target.result"), nameof(NetOpsLogRow.Summary), nameof(NetOpsLogRow.Summary), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _ = new TableSetup(_grid, _rows, null, nameof(NetOpsLogRow.Time), ListSortDirection.Descending, ownView: true);
        TableSetup.StyleRows(_grid, nameof(NetOpsLogRow.Hint), nameof(NetOpsLogRow.Bad), WarnBrush);
        _grid.SelectionChanged += (_, _) => _hops.Text = _grid.SelectedItem is NetOpsLogRow row ? LatencyHistoryView.Hops(row.Entry) : "";
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not NetOpsLogRow row || _repeat is null) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            var item = new MenuItem { Header = L.T("net-ops-target.repeat-test-in-tools") };
            item.Click += (_, _) => _repeat(row.Entry);
            _grid.ContextMenu.Items.Add(item);
        };
        _grid.ToolTip = L.T("net-ops-target.click-traceroute-to-see-its-hops");

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = target, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        header.Children.Add(_caption);
        var spanRow = new DockPanel { Margin = new Thickness(0, 10, 0, 6) };
        spanRow.Children.Add(Caption(L.T("net-ops-target.period")));
        _span.Margin = new Thickness(10, 0, 0, 0);
        spanRow.Children.Add(_span);
        header.Children.Add(spanRow);
        header.Children.Add(_latency);
        header.Children.Add(Caption(L.T("net-ops-target.packets-lost")));
        header.Children.Add(_loss);
        _stats.Margin = new Thickness(0, 4, 0, 0);
        header.Children.Add(_stats);
        _throughput.Format = v => IntExt.Core.NetOps.Iperf.IperfWire.FormatMbps(v);
        _throughputBox.Children.Add(new TextBlock { Text = L.T("net-ops-target.throughput-tests"), FontWeight = FontWeights.SemiBold });
        _throughputBox.Children.Add(_throughput);
        _throughputBox.Children.Add(_throughputCaption);
        header.Children.Add(_throughputBox);
        var tableHead = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        tableHead.Children.Add(new TextBlock { Text = L.T("net-ops-target.latest-tests-to-this-target"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        _count.Margin = new Thickness(10, 0, 0, 0);
        _count.VerticalAlignment = VerticalAlignment.Center;
        tableHead.Children.Add(_count);
        header.Children.Add(tableHead);

        _hops.Margin = new Thickness(0, 6, 0, 0);
        _hops.FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas");
        var hopsScroll = new ScrollViewer { Content = _hops, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(hopsScroll, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(hopsScroll);
        root.Children.Add(_grid);
        Content = root;

        Reload();
        NetOpsLogStore.Added += OnAdded;
        Closed += (_, _) => NetOpsLogStore.Added -= OnAdded;
    }

    private void OnAdded() => Dispatcher.BeginInvoke(Reload);

    private void Reload()
    {
        var now = DateTimeOffset.Now;
        var since = HistorySpans.Since(_span.Value, now);
        var points = _log.LatencyHistory(_target, since);
        _stats.Text = LatencyHistoryView.Fill(_latency, _loss, points, since, now);
        var pings = points.Count(e => e.Tool == NetTool.Ping);
        _caption.Text = L.T("net-ops-target.pings-traceroutes-in-chart-each-point", HistorySpans.SinceLabel(_span.Value, now), pings, points.Count - pings);

        var tests = _log.ThroughputHistory(_target, since).Where(e => e.Ok).ToList();
        _throughputBox.Visibility = tests.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _throughput.Show(tests.Select(e => e.Time).ToArray(), tests.Count == 0 ? [] :
            [new TimePointChart.Series(L.T("net-ops-target.average-speed"), ThemeManager.ColorOf(Metric.Upload), tests.Select(e => (double?)e.Throughput!.Mbps).ToArray())], since, now);
        _throughputCaption.Text = tests.Count == 0 ? "" :
            L.T("net-ops-target.tests-average-best", tests.Count, IntExt.Core.NetOps.Iperf.IperfWire.FormatMbps(tests.Average(e => e.Throughput!.Mbps)), IntExt.Core.NetOps.Iperf.IperfWire.FormatMbps(tests.Max(e => e.Throughput!.Mbps)));

        var entries = _log.Entries
            .Where(e => e.Time >= since && string.Equals(e.Target, _target, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Time).Take(MaxRows).ToList();
        _rows.Clear();
        foreach (var e in entries) _rows.Add(new NetOpsLogRow(e));
        _count.Text = entries.Count == MaxRows ? L.T("net-ops-target.last", MaxRows) : L.N("net-ops-target.test", entries.Count);
    }
}
