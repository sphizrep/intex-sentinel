using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.Core;
using IntExt.Core.Hardware;
using IntExt.Core.Ipc;
using IntExt.Windows.SystemMetrics;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>
/// Sistema · Panoramica: lo stato del PC in un colpo d'occhio. In alto l'uso di CPU, memoria, disco e rete,
/// poi temperature, ventole e soglie; sotto l'elenco di ciò che è oltre soglia adesso e degli avvisi recenti,
/// e le temperature per componente confrontate con la loro soglia.
/// Questa è la vista "Classica"; quella predefinita è la vista "Dinamica": una scheda madre animata
/// (<see cref="BoardScene"/>) con a destra lo stato dei componenti, il processo più pesante e gli avvisi.
/// </summary>
public sealed class SysOverviewView : UserControl
{
    /// <summary>Pagine a cui la panoramica può portare.</summary>
    public enum Target { Resources, Sensors, Charts }

    private static CultureInfo It => L.Culture;

    private readonly SystemPanel _system = SystemPanel.Shared;
    private readonly SensorMonitor? _sensors;
    private readonly UiSettings _settings;

    private readonly TextBlock _cpu = UiParts.Big();
    private readonly TextBlock _cpuDetail = UiParts.Caption("");
    private readonly TextBlock _memory = UiParts.Big();
    private readonly TextBlock _memoryDetail = UiParts.Caption("");
    private readonly TextBlock _disk = UiParts.Big();
    private readonly TextBlock _diskDetail = UiParts.Caption("");
    private readonly TextBlock _gpu = UiParts.Big();
    private readonly TextBlock _gpuDetail = UiParts.Caption("");
    private readonly TextBlock _net = UiParts.Big();
    private readonly TextBlock _netDetail = UiParts.Caption("");
    private readonly TextBlock _hottest = UiParts.Big();
    private readonly TextBlock _hottestDetail = UiParts.Caption("");
    private readonly TextBlock _fans = UiParts.Big();
    private readonly TextBlock _fansDetail = UiParts.Caption("");
    private readonly TextBlock _battery = UiParts.Big();
    private readonly TextBlock _batteryDetail = UiParts.Caption("");
    /// <summary>
    /// I nove numeri della vista classica, su una griglia sola di cinque colonne: sopra i cinque dell'uso, sotto i
    /// quattro della salute, con «Temperatura più alta» larga due colonne (sotto ha il nome del sensore, che è lungo).
    /// Prima erano due file indipendenti, una da cinque e una da quattro, e le linee fra i numeri non cadevano mai
    /// una sotto l'altra (revisione della 1.3.0).
    /// </summary>
    private readonly Grid _tiles = new() { Margin = new Thickness(0, 0, 0, 12) };
    /// <summary>Riga dei numeri della salute e colonna di «Ventole» (sui portatili «Batteria») nella griglia dei numeri.</summary>
    private const int HealthRow = 2, FansColumn = 2;
    private readonly FrameworkElement _fansKpi;
    private readonly FrameworkElement _batteryKpi;
    private bool _laptop;
    private BatteryInfo.Report? _batteryReport;
    private DateTime _batteryReportAt = DateTime.MinValue;

    /// <summary>
    /// Portatile o fisso (1.1.1): sui portatili la batteria prende il posto delle ventole nel riquadro in alto e
    /// dell'alimentatore nel disegno e nell'elenco. Si ricalcola quando cambia la scelta in Impostazioni.
    /// </summary>
    private void ApplyForm()
    {
        _laptop = PowerState.Form(_settings).IsLaptop;
        var (tile, other) = _laptop ? (_batteryKpi, _fansKpi) : (_fansKpi, _batteryKpi);
        if (_tiles.Children.Contains(other))
        {
            _tiles.Children.Remove(other);
            _tiles.Children.Add(UiParts.At(tile, HealthRow, FansColumn));
        }
        _board.BatteryMode = _laptop;
    }

    /// <summary>Capacità e cicli della batteria, letti al massimo ogni 15 secondi (cambiano lentamente).</summary>
    private BatteryInfo.Report? BatteryReport()
    {
        if (DateTime.UtcNow - _batteryReportAt < TimeSpan.FromSeconds(15)) return _batteryReport;
        _batteryReportAt = DateTime.UtcNow;
        try
        {
            _batteryReport = PowerState.BatteryReport();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _batteryReport = null;
        }
        return _batteryReport;
    }

    /// <summary>Stato della batteria in parole: «in carica · 23 W», «a batteria · circa 3 h 05 min», «carica completa».</summary>
    private static string BatteryState((int Percent, bool Charging, TimeSpan? Left) b, BatteryInfo.Report? report)
    {
        if (b.Charging)
        {
            if (b.Percent >= 100) return L.T("sys-overview.fully-charged-plugged-in");
            return report?.RateMilliwatts is > 500 and var rate ? L.T("sys-overview.charging-w", (rate / 1000.0).ToString("0", It)) : L.T("sys-overview.charging-plugged-in");
        }
        return b.Left is { } left ? L.T("sys-overview.on-battery", DeviceForm.LeftText(left)) : L.T("sys-overview.on-battery-2");
    }

