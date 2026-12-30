using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using IntExt.Core.Resources;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Mini finestra di un'app di Sistema · Storico (doppio clic), come quella di una connessione: CPU, memoria, disco e rete
/// dell'app nel periodo scelto (1 giorno … 3 mesi). La pagina dello storico resta com'è.
/// </summary>
public sealed class AppHistoryWindow : Window
{
    private static CultureInfo It => L.Culture;

    private readonly DashboardModel _model;
    private readonly string _app;
    private readonly HistorySpanBar _span;
    private readonly ResourceChart _cpu = Chart("syshistory.cpu"), _memory = Chart("syshistory.memory"), _disk = Chart("syshistory.disk"), _net = Chart("syshistory.net");
    private readonly TextBlock _cpuCaption = Caption(""), _memoryCaption = Caption(""), _diskCaption = Caption(""), _netCaption = Caption("");
    private readonly TextBlock _period = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 190, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _summary = Caption("", wrap: true), _status = Caption("", wrap: true);
    private readonly HistoryAnchor _anchor;
    private bool _loading;
    private readonly HistoryViewState _view = new("appHistoryView");

    public AppHistoryWindow(DashboardModel model, string app, string name, HistorySpan span, DateTime anchor, Window? owner)
    {
        _model = model;
        _app = app;
        _anchor = new HistoryAnchor(anchor);
        if (owner is not null)
        {
            Owner = owner;
            Icon = owner.Icon;
        }
        Title = L.T("app-history.resource-history", name);
        SetResourceReference(BackgroundProperty, "AppPageBrush");
        Width = 1000; // periodi e «◀ periodo ▶ Oggi» sulla prima riga, la vista dei grafici sulla seconda
        Height = 720;
        MinWidth = 600;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _span = new HistorySpanBar("appHistorySpan", span);
        _span.Changed += async _ => { _view.Reset(quiet: true); await LoadAsync(); };
        // Intervalli reali o calendario cambiati altrove: si riparte da adesso (staccato alla chiusura della finestra).
        Action periods = async () => { _anchor.Today(); _view.Reset(quiet: true); await LoadAsync(); };
        HistoryPeriods.Changed += periods;
        Closed += (_, _) => HistoryPeriods.Changed -= periods;

        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = name, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (app != name) header.Children.Add(Caption(app, wrap: true));
        var bar = new FlowBar { Margin = new Thickness(0, 10, 0, 0) };
        bar.Children.Add(Inset(_span));
        bar.Children.Add(Together(
            Button("◀", async () => { _anchor.Move(_span.Value, -1); _view.Reset(quiet: true); await LoadAsync(); }),
            _period,
            Button("▶", async () => { _anchor.Move(_span.Value, 1); _view.Reset(quiet: true); await LoadAsync(); }),
            Button(L.T("app-history.today"), async () => { _anchor.Today(); _view.Reset(quiet: true); await LoadAsync(); })));
        bar.Children.Add(_view.Bar());
        foreach (var c in new[] { _cpu, _memory, _disk, _net }) _view.Attach(c);
        _view.Changed += async () => await LoadAsync();
        header.Children.Add(bar);
        _summary.Margin = new Thickness(0, 10, 0, 6);
        header.Children.Add(_summary);

        var charts = new Grid();
        charts.ColumnDefinitions.Add(new ColumnDefinition());
        charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        charts.ColumnDefinitions.Add(new ColumnDefinition());
        charts.RowDefinitions.Add(new RowDefinition());
        charts.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        charts.RowDefinitions.Add(new RowDefinition());
        charts.Children.Add(At(ChartCard("CPU", _cpuCaption, _cpu), 0, 0));
        charts.Children.Add(At(ChartCard(L.T("app-history.memory"), _memoryCaption, _memory), 0, 2));
        charts.Children.Add(At(ChartCard(L.T("app-history.disk"), _diskCaption, _disk), 2, 0));
        charts.Children.Add(At(ChartCard(L.T("app-history.network"), _netCaption, _net), 2, 2));

        var root = new DockPanel { Margin = new Thickness(20) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        _status.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(header);
        root.Children.Add(_status);
        root.Children.Add(charts);
        Content = root;
        Loaded += async (_, _) => await LoadAsync();
    }

    private static ResourceChart Chart(string look) => new() { MinHeight = 90, Margin = new Thickness(0, 8, 0, 0), LookKey = look };

    private static Border ChartCard(string title, TextBlock caption, ResourceChart chart)
    {
        var body = new DockPanel();
        var head = Header(title, caption);
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(chart);
        return Card(body);
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var span = _span.Value;
            var (start, end) = HistorySpans.Range(span, _anchor.Day);
            _period.Text = HistorySpans.Title(span, start, end);
            var zone = TimeZoneInfo.Local;
            var from = QuotaPeriods.At(start, zone);
            var to = QuotaPeriods.At(end, zone);
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetResourceHistory, Text: _app)
            {
                From = from, To = to, BucketSeconds = ResourceHistoryView.BucketFor(span),
            });
            if (response is not { Ok: true, ResourceHistory: { } r })
            {
                _status.Text = response?.Error is { } error ? L.T("app-history.history-not-available", error) : L.T("app-history.intex-sentinel-service-isnt-responding-history");
                return;
            }
            var (charts, chartSpan) = await _view.ChartsAsync(_model, r, _app, from, to);
            Show(r, charts, chartSpan);
            _status.Text = L.T("app-history.where-app-wasnt-among-heaviest-value");
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Riepilogo dal report del periodo (<paramref name="r"/>), grafici dal report <paramref name="c"/> sul tratto <paramref name="span"/>.</summary>
    private void Show(ResourceHistoryDto r, ResourceHistoryDto c, ResourceChart.ChartSpan span)
    {
        static string Pct(double v) => v.ToString("0.#", It) + "%";
        static string Rate(double v) => ByteFormat.Format((long)v) + "/s";
        var starts = c.Points.Select(p => p.Start).ToArray();
        var has = c.Points.Select(p => p.Minutes > 0).ToArray();
        var ap = c.AppPoints ?? [];
        double[] Values(Func<AppPointDto, double> f) => c.Points.Select((_, i) => i < ap.Count ? f(ap[i]) : 0).ToArray();
        var b = c.BucketSeconds;
        var down = ThemeManager.ColorOf(Metric.Download);
        var up = ThemeManager.ColorOf(Metric.Upload);

        _cpu.Format = Pct;
        _cpu.Show(starts, has, b, [new(L.T("app-history.app-cpu"), ThemeManager.ColorOf(Metric.Cpu), Values(p => p.Cpu))], span);
        _memory.Format = v => ByteFormat.Format((long)v);
        _memory.Bytes = true;
        _memory.Show(starts, has, b, [new(L.T("app-history.private-memory"), ThemeManager.ColorOf(Metric.Memory), Values(p => p.Memory))], span);
        _disk.Format = Rate;
        _disk.Bytes = true;
        _disk.Show(starts, has, b, [new(L.T("app-history.read"), down, Values(p => p.ReadPerSecond)), new(L.T("app-history.write"), up, Values(p => p.WritePerSecond))], span);
        _net.Format = Rate;
        _net.Bytes = true;
        _net.Show(starts, has, b, [new(L.T("app-history.network-sent-received"), down, Values(p => p.NetPerSecond))], span);
        _cpuCaption.Text = L.T("app-history.whole-pc");
        _memoryCaption.Text = L.T("app-history.average-private-memory");
        _diskCaption.Text = L.T("app-history.reads-and-writes-per-second");
        _netCaption.Text = L.T("app-history.bytes-per-second");

        var app = r.Apps.FirstOrDefault(a => a.Key == _app);
        _summary.Text = app is null
            ? L.T("app-history.no-data-for-this-app-in")
            : L.T("app-history.average-cpu-peak-average-memory-peak", Pct(app.CpuAvg), Pct(app.CpuPeak), ByteFormat.Format((long)app.MemoryAvg), ByteFormat.Format((long)app.MemoryPeak), ByteFormat.Format(app.ReadBytes), ByteFormat.Format(app.WriteBytes), ByteFormat.Format(app.NetBytes));
    }
}
