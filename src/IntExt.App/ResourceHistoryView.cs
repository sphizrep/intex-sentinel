using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Ipc;
using IntExt.Core.NetControl;
using IntExt.Core.Resources;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Scheda Sistema · Storico: CPU, memoria, disco, rete e consumo stimato salvati dal servizio (anche con l'app chiusa) per
/// 1 giorno, 1 settimana, 2 settimane, 1 mese o 3 mesi, con le app che hanno consumato di più. Doppio clic su un'app: la sua mini finestra.
/// </summary>
public sealed class ResourceHistoryView : UserControl
{
    private static CultureInfo It => L.Culture;
    private readonly DashboardModel _model;
    private readonly HistorySpanBar _span = new("resKind", preferenceKey: "sys-history.period");
    private readonly TextBlock _periodLabel = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 230, TextAlignment = TextAlignment.Center };
    private readonly Border _filterChip;
    private readonly TextBlock _filterText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ResourceChart _cpu = Chart(), _memory = Chart(), _disk = Chart(), _net = Chart(), _power = Chart(), _writes = Chart(), _gpu = Chart();
    private readonly TextBlock _cpuCaption = Caption(""), _memoryCaption = Caption(""), _diskCaption = Caption(""), _netCaption = Caption(""), _powerCaption = Caption(""), _gpuCaption = Caption("");
    private readonly TextBlock _writesCaption = Caption("", wrap: true);
    private readonly TextBlock _kpiCpu = Big(), _kpiMemory = Big(), _kpiDisk = Big(), _kpiNet = Big();
    private readonly TextBlock _kpiCpuDetail = Caption(""), _kpiMemoryDetail = Caption(""), _kpiDiskDetail = Caption(""), _kpiNetDetail = Caption("");
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 10, 0, 0), MinHeight = 80 };
    private readonly SearchField _search = new() { MaxWidth = 170 };
    private readonly System.Collections.ObjectModel.ObservableCollection<ResourceAppRow> _apps = new();
    private readonly TableSetup _table;
    private readonly TextBlock _appCount = Caption("");
    private readonly TextBox _retention = new() { Width = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
    private readonly TextBlock _status = Caption("", wrap: true);
    private readonly List<RadioButton> _styleButtons = new();
    private readonly HistoryAnchor _anchor = new();
    private string? _app;
    private ResourceHistoryDto? _report;
    private bool _loading;
    private CardBoard? _board;
    private readonly HistoryViewState _view = new("resView");

    public ResourceHistoryView(DashboardModel model, UiSettings settings)
    {
        _model = model;

        // ---- Barra in alto ----
        // Periodi uguali in tutti gli storici: 1 giorno, 1 settimana, 2 settimane, 1 mese, 3 mesi.
        _span.Changed += async _ => { _view.Reset(quiet: true); await LoadAsync(); };
        // Intervalli reali o calendario (Impostazioni › Generale): si riparte dal periodo che arriva ad adesso.
        HistoryPeriods.Changed += async () => { _anchor.Today(); _view.Reset(quiet: true); await LoadAsync(); };
        var bar = new FlowBar { Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(Inset(_span));
        bar.Children.Add(Together(
            Button("◀", async () => { Move(-1); _view.Reset(quiet: true); await LoadAsync(); }),
            _periodLabel,
            Button("▶", async () => { Move(1); _view.Reset(quiet: true); await LoadAsync(); }),
            Button(L.T("resource-history.today"), async () => { _anchor.Today(); _view.Reset(quiet: true); await LoadAsync(); })));
        var clear = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = L.T("resource-history.back-to-whole-pc") };
        clear.Click += async (_, _) => { _app = null; await LoadAsync(); };
        var chipPanel = new StackPanel { Orientation = Orientation.Horizontal };
        chipPanel.Children.Add(_filterText);
        chipPanel.Children.Add(clear);
        _filterChip = Inset(chipPanel);
        _filterChip.Padding = new Thickness(10, 3, 4, 3);
        _filterChip.Margin = new Thickness(14, 0, 0, 0);
        _filterChip.Visibility = Visibility.Collapsed;
        bar.Children.Add(_filterChip);
        bar.Children.Add(StyleSwitch());
        bar.Children.Add(_view.Bar());
        foreach (var c in new[] { _cpu, _memory, _disk, _net, _power, _writes, _gpu }) _view.Attach(c);
        _view.Changed += async () => await LoadAsync();
        // «Esporta CSV…» resta in fondo alla prima riga, anche quando gli altri comandi vanno a capo.
        var top = UiParts.BarWithEnd(bar, Button(L.T("resource-history.export-csv"), Export));

        // ---- Riepilogo ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi(L.T("resource-history.average-cpu"), _kpiCpu, _kpiCpuDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu), 0, 0));
        kpis.Children.Add(At(Kpi(L.T("resource-history.average-memory"), _kpiMemory, _kpiMemoryDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory), 0, 1));
        kpis.Children.Add(At(Kpi(L.T("resource-history.disk"), _kpiDisk, _kpiDiskDetail, motif: MotifKind.Rings, motifMetric: Metric.Disk), 0, 2));
        kpis.Children.Add(At(Kpi(L.T("resource-history.network"), _kpiNet, _kpiNetDetail, last: true, motif: MotifKind.Waves, motifMetric: Metric.Download), 0, 3));

        // ---- Grafici: riquadri come nelle altre pagine di grafici (si sistemano in «Personalizza») ----
        var cpuCard = Card(Stack(_cpu, Header("CPU", _cpuCaption)));
        var memoryCard = Card(Stack(_memory, Header(L.T("resource-history.memory"), _memoryCaption)));
        var diskCard = Card(Stack(_disk, Header(L.T("resource-history.disk"), _diskCaption)));
        var netCard = Card(Stack(_net, Header(L.T("resource-history.network"), _netCaption)));
        // Consumo stimato (somma dei sensori di potenza) e scritture temporanee/permanenti.
        var powerCard = Card(Stack(_power, Header(L.T("resource-history.estimated-power"), _powerCaption)));
        Note(powerCard, SystemView.PowerNote);
        var gpuCard = Card(Stack(_gpu, Header("GPU", _gpuCaption)));
        Note(gpuCard, L.T("resource-history.busiest-graphics-card-at-each-moment"));
        var writesCard = Card(Stack(_writes, Header(L.T("resource-history.disk-writes"), _writesCaption)));
        Note(writesCard, L.T("resource-history.temporary-temp-folders-caches-page-files"));

        // ---- Tabella delle app ----
        _grid.Columns.Add(TableCells.Named("App", nameof(ResourceAppRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Bar(L.T("resource-history.average-cpu"), nameof(ResourceAppRow.CpuText), nameof(ResourceAppRow.Cpu), new DataGridLength(140), 100));
        _grid.Columns.Add(Column(L.T("resource-history.cpu-peak"), nameof(ResourceAppRow.CpuPeakText), nameof(ResourceAppRow.CpuPeak), 80));
        _grid.Columns.Add(Column(L.T("resource-history.average-memory"), nameof(ResourceAppRow.MemoryText), nameof(ResourceAppRow.Memory), 100));
        _grid.Columns.Add(Column(L.T("resource-history.read"), nameof(ResourceAppRow.ReadText), nameof(ResourceAppRow.Read), 80));
        _grid.Columns.Add(Column(L.T("resource-history.written"), nameof(ResourceAppRow.WriteText), nameof(ResourceAppRow.Write), 80));
        _grid.Columns.Add(Column(L.T("resource-history.network"), nameof(ResourceAppRow.NetText), nameof(ResourceAppRow.Net), 80));
        _grid.Columns.Add(Column(L.T("resource-history.among-busiest"), nameof(ResourceAppRow.PresenceText), nameof(ResourceAppRow.Minutes), 110));
        _table = new TableSetup(_grid, _apps, _search, nameof(ResourceAppRow.Cpu), ListSortDirection.Descending).Remember("sys-history-apps");
        _table.CountChanged += () => _appCount.Text = _table.Counted(L.T("common.app"), L.T("common.apps"));
        // Doppio clic: una mini finestra separata dell'app, come per le connessioni; la pagina resta com'è.
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left && _grid.SelectedItem is ResourceAppRow row)
                new AppHistoryWindow(_model, row.Dto.Key, row.Name, Kind, _anchor.Day, Window.GetWindow(this)).Show();
        };
        _grid.ContextMenu = new ContextMenu();
        _grid.ContextMenuOpening += (_, e) =>
        {
            if (_grid.SelectedItem is not ResourceAppRow row) { e.Handled = true; return; }
            _grid.ContextMenu.Items.Clear();
            _grid.ContextMenu.Items.Add(MenuGrammar.Item(L.T("resource-history.open-window", row.Name),
                () => new AppHistoryWindow(_model, row.Dto.Key, row.Name, Kind, _anchor.Day, Window.GetWindow(this)).Show(), bold: true));
            _grid.ContextMenu.Items.Add(MenuGrammar.Plain(L.T("resource-history.show-only-on-this-page", row.Name), async () => await FilterAsync(row)));
            if (row.Dto.Path is { } path) _grid.ContextMenu.Items.Add(MenuGrammar.Plain(L.T("resource-history.copy-path"), () => Clipboard.SetText(path)).In(MenuBand.Copy));
        };
        var appsCard = Card(Stack(_grid, Header(L.T("resource-history.apps-that-used-most"), _appCount, Inline(new ColumnFilterButton(_table, "sys-history-apps"), _search)),
            Caption(L.T("resource-history.heaviest-apps-every-minute-up-to"), wrap: true)));

        // ---- Conservazione ----
        var keep = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        keep.Children.Add(Caption(L.T("resource-history.keep-history-for")));
        keep.Children.Add(_retention);
        keep.Children.Add(Caption(L.T("resource-history.days")));
        keep.Children.Add(Button(L.T("resource-history.apply"), async () => await SetRetentionAsync()));
        keep.Children.Add(Button(L.T("resource-history.clear-history"), async () => await ClearAsync()));
        _status.Margin = new Thickness(14, 0, 0, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        keep.Children.Add(_status);

        // Pagina: barra e riepilogo in alto, conservazione in basso, in mezzo i riquadri (scorrono da soli se non ci stanno).
        var page = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(kpis, Dock.Top);
        DockPanel.SetDock(keep, Dock.Bottom);
        page.Children.Add(top);
        page.Children.Add(kpis);
        page.Children.Add(keep);
        var host = new Grid();
        page.Children.Add(host);
        Content = page;

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("cpu", "CPU", cpuCard),
            ("memory", L.T("resource-history.memory"), memoryCard),
            ("disk", L.T("resource-history.disk"), diskCard),
            ("net", L.T("resource-history.network"), netCard),
            ("gpu", "GPU", gpuCard),
            ("power", L.T("resource-history.estimated-power"), powerCard),
            ("writes", L.T("resource-history.disk-writes"), writesCard),
            ("apps", L.T("resource-history.apps-that-used-most"), appsCard),
        };
        // Come in App · Grafici: i riquadri si creano quando la pagina è nell'albero visivo (servono gli stili).
        Loaded += (_, _) =>
        {
            if (_board is not null) return;
            _board = new CardBoard(settings, "NavSysHistory", host, 2, cards);
        };

        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) await LoadAsync();
        };
    }

    private static ResourceChart Chart() => new() { MinHeight = 90, Margin = new Thickness(0, 8, 0, 0) };

    /// <summary>Chiavi dei grafici per la personalizzazione col tasto destro.</summary>
    private static readonly string[] LookKeys =
        ["syshistory.cpu", "syshistory.memory", "syshistory.disk", "syshistory.net", "syshistory.power", "syshistory.writes", "syshistory.gpu"];

    private void SetLookKeys()
    {
        _cpu.LookKey = "syshistory.cpu";
        _memory.LookKey = "syshistory.memory";
        _disk.LookKey = "syshistory.disk";
        _net.LookKey = "syshistory.net";
        _power.LookKey = "syshistory.power";
        _writes.LookKey = "syshistory.writes";
        _gpu.LookKey = "syshistory.gpu";
    }

    /// <summary>Colonne, linee o aree: la stessa scelta dello Storico della rete, salvata nelle impostazioni.</summary>
    private Border StyleSwitch()
    {
        var current = HistoryChart.Parse(UiSettings.Current?.HistoryChartStyle);
        var styles = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (style, label) in new[] { (HistoryChartStyle.Bars, L.T("resource-history.columns")), (HistoryChartStyle.Line, L.T("resource-history.lines")), (HistoryChartStyle.Area, L.T("resource-history.areas")) })
        {
            var button = new RadioButton { Content = label, GroupName = "resChartStyle", IsChecked = current == style };
            button.SetResourceReference(StyleProperty, "Segment");
            button.Checked += (_, _) =>
            {
                ApplyStyle(style);
                ChartLooks.ClearStyle(LookKeys); // i pulsanti valgono per tutti i grafici della pagina
                if (UiSettings.Current is { } settings)
                {
                    settings.HistoryChartStyle = style.ToString();
                    settings.Save();
                }
            };
            _styleButtons.Add(button);
            styles.Children.Add(button);
        }
        ApplyStyle(current);
        SetLookKeys();
        var inset = Inset(styles);
        inset.Margin = new Thickness(14, 0, 0, 0);
        return inset;
    }

    private void ApplyStyle(HistoryChartStyle style)
    {
        foreach (var c in new[] { _cpu, _memory, _disk, _net, _power, _writes, _gpu }) c.ChartStyle = style;
    }

    private HistorySpan Kind => _span.Value;

    private void Move(int step) => _anchor.Move(Kind, step);

    private (DateTimeOffset From, DateTimeOffset To, int Bucket) Range()
    {
        var zone = TimeZoneInfo.Local;
        var (start, end) = HistorySpans.Range(Kind, _anchor.Day);
        return (QuotaPeriods.At(start, zone), QuotaPeriods.At(end, zone), BucketFor(Kind));
    }

    /// <summary>Punti per grafico: 288 in un giorno, 168 in una settimana, 168 in due, ~240 in un mese, ~180 in tre mesi.</summary>
    public static int BucketFor(HistorySpan span) => span switch
    {
        HistorySpan.Week => 3600,
        HistorySpan.TwoWeeks => 2 * 3600,
        HistorySpan.Month => 3 * 3600,
        HistorySpan.ThreeMonths => 12 * 3600,
        _ => 300,
    };

    public async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var (from, to, bucket) = Range();
            var (start, end) = HistorySpans.Range(Kind, _anchor.Day);
            _periodLabel.Text = HistorySpans.Title(Kind, start, end);
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetResourceHistory, Text: _app)
            {
                From = from, To = to, BucketSeconds = bucket,
            });
            if (response is not { Ok: true, ResourceHistory: { } report })
            {
                _status.Text = response?.Error is { } error ? L.T("resource-history.history-not-available", error) : L.T("resource-history.intex-sentinel-service-isnt-responding-history");
                return;
            }
            var (charts, span) = await _view.ChartsAsync(_model, report, _app, from, to);
            Show(report, charts, span);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Riepilogo e tabella dal report del periodo (<paramref name="r"/>), grafici dal report <paramref name="c"/>
    /// (lo stesso, oppure quello più fitto del tratto "sui dati" o dello zoom) sul tratto <paramref name="span"/>.
    /// </summary>
    private void Show(ResourceHistoryDto r, ResourceHistoryDto c, ResourceChart.ChartSpan span)
    {
        _report = r;
        var app = r.App is null ? null : r.Apps.FirstOrDefault(a => a.Key == r.App);
        _filterChip.Visibility = r.App is null ? Visibility.Collapsed : Visibility.Visible;
        _filterText.Text = r.App is null ? "" : L.T("resource-history.only", app?.Name ?? r.App);

        _apps.Clear();
        foreach (var a in r.Apps) _apps.Add(new ResourceAppRow(a, r.RecordedMinutes));
        _table.Refresh();
        _appCount.Text = _table.Counted(L.T("common.app"), L.T("common.apps"));

        var starts = c.Points.Select(p => p.Start).ToArray();
        var has = c.Points.Select(p => p.Minutes > 0).ToArray();
        var b = c.BucketSeconds;
        var step = b >= 3600 ? L.T("resource-history.one-point-every", b / 3600, b == 3600 ? L.T("resource-history.hour") : L.T("resource-history.hours")) : b == 60 ? L.T("resource-history.one-point-minute") : L.T("resource-history.one-point-every-minutes", b / 60);
        var cpuColor = ThemeManager.ColorOf(Metric.Cpu);
        var memColor = ThemeManager.ColorOf(Metric.Memory);
        var diskColor = ThemeManager.ColorOf(Metric.Disk);
        var down = ThemeManager.ColorOf(Metric.Download);
        var up = ThemeManager.ColorOf(Metric.Upload);
        static string Pct(double v) => v.ToString("0.#", It) + "%";
        static string Rate(double v) => ByteFormat.Format((long)v) + "/s";

        if (r.AppPoints is not null)
        {
            // Una sola app: i suoi consumi; dove non era tra le più attive il valore è zero.
            var ap = c.AppPoints ?? [];
            double[] Av(Func<AppPointDto, double> f) => c.Points.Select((_, i) => i < ap.Count ? f(ap[i]) : 0).ToArray();
            var appHas = has;
            _cpu.Maximum = null; _cpu.Format = Pct; _cpu.Bytes = false; _cpu.Extra = null;
            _cpu.Show(starts, appHas, b, [new(L.T("resource-history.app-cpu"), cpuColor, Av(p => p.Cpu))], span);
            _memory.Maximum = null; _memory.Format = v => ByteFormat.Format((long)v); _memory.Bytes = true; _memory.Extra = null;
            _memory.Show(starts, appHas, b, [new(L.T("resource-history.private-memory"), memColor, Av(p => p.Memory))], span);
            _disk.Maximum = null; _disk.Format = Rate; _disk.Bytes = true; _disk.Extra = null;
            _disk.Show(starts, appHas, b, [new(L.T("resource-history.read-2"), down, Av(p => p.ReadPerSecond)), new(L.T("resource-history.write"), up, Av(p => p.WritePerSecond))], span);
            _net.Maximum = null; _net.Format = Rate; _net.Bytes = true; _net.Extra = null;
            _net.Show(starts, appHas, b, [new(L.T("resource-history.network-sent-received"), down, Av(p => p.NetPerSecond))], span);
            _cpuCaption.Text = L.T("resource-history.whole-pc", step);
            _memoryCaption.Text = L.T("resource-history.average-private-memory");
            _diskCaption.Text = L.T("resource-history.reads-and-writes-per-second");
            _netCaption.Text = L.T("resource-history.bytes-per-second");
            if (app is not null)
            {
                _kpiCpu.Text = Pct(app.CpuAvg);
                _kpiCpuDetail.Text = L.T("resource-history.peak-in-one-minute", Pct(app.CpuPeak));
                _kpiMemory.Text = ByteFormat.Format((long)app.MemoryAvg);
                _kpiMemoryDetail.Text = L.T("resource-history.peak", ByteFormat.Format((long)app.MemoryPeak));
                _kpiDisk.Text = ByteFormat.Format(app.ReadBytes + app.WriteBytes);
                _kpiDiskDetail.Text = L.T("resource-history.read-written", ByteFormat.Format(app.ReadBytes), ByteFormat.Format(app.WriteBytes));
                _kpiNet.Text = ByteFormat.Format(app.NetBytes);
                _kpiNetDetail.Text = L.T("resource-history.sent-and-received");
            }
        }
        else
        {
            var pts = c.Points;
            _cpu.Maximum = 100; _cpu.Format = Pct; _cpu.Bytes = false; _cpu.Extra = null;
            _cpu.Show(starts, has, b, [new(L.T("common.average"), cpuColor, pts.Select(p => p.CpuAvg).ToArray()), new(L.T("resource-history.peak-2"), cpuColor, pts.Select(p => p.CpuMax).ToArray(), Dashed: true)], span);
            _memory.Maximum = 100; _memory.Format = Pct; _memory.Bytes = false; _memory.Extra = null;
            _memory.Show(starts, has, b, [new(L.T("common.average"), memColor, pts.Select(p => p.MemoryAvg).ToArray()), new(L.T("resource-history.peak-2"), memColor, pts.Select(p => p.MemoryMax).ToArray(), Dashed: true)], span);
            _disk.Maximum = 100; _disk.Format = Pct; _disk.Bytes = false;
            _disk.Extra = i => [L.T("resource-history.read-3", Rate(pts[i].ReadPerSecond)), L.T("resource-history.write-2", Rate(pts[i].WritePerSecond))];
            _disk.Show(starts, has, b, [new(L.T("resource-history.average-activity"), diskColor, pts.Select(p => p.DiskAvg).ToArray()), new(L.T("resource-history.peak-2"), diskColor, pts.Select(p => p.DiskMax).ToArray(), Dashed: true)], span);
            _net.Maximum = null; _net.Format = Rate; _net.Bytes = true; _net.Extra = null;
            _net.Show(starts, has, b, [new("Download", down, pts.Select(p => p.ReceivedPerSecond).ToArray()), new("Upload", up, pts.Select(p => p.SentPerSecond).ToArray())], span);
            _cpuCaption.Text = L.T("resource-history.average-and-peak-dashed", step);
            _memoryCaption.Text = L.T("resource-history.in-use-average-and-peak");
            _diskCaption.Text = L.T("resource-history.active-time-busiest-disk");
            _netCaption.Text = L.T("resource-history.average-speed");

            var on = r.Points.Where(p => p.Minutes > 0).ToList();
            double Avg(Func<ResourcePointDto, double> f) => on.Count == 0 ? 0 : on.Sum(p => f(p) * p.Minutes) / on.Sum(p => p.Minutes);
            string Peak(Func<ResourcePointDto, double> f)
            {
                var top = on.MaxBy(f);
                return top is null ? "" : L.T("resource-history.peak-3", Pct(f(top)), top.Start.LocalDateTime.ToString(Kind == HistorySpan.Day ? "HH:mm" : "ddd d HH:mm", It));
            }
            _kpiCpu.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.CpuAvg));
            _kpiCpuDetail.Text = on.Count == 0 ? L.T("resource-history.no-data-in-this-period") : Peak(p => p.CpuMax);
            _kpiMemory.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.MemoryAvg));
            _kpiMemoryDetail.Text = Peak(p => p.MemoryMax);
            _kpiDisk.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.DiskAvg));
            var read = on.Sum(p => p.ReadPerSecond * p.Minutes * 60);
            var written = on.Sum(p => p.WritePerSecond * p.Minutes * 60);
            // La divisione fra temporanei e permanenti si conta solo mentre la sua opzione è accesa: fra parentesi accanto
            // al totale va solo se copre tutto il periodo registrato. Accesa da poco, «14 GB scritti (temporanei 157 MB,
            // permanenti 148 MB)» sembrava una somma che non torna (1.3.0); i numeri parziali restano sotto il loro grafico.
            var splitCovers = on.All(p => p.TemporaryWritePerSecond is not null);
            _kpiDiskDetail.Text = on.Count == 0 ? "" : L.T("resource-history.read-written-2", ByteFormat.Format((long)read), ByteFormat.Format((long)written), splitCovers && r.TemporaryWriteBytes is { } tw && r.PermanentWriteBytes is { } pw ? L.T("resource-history.temporary-permanent", ByteFormat.Format(tw), ByteFormat.Format(pw)) : "");
            var received = on.Sum(p => p.ReceivedPerSecond * p.Minutes * 60);
            var sent = on.Sum(p => p.SentPerSecond * p.Minutes * 60);
            _kpiNet.Text = on.Count == 0 ? "—" : ByteFormat.Format((long)(received + sent));
            _kpiNetDetail.Text = on.Count == 0 ? "" : $"↓ {ByteFormat.Format((long)received)} · ↑ {ByteFormat.Format((long)sent)}";
        }

        // ---- Consumo stimato (di tutto il PC anche quando si guarda una sola app) ----
        var hasPower = c.Points.Select(p => p.PowerAvg is not null).ToArray();
        var powerColor = ThemeManager.Series[2 % ThemeManager.Series.Length];
        _power.Maximum = null; _power.Format = v => v.ToString("0", It) + " W"; _power.Bytes = false; _power.Extra = null;
        _power.NoDataText = L.T("resource-history.pc-off-service-stopped-or-no");
        _power.Show(starts, hasPower, b,
            [new(L.T("common.average"), powerColor, c.Points.Select(p => p.PowerAvg ?? 0).ToArray()), new(L.T("resource-history.peak-2"), powerColor, c.Points.Select(p => p.PowerMax ?? 0).ToArray(), Dashed: true)], span);
        var powerPeak = r.Points.Where(p => p.PowerMax is not null).MaxBy(p => p.PowerMax);
        _powerCaption.Text = r.EnergyWh is { } wh
            ? L.T("resource-history.estimated-energy-for-period-low-estimate", SystemView.Energy(wh), powerPeak is null ? "" : L.T("resource-history.peak-w", powerPeak.PowerMax!.Value.ToString("0", It)), r.AppPoints is null ? "" : L.T("resource-history.for-whole-pc"))
            : L.T("resource-history.no-readings-in-this-period");

        // ---- GPU (di tutto il PC, come il consumo) ----
        var hasGpu = c.Points.Select(p => p.GpuAvg is not null).ToArray();
        var gpuColor = ThemeManager.ColorOf(Metric.Gpu);
        _gpu.Maximum = 100; _gpu.Format = Pct; _gpu.Bytes = false; _gpu.Extra = null;
        _gpu.NoDataText = L.T("resource-history.pc-off-service-stopped-or-gpu");
        _gpu.Show(starts, hasGpu, b,
            [new(L.T("common.average"), gpuColor, c.Points.Select(p => p.GpuAvg ?? 0).ToArray()), new(L.T("resource-history.peak-2"), gpuColor, c.Points.Select(p => p.GpuMax ?? 0).ToArray(), Dashed: true)], span);
        var gpuOn = r.Points.Where(p => p.GpuAvg is not null && p.Minutes > 0).ToList();
        var gpuPeak = gpuOn.MaxBy(p => p.GpuMax);
        _gpuCaption.Text = gpuOn.Count == 0
            ? L.T("resource-history.no-readings-in-this-period")
            : L.T("resource-history.busiest-card-average-and-peak-dashed", Pct(gpuOn.Average(p => p.GpuAvg!.Value)), gpuPeak is null ? "" : L.T("resource-history.peak-4", Pct(gpuPeak.GpuMax!.Value)), r.AppPoints is null ? "" : L.T("resource-history.for-whole-pc"));

        ShowWrites(r, c, starts, span);

        if (!_retention.IsKeyboardFocusWithin) _retention.Text = r.RetentionDays.ToString(It);
        var covered = r.RecordedMinutes == 60 ? L.T("resource-history.1-hour-recorded-in-this-period")
            : r.RecordedMinutes > 60 ? L.T("resource-history.hours-recorded-in-this-period", r.RecordedMinutes / 60.0)
            : L.T("resource-history.in-this-period", L.N("resource-history.minute-recorded", r.RecordedMinutes));
        _status.Text = L.T("resource-history.database-one-reading-minute-for-days", covered, ByteFormat.Format(r.DatabaseBytes), r.Oldest is { } o ? L.T("resource-history.data-from", o.ToLocalTime()) : L.T("resource-history.still-empty"), r.MinuteDays, r.LastCleared is { } cleared ? L.T("resource-history.history-last-cleared", cleared.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm", It)) : "");
    }

    /// <summary>Scritture temporanee, permanenti e non classificate di tutto il PC (anche quando si guarda una sola app).</summary>
    private void ShowWrites(ResourceHistoryDto r, ResourceHistoryDto c, DateTimeOffset[] starts, ResourceChart.ChartSpan span)
    {
        var pts = c.Points;
        var has = pts.Select(p => p.TemporaryWritePerSecond is not null).ToArray();
        _writes.Maximum = null; _writes.Format = v => ByteFormat.Format((long)v) + "/s"; _writes.Bytes = true; _writes.Extra = null;
        _writes.NoDataText = L.T("resource-history.pc-off-service-stopped-or-option");
        _writes.Show(starts, has, c.BucketSeconds,
        [
            new(L.T("resource-history.temporary"), ThemeManager.ColorOf(Metric.Upload), pts.Select(p => p.TemporaryWritePerSecond ?? 0).ToArray()),
            new(L.T("resource-history.permanent"), ThemeManager.ColorOf(Metric.Disk), pts.Select(p => p.PermanentWritePerSecond ?? 0).ToArray()),
            new(L.T("resource-history.unclassified"), ThemeManager.Series[4 % ThemeManager.Series.Length], pts.Select(p => p.UnknownWritePerSecond ?? 0).ToArray(), Dashed: true),
        ], span);
        var state = r.WriteSplit switch
        {
            null or { Enabled: false } => L.T("resource-history.off-turn-it-on-in-settings"),
            { Running: false, Problem: { } p } => L.T("resource-history.on-but-disk-watch-isnt-running", p),
            _ => null,
        };
        if (r.TemporaryWriteBytes is { } tmp && r.PermanentWriteBytes is { } perm)
        {
            var unk = r.UnknownWriteBytes ?? 0;
            var total = Math.Max(1, tmp + perm + unk);
            // Se nel periodo l'opzione non è stata sempre accesa questi numeri sono più piccoli delle scritture totali: lo dice.
            var partial = r.Points.Any(p => p.Minutes > 0 && p.TemporaryWritePerSecond is null);
            _writesCaption.Text = L.T("resource-history.temporary-permanent-2", ByteFormat.Format(tmp), 100.0 * tmp / total, ByteFormat.Format(perm), 100.0 * perm / total, unk > 0 ? L.T("resource-history.unclassified-2", ByteFormat.Format(unk)) : "", partial ? L.T("resource-history.only-counted-with-option-on") : "", r.AppPoints is null ? "" : L.T("resource-history.for-whole-pc"), state is null ? "" : " · " + state);
        }
        else _writesCaption.Text = state ?? L.T("resource-history.on-first-data-arrives-within-couple");
    }

    private async Task FilterAsync(ResourceAppRow row)
    {
        _app = row.Dto.Key;
        await LoadAsync();
    }

    private async Task SetRetentionAsync()
    {
        if (!int.TryParse(_retention.Text.Trim(), out var days) || days < ResourceHistoryDatabase.MinRetentionDays || days > ResourceHistoryDatabase.MaxRetentionDays)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("resource-history.enter-number-days-between-and", ResourceHistoryDatabase.MinRetentionDays, ResourceHistoryDatabase.MaxRetentionDays),
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_report is { } r && days < r.RetentionDays &&
            !NetControlDialogs.Confirm(Window.GetWindow(this)!, L.T("resource-history.system-history-older-than-days-will", days), L.T("resource-history.keeping-history")))
            return;
        var (from, to, bucket) = Range();
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetResourceRetention, Text: _app) { Days = days, From = from, To = to, BucketSeconds = bucket });
        NetControlDialogs.ShowResult(Window.GetWindow(this)!, response);
        if (response is { Ok: true }) await LoadAsync();
    }

    private async Task ClearAsync()
    {
        if (!NetControlDialogs.Confirm(Window.GetWindow(this)!,
                L.T("resource-history.clear-whole-history-cpu-memory-disk"),
                L.T("resource-history.clear-system-history")))
            return;
        var (from, to, bucket) = Range();
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.ClearResourceHistory) { From = from, To = to, BucketSeconds = bucket });
        NetControlDialogs.ShowResult(Window.GetWindow(this)!, response);
        _app = null;
        _view.Reset(quiet: true);
        if (response is { Ok: true }) await LoadAsync();
    }

    /// <summary>Salva i punti e le app del periodo in un file CSV scelto dall'utente (solo sul PC).</summary>
    private void Export()
    {
        if (_report is not { } r) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = L.T("resource-history.system-history-csv", r.From.LocalDateTime),
        };
        if (dialog.ShowDialog() != true) return;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine(L.T("resource-history.start-minutes-cpu-average-cpu-peak"));
        foreach (var p in r.Points)
            sb.AppendLine(string.Join(";", p.Start.LocalDateTime.ToString("yyyy-MM-dd HH:mm", inv), p.Minutes,
                F(p.CpuAvg), F(p.CpuMax), F(p.MemoryAvg), F(p.MemoryMax), F(p.DiskAvg), F(p.DiskMax),
                F(p.ReadPerSecond), F(p.WritePerSecond), F(p.SentPerSecond), F(p.ReceivedPerSecond),
                p.PowerAvg is { } pa ? F(pa) : "", p.PowerMax is { } pm ? F(pm) : "",
                p.TemporaryWritePerSecond is { } tw ? F(tw) : "", p.PermanentWritePerSecond is { } pw ? F(pw) : "",
                p.UnknownWritePerSecond is { } uw ? F(uw) : "",
                p.GpuAvg is { } ga ? F(ga) : "", p.GpuMax is { } gm ? F(gm) : ""));
        sb.AppendLine();
        sb.AppendLine(L.T("resource-history.app-path-minutes-among-busiest-cpu"));
        foreach (var a in r.Apps)
            sb.AppendLine(string.Join(";", Csv(a.Name), Csv(a.Path), a.Minutes, F(a.CpuAvg), F(a.CpuPeak), F(a.MemoryAvg), F(a.MemoryPeak), a.ReadBytes, a.WriteBytes, a.NetBytes));
        try
        {
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, L.T("resource-history.couldnt-save", ex.Message), "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        string F(double v) => v.ToString("0.##", inv);
    }

    private static string Csv(string? s) => IntExt.Core.Tables.SpreadsheetText.Quoted(s);

    private static DataGridTextColumn Column(string header, string path, string sortBy, double width)
    {
        var column = new DataGridTextColumn
        {
            Header = header, Binding = new Binding(path), SortMemberPath = sortBy, Width = new DataGridLength(width),
        };
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        column.ElementStyle = style;
        return column;
    }
}