    private static string BatteryHealth(BatteryInfo.Report? report) =>
        DeviceForm.HealthText(report?.FullChargeMilliwattHours, report?.DesignMilliwattHours, report?.Cycles);

    private static Brush BatteryBrush((int Percent, bool Charging, TimeSpan? Left) b) =>
        b.Percent <= 15 && !b.Charging ? UiParts.AlertBrush : b.Percent <= 30 && !b.Charging ? UiParts.WarnBrush : UiParts.GoodBrush;

    private void ShowBattery()
    {
        if (PowerState.Battery() is not { } b) { _battery.Text = "—"; _batteryDetail.Text = L.T("sys-overview.battery-not-read"); return; }
        var report = BatteryReport();
        _battery.Text = $"{b.Percent}%";
        _battery.Foreground = BatteryBrush(b);
        _batteryDetail.Text = BatteryState(b, report);
        _batteryDetail.ToolTip = BatteryState(b, report) + "\n" + BatteryHealth(report);
    }
    private readonly TextBlock _rules = UiParts.Big();
    private readonly TextBlock _rulesDetail = UiParts.Caption("");
    private readonly TextBlock _alerts = UiParts.Big();
    private readonly TextBlock _alertsDetail = UiParts.Caption("");
    private readonly StackPanel _list = new();
    private readonly StackPanel _components = new();
    // Vista classica, riquadri senza niente da elencare: lo stesso stato vuoto delle tabelle, al centro del riquadro,
    // invece di una riga di testo in alto e il resto bianco (revisione della 1.3.0: «metà pagina vuota»). Quello delle
    // temperature è senza disegno e in alto: dietro di lui c'è già il logo in filigrana, e la costellazione gli finiva sopra.
    private readonly EmptyNotice _listEmpty = new(L.T("sys-overview.no-alerts"), L.T("sys-overview.all-sensors-have-been-within-their"))
        { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly EmptyNotice _componentsEmpty = new(L.T("sys-overview.no-temperatures"), "") { Plain = true, Visibility = Visibility.Collapsed };
    private readonly TextBlock _componentsCaption = UiParts.Caption("");
    private string _signature = "?";

    // Vista dinamica.
    private readonly BoardScene _board = new();
    private readonly StackPanel _status = new();
    private readonly TextBlock _topProcess = new() { TextWrapping = TextWrapping.Wrap, Text = "—" };
    private readonly StackPanel _recent = new();
    private readonly TextBlock _heroCpu = UiParts.Big();
    private readonly TextBlock _heroCaption = UiParts.Caption("");
    private readonly TextBlock _heroRight = UiParts.Caption("");
    private readonly TextBlock _heroAlarm = UiParts.Caption("");
    private readonly DashboardModel? _model;
    private readonly System.Windows.Threading.DispatcherTimer _processTimer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(6) });
    private FrameworkElement _classicView = null!;
    private FrameworkElement _dynamicView = null!;
    private DateTime _driveAt = DateTime.MinValue;
    private string _driveText = L.T("sys-overview.disk");
    private double _driveFull;
    private bool _askingProcesses;

    public SysOverviewView(SensorMonitor? sensors, UiSettings settings, Action<Target> open, DashboardModel? model = null)
    {
        _model = model;
        _sensors = sensors;
        _settings = settings;

        for (var i = 0; i < 5; i++) _tiles.ColumnDefinitions.Add(new ColumnDefinition());
        _tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        _tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var usage = new List<FrameworkElement>();
        var toResources = L.T("sys-overview.click-for-resources-tab");
        usage.Add(UiParts.Kpi("CPU", _cpu, _cpuDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Grid, motifMetric: Metric.Cpu));
        usage.Add(UiParts.Kpi(L.T("sys-overview.memory"), _memory, _memoryDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Hexagons, motifMetric: Metric.Memory));
        usage.Add(UiParts.Kpi(L.T("sys-overview.disk"), _disk, _diskDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Rings, motifMetric: Metric.Disk));
        usage.Add(UiParts.Kpi("GPU", _gpu, _gpuDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Triangles, motifMetric: Metric.Gpu));
        usage.Add(UiParts.Kpi(L.T("sys-overview.network"), _net, _netDetail, last: true, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Waves, motifMetric: Metric.Download));

        for (var i = 0; i < usage.Count; i++) _tiles.Children.Add(UiParts.At(usage[i], 0, i));
        var toSensors = L.T("sys-overview.click-for-sensors-tab");
        var hottest = UiParts.Kpi(L.T("sys-overview.highest-temperature"), _hottest, _hottestDetail, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Triangles, motifColor: UiParts.WarnColor);
        Grid.SetColumnSpan(hottest, 2);
        _tiles.Children.Add(UiParts.At(hottest, HealthRow, 0));
        // Portatili (0.23.0, 1.1.1): al posto delle ventole, che sui portatili quasi mai si leggono, la batteria. Portatile o
        // fisso lo decide PowerState.Form (batteria + telaio; un fisso con gruppo di continuità resta fisso; scelta in Impostazioni).
        _batteryKpi = UiParts.Kpi(L.T("sys-overview.battery"), _battery, _batteryDetail, motif: MotifKind.Rings, motifColor: UiParts.GoodColor,
            toolTip: L.T("sys-overview.battery-charge-with-status-and-health"));
        _fansKpi = UiParts.Kpi(L.T("sys-overview.fans"), _fans, _fansDetail, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Rings, motifMetric: Metric.Cpu);
        _laptop = PowerState.Form(settings).IsLaptop;
        _board.BatteryMode = _laptop;
        _tiles.Children.Add(UiParts.At(_laptop ? _batteryKpi : _fansKpi, HealthRow, FansColumn));
        _tiles.Children.Add(UiParts.At(UiParts.Kpi(L.T("sys-overview.active-thresholds"), _rules, _rulesDetail, click: () => open(Target.Sensors), motif: MotifKind.Zigzag, motifColor: UiParts.GoodColor,
            toolTip: L.T("sys-overview.sensor-alert-thresholds")), HealthRow, 3));
        _tiles.Children.Add(UiParts.At(UiParts.Kpi(L.T("sys-overview.sensor-alerts"), _alerts, _alertsDetail, last: true, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Hexagons, motifColor: UiParts.WarnColor), HealthRow, 4));

        var listCard = UiParts.Card(UiParts.Stack(
            WithEmpty(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) }, _listEmpty),
            UiParts.Header(L.T("sys-overview.alerts"), UiParts.Caption(L.T("sys-overview.past-their-threshold-now-then-most"))))).CardId("alerts");

        var componentsCard = UiParts.Card(UiParts.Stack(
            WithEmpty(new ScrollViewer { Content = _components, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 0, 0) }, _componentsEmpty),
            UiParts.Header(L.T("sys-overview.temperatures-by-component"), _componentsCaption, UiParts.Button(L.T("sys-overview.open-charts"), () => open(Target.Charts))))).CardId("components");

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 320 });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        main.Children.Add(UiParts.At(listCard, 0, 0));
        main.Children.Add(UiParts.At(componentsCard, 0, 2));

        _classicView = UiParts.Stack(main, _tiles);
        _dynamicView = BuildDynamic(open);
        var views = new Grid();
        views.Children.Add(_classicView);
        views.Children.Add(_dynamicView);
        Content = UiParts.Stack(views, OverviewMode.Bar(settings, "sysOverviewMode"));
        ApplyMode();
        Accessibility.Changed += ApplyMode;
        PowerState.FormChanged += () =>
        {
            ApplyForm();
            _signature = "?";
            if (!IsVisible) return;
            RenderUsage();
            RenderSensors();
        };
        OverviewMode.Changed += () =>
        {
            ApplyMode();
            _signature = "?";
            if (!IsVisible) return;
            RenderUsage();
            RenderSensors();
        };
        _processTimer.Tick += async (_, _) => await ReadTopProcessAsync();

        _system.Updated += () => { if (IsVisible) RenderUsage(); };
        if (sensors is not null)
        {
            sensors.Updated += () => { if (IsVisible) RenderSensors(); };
            UiScope.Subscribe(sensors.Recent, (_, _) => { if (IsVisible) RenderSensors(); });
        }
        IsVisibleChanged += async (_, _) =>
        {
            _sensors?.Watch(this, IsVisible);
            ApplyMode();
            if (!IsVisible) return;
            RenderUsage();
            RenderSensors();
            if (_sensors is not null) await _sensors.PollAsync();
        };
    }

    private void ApplyMode()
    {
        var dynamic = _settings.OverviewDynamic;
        _classicView.Visibility = dynamic ? Visibility.Collapsed : Visibility.Visible;
        _dynamicView.Visibility = dynamic ? Visibility.Visible : Visibility.Collapsed;
        _board.Paused = _settings.OverviewAnimationPaused || Accessibility.ReducedMotion;
        // Il processo più pesante si chiede al servizio solo mentre la vista dinamica è a schermo.
        var ask = dynamic && IsVisible && _model is not null;
        if (ask == _processTimer.IsEnabled) return;
        if (ask) { _processTimer.Start(); _ = ReadTopProcessAsync(); }
        else _processTimer.Stop();
    }

    /// <summary>Vista dinamica: la scheda madre a sinistra, a destra lo stato senza riquadri.</summary>
    private Grid BuildDynamic(Action<Target> open)
    {
        // La scena occupa tutta l'area senza riquadro; i numeri principali le stanno sopra, come nella Panoramica di rete.
        _heroCpu.FontSize = 44;
        var heroLeft = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        heroLeft.Children.Add(_heroCpu);
        heroLeft.Children.Add(UiParts.Caption(L.T("sys-overview.processor-in-use")));
        heroLeft.Children.Add(_heroCaption);
        _heroCaption.Margin = new Thickness(0, 4, 0, 0);
        _heroRight.TextAlignment = TextAlignment.Right;
        var heroRight = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        heroRight.Children.Add(_heroRight);
        heroRight.Children.Add(_heroAlarm);
        _heroAlarm.Foreground = ChartShapes.Solid(UiParts.AlertColor);
        _heroAlarm.HorizontalAlignment = HorizontalAlignment.Right;
        var left = new Grid();
        left.Children.Add(_board);
        left.Children.Add(heroLeft);
        left.Children.Add(heroRight);

        _status.Cursor = System.Windows.Input.Cursors.Hand;
        _status.ToolTip = L.T("sys-overview.click-for-resources-tab");
        _status.MouseLeftButtonUp += (_, _) => open(Target.Resources);
        var side = new DockPanel { Margin = new Thickness(24, 0, 0, 0) };
        void Top(UIElement element)
        {
            DockPanel.SetDock(element, Dock.Top);
            side.Children.Add(element);
        }
        Top(OverviewMode.Section(L.T("sys-overview.system-status")));
        Top(_status);
        var processTitle = OverviewMode.Section(L.T("sys-overview.heaviest-process"));
        processTitle.Margin = new Thickness(0, 18, 0, 8);
        Top(processTitle);
        Top(_topProcess);
        var alertsTitle = OverviewMode.Section(L.T("sys-overview.alerts"));
        alertsTitle.Margin = new Thickness(0, 18, 0, 8);
        Top(alertsTitle);
        side.Children.Add(new ScrollViewer { Content = _recent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        layout.Children.Add(UiParts.At(left, 0, 0));
        layout.Children.Add(UiParts.At(side, 0, 1));
        return layout;
    }

    private async Task ReadTopProcessAsync()
    {
        if (_model is null || _askingProcesses) return;
        _askingProcesses = true;
        try
        {
            var response = await _model.SendAsync(new IpcRequest(IpcRequestKind.GetProcesses));
            if (response is not { Ok: true, Processes: { } data })
            {
                _topProcess.Text = L.T("sys-overview.not-available-service-isnt-running");
                return;
            }
            var top = data.Processes.Where(p => p.ProcessId != 0).MaxBy(p => p.CpuPercent);
            _topProcess.Text = top is null ? "—"
                : $"{top.Name} · CPU {top.CpuPercent.ToString("0", It)}% · RAM {ByteFormat.Format(top.WorkingSet)}";
        }
        catch (Exception ex)
        {
            _topProcess.Text = L.T("sys-overview.not-available", ex.Message);
        }
        finally
        {
            _askingProcesses = false;
        }
    }

    /// <summary>Spazio occupato sul disco di sistema, riletto al massimo ogni 30 secondi.</summary>
    private void ReadDrive()
    {
        if ((DateTime.Now - _driveAt).TotalSeconds < 30) return;
        _driveAt = DateTime.Now;
        try
        {
            var drive = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            _driveFull = drive.TotalSize == 0 ? 0 : 100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize;
            _driveText = L.T("sys-overview.disk-full", drive.Name.TrimEnd('\\'), _driveFull.ToString("0", It));
        }
        catch (Exception)
        {
            _driveText = L.T("sys-overview.disk");
        }
    }

    private float? Hottest(string component) => _sensors?.Latest is not { } latest ? null : SensorGroups.Main(latest.Sensors)
        .Where(x => x.Kind == SensorGroups.Temperature && SensorGroups.ComponentOf(x) == component)
        .Max(x => x.Value);

    private static string Degrees(float? value) => DisplayUnits.Temp(value, missing: "");

    /// <summary>Passa alla scheda madre e alla colonna di destra le letture del momento.</summary>
    private void RenderBoard(IntExt.Windows.SystemMetrics.SystemSample s, double memory)
    {
        ReadDrive();
        var accent = ThemeManager.ColorOf(Metric.Cpu);
        var cpuTemp = Hottest(SensorGroups.Cpu);
        var gpuTemp = Hottest(SensorGroups.Gpu);
        var diskTemp = Hottest(SensorGroups.Storage);
        var fans = _sensors?.Latest?.Sensors.Where(x => x.Kind == SensorGroups.Fan && x.Value > 0).ToList() ?? [];
        var net = s.NetReceivedBytesPerSec + s.NetSentBytesPerSec;
        var netPeak = Math.Max(64 * 1024, (_system.NetReceived.Stats(300)?.Max ?? 0) + (_system.NetSent.Stats(300)?.Max ?? 0));
        var disk = ByteFormat.Format((long)(s.DiskReadBytesPerSec + s.DiskWriteBytesPerSec)) + "/s";
        var memoryText = L.T("sys-overview.text", ByteFormat.Format((long)s.MemoryUsedBytes), ByteFormat.Format((long)s.MemoryTotalBytes));
        var netText = $"↓ {ByteFormat.Format((long)s.NetReceivedBytesPerSec)}/s · ↑ {ByteFormat.Format((long)s.NetSentBytesPerSec)}/s";

        _board.HasData = true;
        _board.Cpu = s.CpuPercent;
        _board.Memory = memory;
        _board.Disk = s.DiskActivePercent;
        _board.CpuDetail = Degrees(cpuTemp);
        _board.MemoryDetail = memoryText;
        _board.DiskTitle = _driveText;
        _board.DiskDetail = L.T("sys-overview.activity", s.DiskActivePercent.ToString("0", It), disk, diskTemp is null ? "" : " · " + Degrees(diskTemp));
        _board.NetDetail = netText;
        var gpu = BusiestGpu();
        _board.Gpu = gpu?.Utilization;
        _board.GpuTitle = "GPU" + (gpu is null ? "" : $" {gpu.Utilization.ToString("0", It)}%") + (gpuTemp is null ? "" : $" · {Degrees(gpuTemp)}");
        _board.GpuDetail = gpu is not null ? $"{SystemView.ShortGpu(gpu.Name)} · {SystemView.Memory(gpu.DedicatedUsed > 0 ? gpu.DedicatedUsed : gpu.SharedUsed, gpu.DedicatedTotal > 0 ? gpu.DedicatedTotal : gpu.SharedTotal)}"
            : gpuTemp is null ? L.T("sys-overview.not-read-by-windows") : L.T("sys-overview.graphics-cards-highest-temperature");
        _board.FanRpm = fans.Count == 0 ? null : fans.Max(f => f.Value);
        _board.FanText = fans.Count == 0 ? L.T("sys-overview.fan") : L.T("sys-overview.fan-rpm", fans.Max(f => f.Value ?? 0).ToString("N0", It));
        // Alimentatore: il "Consumo stimato" di Risorse (processore e scheda video, o il totale se l'alimentatore lo misura).
        var watts = _sensors?.Latest?.PowerWatts;
        _board.PowerWatts = watts;
        _board.PowerDetail = _sensors?.Power.Stats(300) is { } ps ? L.T("sys-overview.estimated-5-min-average-w", ps.Average.ToString("0", It)) : L.T("sys-overview.estimated-power");
        // Batteria (1.1.1): sui portatili nel disegno al posto dell'alimentatore; su un fisso con gruppo di continuità solo in elenco.
        var battery = PowerState.Battery();
        var batteryReport = battery is null ? null : BatteryReport();
        _board.BatteryPercent = battery?.Percent;
        _board.BatteryCharging = battery?.Charging ?? false;
        _board.BatteryDetail = battery is { } bt ? BatteryState(bt, batteryReport) : L.T("sys-overview.not-read-by-windows");
        // Allarme: finché un sensore resta oltre la sua soglia. Il rosso va al pezzo che ha il problema, e si spegne alla
        // lettura seguente quando il valore rientra o la soglia viene alzata; l'avviso resta negli elenchi. Prima durava
        // dieci minuti dall'ultimo avviso, qualunque cosa succedesse, e colorava il componente più impegnato (1.3.0).
        var alarms = _sensors?.Active ?? [];
        _board.Alarms = OverviewAlarm.Parts(alarms);
        _board.Alarm = alarms.Count > 0;
        _heroAlarm.Text = alarms.Count == 0 ? "" : "▲ " + OverviewAlarm.Headline(alarms);
        _heroCpu.Text = s.CpuPercent.ToString("0", It) + "%";
        _heroCaption.Text = L.T("sys-overview.ram-disk", memory.ToString("0", It), gpuTemp is null ? "" : " · GPU " + Degrees(gpuTemp), s.DiskActivePercent.ToString("0", It));
        var hot = new[] { cpuTemp, gpuTemp, diskTemp }.Where(t => t is not null).Max();
        _heroRight.Text = string.Join("\n", new[]
        {
            _board.FanRpm is null ? null : L.T("sys-overview.fan-rpm-2", _board.FanRpm.Value.ToString("N0", It)),
            hot is null ? null : L.T("sys-overview.hottest", Degrees(hot)),
            _laptop && battery is { } hb ? L.T("sys-overview.battery-2", hb.Percent) : null,
            watts is { } pw ? L.T("sys-overview.power-w", pw.ToString("0", It)) : null,
        }.Where(x => x is not null));
        if (_board.Paused) _board.Refresh();

        // Come nel disegno: rossa la riga del componente in allarme, ambra quella del più impegnato.
        var busiest = _board.Busiest;
        var alarmed = _board.Alarms;
        Color Tone(AlarmParts part, Color normal) => (alarmed & part) != 0 ? UiParts.AlertColor : normal;
        Color Of(BoardPart part) => busiest == part ? UiParts.WarnColor : accent;
        _status.Children.Clear();
        _status.Children.Add(OverviewMode.Row("CPU", s.CpuPercent.ToString("0", It) + "%", cpuTemp is null ? Average(_system.Cpu) : Degrees(cpuTemp) + " · " + Average(_system.Cpu), s.CpuPercent / 100, Tone(AlarmParts.Cpu, Of(BoardPart.Cpu))));
        _status.Children.Add(OverviewMode.Row("RAM", memory.ToString("0", It) + "%", memoryText, memory / 100, Of(BoardPart.Memory)));
        if (gpu is not null)
            _status.Children.Add(OverviewMode.Row("GPU", gpu.Utilization.ToString("0", It) + "%",
                SystemView.ShortGpu(gpu.Name) + (gpuTemp is null ? "" : " · " + Degrees(gpuTemp)), gpu.Utilization / 100, Tone(AlarmParts.Gpu, accent)));
        else if (gpuTemp is not null)
            _status.Children.Add(OverviewMode.Row("GPU", Degrees(gpuTemp), L.T("sys-overview.temperature"), gpuTemp.Value / 100, Tone(AlarmParts.Gpu, accent)));
        _status.Children.Add(OverviewMode.Row(_driveText, L.T("sys-overview.active", s.DiskActivePercent.ToString("0", It)), disk, s.DiskActivePercent / 100, Tone(AlarmParts.Disk, Of(BoardPart.Disk))));
        _status.Children.Add(OverviewMode.Row(L.T("sys-overview.network"), ByteFormat.Format((long)net) + "/s", netText, net / netPeak, accent));
        if (battery is { } bat && (_laptop || DeviceForm.Normalize(_settings.DeviceForm) == DeviceForm.Auto))
        {
            // Portatile: la batteria al posto dell'alimentatore. Fisso: la batteria che Windows vede è il gruppo di continuità.
            var name = _laptop ? L.T("sys-overview.battery") : L.T("sys-overview.ups");
            var color = ((SolidColorBrush)BatteryBrush(bat)).Color;
            // Stato su una riga e salute sulla seguente: tutto di fila non stava nell'elenco e finiva con «…».
            _status.Children.Add(OverviewMode.Row(name, bat.Percent + "%", BatteryState(bat, batteryReport) + (_laptop ? "\n" + BatteryHealth(batteryReport) : ""),
                bat.Percent / 100.0, color, _laptop ? BatteryHealthNote : UpsNote, wrap: true));
        }
        if (watts is { } psu && !_laptop)
        {
            var peak = Math.Max(psu, _sensors?.Power.Stats(3600)?.Max ?? psu);
            _status.Children.Add(OverviewMode.Row(L.T("sys-overview.power-supply"), psu.ToString("0", It) + " W", L.T("sys-overview.estimated-power-1-h-peak-w", peak.ToString("0", It)),
                peak > 0 ? psu / peak : 0, accent, SystemView.PowerNote));
        }
    }

    private static string BatteryHealthNote =>
        L.T("sys-overview.health-todays-full-charge-capacity-compared");

    private static string UpsNote =>
        L.T("sys-overview.windows-sees-battery-but-this-is");

    private void RenderUsage()
    {
        if (_system.Last is not { } s)
        {
            _cpuDetail.Text = _system.Failure ?? L.T("sys-overview.reading");
            return;
        }
        var memory = s.MemoryTotalBytes == 0 ? 0 : 100.0 * s.MemoryUsedBytes / s.MemoryTotalBytes;
        if (_settings.OverviewDynamic)
        {
            RenderBoard(s, memory);
            return;
        }
        Percent(_cpu, s.CpuPercent, Metric.Cpu);
        Percent(_memory, memory, Metric.Memory);
        Percent(_disk, s.DiskActivePercent, Metric.Disk);
        _cpuDetail.Text = Average(_system.Cpu);
        _memoryDetail.Text = L.T("sys-overview.text", ByteFormat.Format((long)s.MemoryUsedBytes), ByteFormat.Format((long)s.MemoryTotalBytes));
        _diskDetail.Text = Average(_system.Disk);
        if (BusiestGpu() is { } g)
        {
            Percent(_gpu, g.Utilization, Metric.Gpu);
            _gpuDetail.Text = SystemView.ShortGpu(g.Name);
        }
        else
        {
            _gpu.Text = "—";
            _gpuDetail.Text = GpuPanel.Shared.Failure ?? L.T("sys-overview.reading");
        }
        _net.Text = "↓ " + ByteFormat.Format((long)s.NetReceivedBytesPerSec) + "/s";
        _net.Foreground = ChartShapes.Solid(ThemeManager.ColorOf(Metric.Download));
        _netDetail.Text = "↑ " + ByteFormat.Format((long)s.NetSentBytesPerSec) + "/s";
    }

    /// <summary>La scheda video più usata in questo momento (l'NPU è nella pagina Processore).</summary>
    private static IntExt.Core.Hardware.GpuAdapterSample? BusiestGpu() => GpuPanel.Shared.Gpus.MaxBy(a => a.Utilization);

    private static void Percent(TextBlock target, double value, Metric metric)
    {
        target.Text = value.ToString("0", It) + "%";
        target.Foreground = value >= 90 ? UiParts.AlertBrush : ChartShapes.Solid(ThemeManager.ColorOf(metric));
    }

    private static string Average(MetricHistory history) =>
        history.Stats(300) is { } stats ? L.T("sys-overview.average-peak-5-min", stats.Average.ToString("0", It), stats.Max.ToString("0", It)) : "";

    private void RenderSensors()
    {
        var enabled = _settings.SensorThresholds.Count(r => r.Enabled && r.Value > 0);
        _rules.Text = L.T("sys-overview.text", enabled, _settings.SensorThresholds.Count);

        var recent = _sensors?.Recent.ToList() ?? [];
        _alerts.Text = recent.Count.ToString("N0");
        _alerts.Foreground = recent.Count > 0 ? UiParts.WarnBrush : UiParts.GoodBrush;
        _alertsDetail.Text = recent.Count == 0 ? L.T("sys-overview.none-since-app-was-opened") : L.T("sys-overview.last", DisplayUnits.WhenPhrase(recent[0].Time));

        if (_sensors?.Latest is not { } s)
        {
            _hottestDetail.Text = _sensors?.Error ?? L.T("sys-overview.reading-sensors");
            _rulesDetail.Text = "";
            RenderList([], recent);
            // Finché la prima lettura non è arrivata non si sa ancora se manca qualcosa: il riquadro resta in attesa.
            NoTemperatures(_sensors?.Error);
            return;
        }

        var readings = SensorGroups.Main(s.Sensors);
        var temps = readings.Where(x => x.Kind == SensorGroups.Temperature).ToList();
        var hot = temps.MaxBy(x => x.Value);
        _hottest.Text = DisplayUnits.Temp(hot?.Value);
        _hottestDetail.Text = hot is null
            ? (s.DriverInstalled ? L.T("sys-overview.no-temperatures-read") : L.T("sys-overview.pawnio-driver-not-installed-gpu-and"))
            : $"{SensorGroups.Label(SensorGroups.ComponentOf(hot))} · {hot.Hardware} · {hot.Name}";
        _hottestDetail.ToolTip = _hottestDetail.Text;

        var fans = s.Sensors.Where(x => x.Kind == SensorGroups.Fan).ToList();
        if (_laptop) ShowBattery();
        _fans.Text = fans.Count == 0 ? "—" : L.T("sys-overview.text", fans.Count(f => f.Value > 0), fans.Count);
        _fansDetail.Text = fans.Count == 0
            ? (s.DriverInstalled ? L.T("sys-overview.no-fans-detected") : L.T("sys-overview.needs-pawnio-driver"))
            : L.T("sys-overview.running-fastest-at-rpm", fans.Max(f => f.Value ?? 0).ToString("N0", It));

        var over = readings.Select(x => (Sensor: x, Rule: Exceeded(x))).Where(x => x.Rule is not null).ToList();
        _rules.Foreground = over.Count > 0 ? UiParts.AlertBrush : UiParts.GoodBrush;
        if (hot is not null && Exceeded(hot) is not null) _hottest.Foreground = UiParts.AlertBrush;
        else _hottest.ClearValue(TextBlock.ForegroundProperty);
        _rulesDetail.Text = over.Count switch
        {
            0 => L.T("sys-overview.no-sensors-past-their-threshold"),
            1 => L.T("sys-overview.1-sensor-past-its-threshold-now"),
            _ => L.T("sys-overview.sensors-past-their-threshold-now", over.Count),
        };

        RenderComponents(temps, s.DriverInstalled ? L.T("sys-overview.this-pc-doesnt-make-any-available") : L.T("sys-overview.pawnio-driver-is-needed-sensors-tab"));
        RenderList(over!, recent);
    }

    /// <summary>La soglia (attiva) che la lettura sta superando in questo momento, o null.</summary>
    private SensorThresholdRule? Exceeded(SensorDto sensor)
    {
        var component = SensorGroups.ComponentOf(sensor);
        // Le soglie "sotto" (ventola ferma) restano fuori: un connettore vuoto segna sempre 0 e non è un problema.
        return _settings.SensorThresholds.FirstOrDefault(r =>
            r.Enabled && !r.Below && r.Value > 0 && r.Kind == sensor.Kind && r.Component == component && sensor.Value > r.Value);
    }

    private void RenderList(List<(SensorDto Sensor, SensorThresholdRule Rule)> over, List<SensorAlertRow> recent)
    {
        var signature = string.Join(",", over.Select(o => $"{SensorGroups.Key(o.Sensor)}={o.Sensor.Value:0}")) + "|" + recent.Count + "|" + recent.FirstOrDefault()?.Time.Ticks;
        if (signature == _signature) return;
        _signature = signature;

        var target = _settings.OverviewDynamic ? _recent : _list;
        target.Children.Clear();
        var now = DateTimeOffset.Now;
        foreach (var (sensor, rule) in over.OrderByDescending(o => o.Sensor.Value))
            target.Children.Add(OverviewMode.EventRow(UiParts.AlertBrush, now,
                L.T("sys-overview.now", SensorGroups.Label(SensorGroups.ComponentOf(sensor)), sensor.Value?.ToString("0", It), rule.Unit),
                L.T("sys-overview.threshold", sensor.Name, sensor.Hardware, rule.Value.ToString("0", It), rule.Unit), null, null));
        foreach (var alert in recent.Take(_settings.OverviewDynamic ? 8 : 50))
            target.Children.Add(OverviewMode.EventRow(UiParts.WarnBrush, alert.Time, alert.Title, alert.Text, null, null));
        _listEmpty.Visibility = _list.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (target.Children.Count == 0 && _settings.OverviewDynamic)
            target.Children.Add(UiParts.Caption(L.T("sys-overview.no-alerts-2"), wrap: true));
    }

    /// <summary>Il riquadro delle temperature senza niente da mostrare: lo dice lo stato vuoto, con il motivo. Null lo toglie.</summary>
    private void NoTemperatures(string? why)
    {
        if (why is not null)
        {
            _components.Children.Clear();
            _componentsCaption.Text = "";
            _componentsEmpty.Detail = why;
        }
        _componentsEmpty.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Un elenco e, sopra, il suo stato vuoto: sta al centro del riquadro quando l'elenco non ha righe.</summary>
    private static Grid WithEmpty(ScrollViewer list, EmptyNotice empty)
    {
        var both = new Grid();
        both.Children.Add(list);
        both.Children.Add(empty);
        return both;
    }

    /// <summary>Per ogni componente: la temperatura più alta, con una barra che la confronta con la soglia.</summary>
    private void RenderComponents(List<SensorDto> temps, string whyNone)
    {
        _components.Children.Clear();
        var groups = temps.GroupBy(SensorGroups.ComponentOf)
            .OrderBy(g => SensorGroups.Order.ToList().IndexOf(g.Key)).ToList();
        _componentsCaption.Text = groups.Count == 0 ? "" : L.T("sys-overview.each-components-highest-against-its-threshold");
        NoTemperatures(groups.Count == 0 ? whyNone : null);
        if (groups.Count == 0) return;
        foreach (var group in groups)
        {
            var value = group.Max(x => x.Value) ?? 0;
            var rule = _settings.SensorThresholds.FirstOrDefault(r => r.Kind == SensorGroups.Temperature && r.Component == group.Key && r.Enabled && r.Value > 0);
            var limit = rule?.Value ?? 100;
            var ratio = Math.Clamp(value / limit, 0, 1);
            var brush = rule is not null && value > rule.Value ? UiParts.AlertBrush
                : ratio >= 0.9 ? UiParts.WarnBrush
                : ChartShapes.Solid(ThemeManager.ColorOf(Metric.Cpu));

            var head = new DockPanel();
            var number = new TextBlock { Text = DisplayUnits.Temp(value), FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(number, Dock.Right);
            head.Children.Add(number);
            var threshold = UiParts.Caption(rule is null ? L.T("sys-overview.no-active-thresholds") : L.T("sys-overview.threshold-2", DisplayUnits.Temp(rule.Value)));
            threshold.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(threshold, Dock.Right);
            head.Children.Add(threshold);
            head.Children.Add(new TextBlock { Text = SensorGroups.Label(group.Key), TextTrimming = TextTrimming.CharacterEllipsis });

            // Barra: la parte piena è la temperatura rispetto alla soglia (o a 100 °C se non c'è soglia).
            var track = new Grid { Height = 6, Margin = new Thickness(0, 6, 0, 14) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, ratio), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - ratio), GridUnitType.Star) });
            var back = new Border { CornerRadius = new CornerRadius(3) };
            back.SetResourceReference(Border.BackgroundProperty, "AppGridBrush");
            Grid.SetColumnSpan(back, 2);
            track.Children.Add(back);
            track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = brush });

            var block = new StackPanel { ToolTip = string.Join("\n", group.OrderByDescending(x => x.Value).Take(8).Select(x => $"{x.Name} ({x.Hardware}): {x.Value?.ToString("0", It)} °C")) };
            block.Children.Add(head);
            block.Children.Add(track);
            _components.Children.Add(block);
        }
    }
}
