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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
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
    private readonly SearchField _search = new() { Width = 170 };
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
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(Inset(_span));
        bar.Children.Add(Button("◀", async () => { Move(-1); _view.Reset(quiet: true); await LoadAsync(); }));
        bar.Children.Add(_periodLabel);
        bar.Children.Add(Button("▶", async () => { Move(1); _view.Reset(quiet: true); await LoadAsync(); }));
        bar.Children.Add(Button("Oggi", async () => { _anchor.Today(); _view.Reset(quiet: true); await LoadAsync(); }));
        var clear = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = "Torna al PC intero" };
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
        var top = UiParts.BarWithEnd(bar, Button("Esporta CSV…", Export));

        // ---- Riepilogo ----
        var kpis = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < 4; i++) kpis.ColumnDefinitions.Add(new ColumnDefinition());
        kpis.Children.Add(At(Kpi("CPU media", _kpiCpu, _kpiCpuDetail, motif: MotifKind.Grid, motifMetric: Metric.Cpu), 0, 0));
        kpis.Children.Add(At(Kpi("Memoria media", _kpiMemory, _kpiMemoryDetail, motif: MotifKind.Hexagons, motifMetric: Metric.Memory), 0, 1));
        kpis.Children.Add(At(Kpi("Disco", _kpiDisk, _kpiDiskDetail, motif: MotifKind.Rings, motifMetric: Metric.Disk), 0, 2));
        kpis.Children.Add(At(Kpi("Rete", _kpiNet, _kpiNetDetail, last: true, motif: MotifKind.Waves, motifMetric: Metric.Download), 0, 3));

        // ---- Grafici: riquadri come nelle altre pagine di grafici (si sistemano in «Personalizza») ----
        var cpuCard = Card(Stack(_cpu, Header("CPU", _cpuCaption)));
        var memoryCard = Card(Stack(_memory, Header("Memoria", _memoryCaption)));
        var diskCard = Card(Stack(_disk, Header("Disco", _diskCaption)));
        var netCard = Card(Stack(_net, Header("Rete", _netCaption)));
        // Consumo stimato (somma dei sensori di potenza) e scritture temporanee/permanenti.
        var powerCard = Card(Stack(_power, Header("Consumo stimato", _powerCaption)));
        Note(powerCard, SystemView.PowerNote);
        var gpuCard = Card(Stack(_gpu, Header("GPU", _gpuCaption)));
        Note(gpuCard, "Utilizzo della scheda video più usata in ogni istante, come in Gestione attività (l'NPU non è compresa).\n" +
                      "Nei periodi più vecchi, raccolti dalle prime versioni dell'app, questo dato manca.");
        var writesCard = Card(Stack(_writes, Header("Scritture su disco", _writesCaption)));
        Note(writesCard, "Temporanee: cartelle temporanee, cache di browser e app, file di paging e di ibernazione.\n" +
                         "Permanenti: tutto il resto (documenti, programmi, impostazioni, database…).\n" +
                         "Non classificate: file di cui Windows non ha dato il nome (aperti prima dell'ascolto) e dati interni del disco.\n\n" +
                         "Si accende in Impostazioni › Generale.");

        // ---- Tabella delle app ----
        _grid.Columns.Add(TableCells.Named("App", nameof(ResourceAppRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(TableCells.Bar("CPU media", nameof(ResourceAppRow.CpuText), nameof(ResourceAppRow.Cpu), new DataGridLength(140), 100));
        _grid.Columns.Add(Column("CPU picco", nameof(ResourceAppRow.CpuPeakText), nameof(ResourceAppRow.CpuPeak), 80));
        _grid.Columns.Add(Column("Memoria media", nameof(ResourceAppRow.MemoryText), nameof(ResourceAppRow.Memory), 100));
        _grid.Columns.Add(Column("Letti", nameof(ResourceAppRow.ReadText), nameof(ResourceAppRow.Read), 80));
        _grid.Columns.Add(Column("Scritti", nameof(ResourceAppRow.WriteText), nameof(ResourceAppRow.Write), 80));
        _grid.Columns.Add(Column("Rete", nameof(ResourceAppRow.NetText), nameof(ResourceAppRow.Net), 80));
        _grid.Columns.Add(Column("Tra le più attive", nameof(ResourceAppRow.PresenceText), nameof(ResourceAppRow.Minutes), 110));
        _table = new TableSetup(_grid, _apps, _search, nameof(ResourceAppRow.Cpu), ListSortDirection.Descending).Remember("sys-history-apps");
        _table.CountChanged += () => _appCount.Text = _table.CountText + " app";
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
            _grid.ContextMenu.Items.Add(MenuGrammar.Item($"Apri la finestra di {row.Name}",
                () => new AppHistoryWindow(_model, row.Dto.Key, row.Name, Kind, _anchor.Day, Window.GetWindow(this)).Show(), bold: true));
            _grid.ContextMenu.Items.Add(MenuGrammar.Plain($"Mostra solo {row.Name} in questa pagina", async () => await FilterAsync(row)));
            if (row.Dto.Path is { } path) _grid.ContextMenu.Items.Add(MenuGrammar.Plain("Copia percorso", () => Clipboard.SetText(path)).In(MenuBand.Copy));
        };
        var appsCard = Card(Stack(_grid, Header("App che hanno consumato di più", _appCount, Inline(new ColumnFilterButton(_table, "sys-history-apps"), _search)),
            Caption("Ogni minuto il servizio salva le app più pesanti per CPU, memoria, disco e rete (fino a 25). " +
                    "«Letti» e «Scritti» contano tutte le letture e scritture dell'app, anche quelle servite dalla cache di Windows. " +
                    "Doppio clic su un'app: la sua finestra con i grafici. Tasto destro › Mostra solo: filtra questa pagina.", wrap: true)));

        // ---- Conservazione ----
        var keep = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        keep.Children.Add(Caption("Conserva lo storico per"));
        keep.Children.Add(_retention);
        keep.Children.Add(Caption("giorni"));
        keep.Children.Add(Button("Applica", async () => await SetRetentionAsync()));
        keep.Children.Add(Button("Cancella lo storico…", async () => await ClearAsync()));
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
            ("memory", "Memoria", memoryCard),
            ("disk", "Disco", diskCard),
            ("net", "Rete", netCard),
            ("gpu", "GPU", gpuCard),
            ("power", "Consumo stimato", powerCard),
            ("writes", "Scritture su disco", writesCard),
            ("apps", "App che hanno consumato di più", appsCard),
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
        foreach (var (style, label) in new[] { (HistoryChartStyle.Bars, "Colonne"), (HistoryChartStyle.Line, "Linee"), (HistoryChartStyle.Area, "Aree") })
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
                _status.Text = response?.Error is { } error ? $"Storico non disponibile: {error}" : "Il servizio di InteX Sentinel non risponde: storico non disponibile.";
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
        _filterText.Text = r.App is null ? "" : "Solo " + (app?.Name ?? r.App);

        _apps.Clear();
        foreach (var a in r.Apps) _apps.Add(new ResourceAppRow(a, r.RecordedMinutes));
        _table.Refresh();
        _appCount.Text = _table.CountText + " app";

        var starts = c.Points.Select(p => p.Start).ToArray();
        var has = c.Points.Select(p => p.Minutes > 0).ToArray();
        var b = c.BucketSeconds;
        var step = b >= 3600 ? $"un punto ogni {b / 3600} {(b == 3600 ? "ora" : "ore")}" : b == 60 ? "un punto al minuto" : $"un punto ogni {b / 60} minuti";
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
            _cpu.Show(starts, appHas, b, [new("CPU dell'app", cpuColor, Av(p => p.Cpu))], span);
            _memory.Maximum = null; _memory.Format = v => ByteFormat.Format((long)v); _memory.Bytes = true; _memory.Extra = null;
            _memory.Show(starts, appHas, b, [new("Memoria privata", memColor, Av(p => p.Memory))], span);
            _disk.Maximum = null; _disk.Format = Rate; _disk.Bytes = true; _disk.Extra = null;
            _disk.Show(starts, appHas, b, [new("Lettura", down, Av(p => p.ReadPerSecond)), new("Scrittura", up, Av(p => p.WritePerSecond))], span);
            _net.Maximum = null; _net.Format = Rate; _net.Bytes = true; _net.Extra = null;
            _net.Show(starts, appHas, b, [new("Rete (inviati + ricevuti)", down, Av(p => p.NetPerSecond))], span);
            _cpuCaption.Text = $"% di tutto il PC · {step}";
            _memoryCaption.Text = "memoria privata media";
            _diskCaption.Text = "letture e scritture al secondo";
            _netCaption.Text = "byte al secondo";
            if (app is not null)
            {
                _kpiCpu.Text = Pct(app.CpuAvg);
                _kpiCpuDetail.Text = $"picco {Pct(app.CpuPeak)} in un minuto";
                _kpiMemory.Text = ByteFormat.Format((long)app.MemoryAvg);
                _kpiMemoryDetail.Text = $"picco {ByteFormat.Format((long)app.MemoryPeak)}";
                _kpiDisk.Text = ByteFormat.Format(app.ReadBytes + app.WriteBytes);
                _kpiDiskDetail.Text = $"{ByteFormat.Format(app.ReadBytes)} letti · {ByteFormat.Format(app.WriteBytes)} scritti";
                _kpiNet.Text = ByteFormat.Format(app.NetBytes);
                _kpiNetDetail.Text = "inviati e ricevuti";
            }
        }
        else
        {
            var pts = c.Points;
            _cpu.Maximum = 100; _cpu.Format = Pct; _cpu.Bytes = false; _cpu.Extra = null;
            _cpu.Show(starts, has, b, [new("Media", cpuColor, pts.Select(p => p.CpuAvg).ToArray()), new("Picco", cpuColor, pts.Select(p => p.CpuMax).ToArray(), Dashed: true)], span);
            _memory.Maximum = 100; _memory.Format = Pct; _memory.Bytes = false; _memory.Extra = null;
            _memory.Show(starts, has, b, [new("Media", memColor, pts.Select(p => p.MemoryAvg).ToArray()), new("Picco", memColor, pts.Select(p => p.MemoryMax).ToArray(), Dashed: true)], span);
            _disk.Maximum = 100; _disk.Format = Pct; _disk.Bytes = false;
            _disk.Extra = i => [$"Lettura  {Rate(pts[i].ReadPerSecond)}", $"Scrittura  {Rate(pts[i].WritePerSecond)}"];
            _disk.Show(starts, has, b, [new("Attività media", diskColor, pts.Select(p => p.DiskAvg).ToArray()), new("Picco", diskColor, pts.Select(p => p.DiskMax).ToArray(), Dashed: true)], span);
            _net.Maximum = null; _net.Format = Rate; _net.Bytes = true; _net.Extra = null;
            _net.Show(starts, has, b, [new("Download", down, pts.Select(p => p.ReceivedPerSecond).ToArray()), new("Upload", up, pts.Select(p => p.SentPerSecond).ToArray())], span);
            _cpuCaption.Text = $"media e picco (tratteggio) · {step}";
            _memoryCaption.Text = "in uso, media e picco";
            _diskCaption.Text = "tempo di attività del disco più attivo";
            _netCaption.Text = "velocità media";

            var on = r.Points.Where(p => p.Minutes > 0).ToList();
            double Avg(Func<ResourcePointDto, double> f) => on.Count == 0 ? 0 : on.Sum(p => f(p) * p.Minutes) / on.Sum(p => p.Minutes);
            string Peak(Func<ResourcePointDto, double> f)
            {
                var top = on.MaxBy(f);
                return top is null ? "" : $"picco {Pct(f(top))} · {top.Start.LocalDateTime.ToString(Kind == HistorySpan.Day ? "HH:mm" : "ddd d HH:mm", It)}";
            }
            _kpiCpu.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.CpuAvg));
            _kpiCpuDetail.Text = on.Count == 0 ? "nessun dato nel periodo" : Peak(p => p.CpuMax);
            _kpiMemory.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.MemoryAvg));
            _kpiMemoryDetail.Text = Peak(p => p.MemoryMax);
            _kpiDisk.Text = on.Count == 0 ? "—" : Pct(Avg(p => p.DiskAvg));
            var read = on.Sum(p => p.ReadPerSecond * p.Minutes * 60);
            var written = on.Sum(p => p.WritePerSecond * p.Minutes * 60);
            // La divisione fra temporanei e permanenti si conta solo mentre la sua opzione è accesa: fra parentesi accanto
            // al totale va solo se copre tutto il periodo registrato. Accesa da poco, «14 GB scritti (temporanei 157 MB,
            // permanenti 148 MB)» sembrava una somma che non torna (1.3.0); i numeri parziali restano sotto il loro grafico.
            var splitCovers = on.All(p => p.TemporaryWritePerSecond is not null);
            _kpiDiskDetail.Text = on.Count == 0 ? "" : $"{ByteFormat.Format((long)read)} letti · {ByteFormat.Format((long)written)} scritti" +
                (splitCovers && r.TemporaryWriteBytes is { } tw && r.PermanentWriteBytes is { } pw ? $" (temporanei {ByteFormat.Format(tw)}, permanenti {ByteFormat.Format(pw)})" : "");
            var received = on.Sum(p => p.ReceivedPerSecond * p.Minutes * 60);
            var sent = on.Sum(p => p.SentPerSecond * p.Minutes * 60);
            _kpiNet.Text = on.Count == 0 ? "—" : ByteFormat.Format((long)(received + sent));
            _kpiNetDetail.Text = on.Count == 0 ? "" : $"↓ {ByteFormat.Format((long)received)} · ↑ {ByteFormat.Format((long)sent)}";
        }

        // ---- Consumo stimato (di tutto il PC anche quando si guarda una sola app) ----
        var hasPower = c.Points.Select(p => p.PowerAvg is not null).ToArray();
        var powerColor = ThemeManager.Series[2 % ThemeManager.Series.Length];
        _power.Maximum = null; _power.Format = v => v.ToString("0", It) + " W"; _power.Bytes = false; _power.Extra = null;
        _power.NoDataText = "PC spento, servizio fermo o nessun sensore di potenza";
        _power.Show(starts, hasPower, b,
            [new("Media", powerColor, c.Points.Select(p => p.PowerAvg ?? 0).ToArray()), new("Picco", powerColor, c.Points.Select(p => p.PowerMax ?? 0).ToArray(), Dashed: true)], span);
        var powerPeak = r.Points.Where(p => p.PowerMax is not null).MaxBy(p => p.PowerMax);
        _powerCaption.Text = r.EnergyWh is { } wh
            ? $"energia stimata nel periodo {SystemView.Energy(wh)}" + (powerPeak is null ? "" : $" · picco {powerPeak.PowerMax!.Value.ToString("0", It)} W") +
              (r.AppPoints is null ? "" : " · di tutto il PC") + " · stima per difetto (passa qui per i dettagli)"
            : "nessuna lettura nel periodo: il PC non espone sensori di potenza, oppure lo storico è stato raccolto da una delle prime versioni dell'app";

        // ---- GPU (di tutto il PC, come il consumo) ----
        var hasGpu = c.Points.Select(p => p.GpuAvg is not null).ToArray();
        var gpuColor = ThemeManager.ColorOf(Metric.Gpu);
        _gpu.Maximum = 100; _gpu.Format = Pct; _gpu.Bytes = false; _gpu.Extra = null;
        _gpu.NoDataText = "PC spento, servizio fermo o GPU non ancora registrata";
        _gpu.Show(starts, hasGpu, b,
            [new("Media", gpuColor, c.Points.Select(p => p.GpuAvg ?? 0).ToArray()), new("Picco", gpuColor, c.Points.Select(p => p.GpuMax ?? 0).ToArray(), Dashed: true)], span);
        var gpuOn = r.Points.Where(p => p.GpuAvg is not null && p.Minutes > 0).ToList();
        var gpuPeak = gpuOn.MaxBy(p => p.GpuMax);
        _gpuCaption.Text = gpuOn.Count == 0
            ? "nessuna lettura nel periodo: Windows non espone le schede video, oppure lo storico è stato raccolto da una delle prime versioni dell'app"
            : $"scheda più usata, media {Pct(gpuOn.Average(p => p.GpuAvg!.Value))} e picco (tratteggio)" +
              (gpuPeak is null ? "" : $" · picco {Pct(gpuPeak.GpuMax!.Value)}") + (r.AppPoints is null ? "" : " · di tutto il PC");

        ShowWrites(r, c, starts, span);

        if (!_retention.IsKeyboardFocusWithin) _retention.Text = r.RetentionDays.ToString(It);
        var covered = r.RecordedMinutes == 60 ? "1 ora registrata nel periodo"
            : r.RecordedMinutes > 60 ? $"{r.RecordedMinutes / 60.0:0.#} ore registrate nel periodo"
            : Counted.Of(r.RecordedMinutes, "minuto registrato", "minuti registrati") + " nel periodo";
        _status.Text = $"{covered}. Database {ByteFormat.Format(r.DatabaseBytes)}" +
                       (r.Oldest is { } o ? $", dati dal {o.ToLocalTime():dd/MM/yyyy}" : ", ancora vuoto") +
                       $". Un dato al minuto per {r.MinuteDays} giorni, poi uno all'ora. Salvato solo su questo PC " +
                       "(C:\\ProgramData\\IntExtMonitor\\resource-history.db) dal servizio, ogni minuto, anche con l'app chiusa." +
                       (r.LastCleared is { } cleared ? $" Ultima cancellazione dello storico: {cleared.ToLocalTime().ToString("dddd d MMMM yyyy, HH:mm", It)}." : "");
    }

    /// <summary>Scritture temporanee, permanenti e non classificate di tutto il PC (anche quando si guarda una sola app).</summary>
    private void ShowWrites(ResourceHistoryDto r, ResourceHistoryDto c, DateTimeOffset[] starts, ResourceChart.ChartSpan span)
    {
        var pts = c.Points;
        var has = pts.Select(p => p.TemporaryWritePerSecond is not null).ToArray();
        _writes.Maximum = null; _writes.Format = v => ByteFormat.Format((long)v) + "/s"; _writes.Bytes = true; _writes.Extra = null;
        _writes.NoDataText = "PC spento, servizio fermo o opzione spenta";
        _writes.Show(starts, has, c.BucketSeconds,
        [
            new("Temporanee", ThemeManager.ColorOf(Metric.Upload), pts.Select(p => p.TemporaryWritePerSecond ?? 0).ToArray()),
            new("Permanenti", ThemeManager.ColorOf(Metric.Disk), pts.Select(p => p.PermanentWritePerSecond ?? 0).ToArray()),
            new("Non classificate", ThemeManager.Series[4 % ThemeManager.Series.Length], pts.Select(p => p.UnknownWritePerSecond ?? 0).ToArray(), Dashed: true),
        ], span);
        var state = r.WriteSplit switch
        {
            null or { Enabled: false } => "spento: si accende in Impostazioni › Generale (piccolo costo continuo di CPU)",
            { Running: false, Problem: { } p } => $"acceso, ma l'ascolto non gira: {p}",
            _ => null,
        };
        if (r.TemporaryWriteBytes is { } tmp && r.PermanentWriteBytes is { } perm)
        {
            var unk = r.UnknownWriteBytes ?? 0;
            var total = Math.Max(1, tmp + perm + unk);
            // Se nel periodo l'opzione non è stata sempre accesa questi numeri sono più piccoli delle scritture totali: lo dice.
            var partial = r.Points.Any(p => p.Minutes > 0 && p.TemporaryWritePerSecond is null);
            _writesCaption.Text = $"temporanee {ByteFormat.Format(tmp)} ({100.0 * tmp / total:0}%) · permanenti {ByteFormat.Format(perm)} ({100.0 * perm / total:0}%)" +
                                  (unk > 0 ? $" · non classificate {ByteFormat.Format(unk)}" : "") +
                                  (partial ? " · contate solo con l'opzione accesa" : "") +
                                  (r.AppPoints is null ? "" : " · di tutto il PC") +
                                  (state is null ? "" : " · " + state);
        }
        else _writesCaption.Text = state ?? "acceso: i primi dati arrivano entro un paio di minuti";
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
            MessageBox.Show(Window.GetWindow(this)!, $"Scrivi un numero di giorni tra {ResourceHistoryDatabase.MinRetentionDays} e {ResourceHistoryDatabase.MaxRetentionDays}.",
                "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (_report is { } r && days < r.RetentionDays &&
            !NetControlDialogs.Confirm(Window.GetWindow(this)!, $"Lo storico di sistema più vecchio di {days} giorni verrà cancellato subito. Continuare?", "Conservazione dello storico"))
            return;
        var (from, to, bucket) = Range();
        var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.SetResourceRetention, Text: _app) { Days = days, From = from, To = to, BucketSeconds = bucket });
        NetControlDialogs.ShowResult(Window.GetWindow(this)!, response);
        if (response is { Ok: true }) await LoadAsync();
    }

    private async Task ClearAsync()
    {
        if (!NetControlDialogs.Confirm(Window.GetWindow(this)!,
                "Cancellare tutto lo storico di CPU, memoria, disco, rete e delle app? Ripartirà da adesso. Lo storico del traffico di Rete non cambia.",
                "Cancella lo storico di sistema"))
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
            FileName = $"storico-sistema-{r.From.LocalDateTime:yyyy-MM-dd}.csv",
        };
        if (dialog.ShowDialog() != true) return;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("inizio;minuti;cpu_media;cpu_picco;memoria_media;memoria_picco;disco_media;disco_picco;lettura_b_s;scrittura_b_s;upload_b_s;download_b_s;consumo_stimato_medio_w;consumo_stimato_picco_w;scritture_temporanee_b_s;scritture_permanenti_b_s;scritture_non_classificate_b_s;gpu_media;gpu_picco");
        foreach (var p in r.Points)
            sb.AppendLine(string.Join(";", p.Start.LocalDateTime.ToString("yyyy-MM-dd HH:mm", inv), p.Minutes,
                F(p.CpuAvg), F(p.CpuMax), F(p.MemoryAvg), F(p.MemoryMax), F(p.DiskAvg), F(p.DiskMax),
                F(p.ReadPerSecond), F(p.WritePerSecond), F(p.SentPerSecond), F(p.ReceivedPerSecond),
                p.PowerAvg is { } pa ? F(pa) : "", p.PowerMax is { } pm ? F(pm) : "",
                p.TemporaryWritePerSecond is { } tw ? F(tw) : "", p.PermanentWritePerSecond is { } pw ? F(pw) : "",
                p.UnknownWritePerSecond is { } uw ? F(uw) : "",
                p.GpuAvg is { } ga ? F(ga) : "", p.GpuMax is { } gm ? F(gm) : ""));
        sb.AppendLine();
        sb.AppendLine("app;percorso;minuti_tra_le_piu_attive;cpu_media;cpu_picco;memoria_media_byte;memoria_picco_byte;letti_byte;scritti_byte;rete_byte");
        foreach (var a in r.Apps)
            sb.AppendLine(string.Join(";", Csv(a.Name), Csv(a.Path), a.Minutes, F(a.CpuAvg), F(a.CpuPeak), F(a.MemoryAvg), F(a.MemoryPeak), a.ReadBytes, a.WriteBytes, a.NetBytes));
        try
        {
            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this)!, $"Salvataggio non riuscito: {ex.Message}", "InteX Sentinel", MessageBoxButton.OK, MessageBoxImage.Warning);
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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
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
    public string PresenceText => recordedMinutes <= 0 ? "" : $"{100.0 * dto.Minutes / recordedMinutes:0}% del tempo";
    public string SearchText => $"{dto.Name} {dto.Path}";
}