/// <summary>Una riga della tabella "App che hanno consumato di più" dello Storico di sistema.</summary>
public sealed class ResourceAppRow(AppTotalDto dto, int recordedMinutes) : ISearchable
{
    private static CultureInfo It => L.Culture;
    public AppTotalDto Dto => dto;
    public string Name => dto.Name;
    public double Cpu => dto.CpuAvg;
    public string CpuText => dto.CpuAvg.ToString("0.0", It) + "%";
    public double CpuPeak => dto.CpuPeak;
    public string CpuPeakText => dto.CpuPeak.ToString("0.#", It) + "%";
    public double Memory => dto.MemoryAvg;
    public string MemoryText => ByteFormat.Format((long)dto.MemoryAvg);
    public long Read => dto.ReadBytes;
    public string ReadText => ByteFormat.Format(dto.ReadBytes);
    public long Write => dto.WriteBytes;
    public string WriteText => ByteFormat.Format(dto.WriteBytes);
    public long Net => dto.NetBytes;
    public string NetText => ByteFormat.Format(dto.NetBytes);
    public int Minutes => dto.Minutes;
    public string PresenceText => recordedMinutes <= 0 ? "" : L.T("resource-history.time", 100.0 * dto.Minutes / recordedMinutes);
    public string SearchText => $"{dto.Name} {dto.Path}";
}
