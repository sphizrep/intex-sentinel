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

    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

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
            if (b.Percent >= 100) return "carica completa · alimentatore collegato";
            return report?.RateMilliwatts is > 500 and var rate ? $"in carica · {(rate / 1000.0).ToString("0", It)} W" : "in carica · alimentatore collegato";
        }
        return b.Left is { } left ? "a batteria · " + DeviceForm.LeftText(left) : "a batteria";
    }

    private static string BatteryHealth(BatteryInfo.Report? report) =>
        DeviceForm.HealthText(report?.FullChargeMilliwattHours, report?.DesignMilliwattHours, report?.Cycles);

    private static Brush BatteryBrush((int Percent, bool Charging, TimeSpan? Left) b) =>
        b.Percent <= 15 && !b.Charging ? UiParts.AlertBrush : b.Percent <= 30 && !b.Charging ? UiParts.WarnBrush : UiParts.GoodBrush;

    private void ShowBattery()
    {
        if (PowerState.Battery() is not { } b) { _battery.Text = "—"; _batteryDetail.Text = "batteria non letta"; return; }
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
    private readonly EmptyNotice _listEmpty = new("Nessun avviso", "Tutti i sensori sono sotto le soglie da quando l'app è aperta.")
        { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly EmptyNotice _componentsEmpty = new("Nessuna temperatura", "") { Plain = true, Visibility = Visibility.Collapsed };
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
    private string _driveText = "Disco";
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
        const string toResources = "Clic per la scheda Risorse.";
        usage.Add(UiParts.Kpi("CPU", _cpu, _cpuDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Grid, motifMetric: Metric.Cpu));
        usage.Add(UiParts.Kpi("Memoria", _memory, _memoryDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Hexagons, motifMetric: Metric.Memory));
        usage.Add(UiParts.Kpi("Disco", _disk, _diskDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Rings, motifMetric: Metric.Disk));
        usage.Add(UiParts.Kpi("GPU", _gpu, _gpuDetail, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Triangles, motifMetric: Metric.Gpu));
        usage.Add(UiParts.Kpi("Rete", _net, _netDetail, last: true, click: () => open(Target.Resources), toolTip: toResources, motif: MotifKind.Waves, motifMetric: Metric.Download));

        for (var i = 0; i < usage.Count; i++) _tiles.Children.Add(UiParts.At(usage[i], 0, i));
        const string toSensors = "Clic per la scheda Sensori.";
        var hottest = UiParts.Kpi("Temperatura più alta", _hottest, _hottestDetail, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Triangles, motifColor: UiParts.WarnColor);
        Grid.SetColumnSpan(hottest, 2);
        _tiles.Children.Add(UiParts.At(hottest, HealthRow, 0));
        // Portatili (0.23.0, 1.1.1): al posto delle ventole, che sui portatili quasi mai si leggono, la batteria. Portatile o
        // fisso lo decide PowerState.Form (batteria + telaio; un fisso con gruppo di continuità resta fisso; scelta in Impostazioni).
        _batteryKpi = UiParts.Kpi("Batteria", _battery, _batteryDetail, motif: MotifKind.Rings, motifColor: UiParts.GoodColor,
            toolTip: "Carica della batteria come la legge Windows, con stato e salute (capacità di oggi rispetto a quella di progetto).\n" +
                     "A batteria le animazioni si fermano da sole, salvo Animazioni «Complete». Portatile o fisso: Impostazioni › Generale.");
        _fansKpi = UiParts.Kpi("Ventole", _fans, _fansDetail, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Rings, motifMetric: Metric.Cpu);
        _laptop = PowerState.Form(settings).IsLaptop;
        _board.BatteryMode = _laptop;
        _tiles.Children.Add(UiParts.At(_laptop ? _batteryKpi : _fansKpi, HealthRow, FansColumn));
        _tiles.Children.Add(UiParts.At(UiParts.Kpi("Soglie attive", _rules, _rulesDetail, click: () => open(Target.Sensors), motif: MotifKind.Zigzag, motifColor: UiParts.GoodColor,
            toolTip: "Soglie degli avvisi sui sensori. Clic per modificarle nella scheda Sensori."), HealthRow, 3));
        _tiles.Children.Add(UiParts.At(UiParts.Kpi("Avvisi dei sensori", _alerts, _alertsDetail, last: true, click: () => open(Target.Sensors), toolTip: toSensors, motif: MotifKind.Hexagons, motifColor: UiParts.WarnColor), HealthRow, 4));

        var listCard = UiParts.Card(UiParts.Stack(
            WithEmpty(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 10, 0, 0) }, _listEmpty),
            UiParts.Header("Avvisi", UiParts.Caption("prima ciò che è oltre soglia adesso, poi gli avvisi dal più recente")))).CardId("alerts");

        var componentsCard = UiParts.Card(UiParts.Stack(
            WithEmpty(new ScrollViewer { Content = _components, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 0, 0) }, _componentsEmpty),
            UiParts.Header("Temperature per componente", _componentsCaption, UiParts.Button("Apri i grafici", () => open(Target.Charts))))).CardId("components");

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
        heroLeft.Children.Add(UiParts.Caption("processore in uso"));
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
        _status.ToolTip = "Clic per la scheda Risorse.";
        _status.MouseLeftButtonUp += (_, _) => open(Target.Resources);
        var side = new DockPanel { Margin = new Thickness(24, 0, 0, 0) };
        void Top(UIElement element)
        {
            DockPanel.SetDock(element, Dock.Top);
            side.Children.Add(element);
        }
        Top(OverviewMode.Section("Stato del sistema"));
        Top(_status);
        var processTitle = OverviewMode.Section("Processo più pesante");
        processTitle.Margin = new Thickness(0, 18, 0, 8);
        Top(processTitle);
        Top(_topProcess);
        var alertsTitle = OverviewMode.Section("Avvisi");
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
                _topProcess.Text = "Non disponibile: il servizio non è in esecuzione.";
                return;
            }
            var top = data.Processes.Where(p => p.ProcessId != 0).MaxBy(p => p.CpuPercent);
            _topProcess.Text = top is null ? "—"
                : $"{top.Name} · CPU {top.CpuPercent.ToString("0", It)}% · RAM {ByteFormat.Format(top.WorkingSet)}";
        }
        catch (Exception ex)
        {
            _topProcess.Text = $"Non disponibile: {ex.Message}";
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
            _driveText = $"Disco {drive.Name.TrimEnd('\\')} {_driveFull.ToString("0", It)}% pieno";
        }
        catch (Exception)
        {
            _driveText = "Disco";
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
        var memoryText = $"{ByteFormat.Format((long)s.MemoryUsedBytes)} di {ByteFormat.Format((long)s.MemoryTotalBytes)}";
        var netText = $"↓ {ByteFormat.Format((long)s.NetReceivedBytesPerSec)}/s · ↑ {ByteFormat.Format((long)s.NetSentBytesPerSec)}/s";

        _board.HasData = true;
        _board.Cpu = s.CpuPercent;
        _board.Memory = memory;
        _board.Disk = s.DiskActivePercent;
        _board.CpuDetail = Degrees(cpuTemp);
        _board.MemoryDetail = memoryText;
        _board.DiskTitle = _driveText;
        _board.DiskDetail = $"Attività {s.DiskActivePercent.ToString("0", It)}% · {disk}" + (diskTemp is null ? "" : " · " + Degrees(diskTemp));
        _board.NetDetail = netText;
        var gpu = BusiestGpu();
        _board.Gpu = gpu?.Utilization;
        _board.GpuTitle = "GPU" + (gpu is null ? "" : $" {gpu.Utilization.ToString("0", It)}%") + (gpuTemp is null ? "" : $" · {Degrees(gpuTemp)}");
        _board.GpuDetail = gpu is not null ? $"{SystemView.ShortGpu(gpu.Name)} · {SystemView.Memory(gpu.DedicatedUsed > 0 ? gpu.DedicatedUsed : gpu.SharedUsed, gpu.DedicatedTotal > 0 ? gpu.DedicatedTotal : gpu.SharedTotal)}"
            : gpuTemp is null ? "non letta da Windows" : "temperatura più alta della scheda video";
        _board.FanRpm = fans.Count == 0 ? null : fans.Max(f => f.Value);
        _board.FanText = fans.Count == 0 ? "Ventola" : $"Ventola · {fans.Max(f => f.Value ?? 0).ToString("N0", It)} RPM";
        // Alimentatore: il "Consumo stimato" di Risorse (processore e scheda video, o il totale se l'alimentatore lo misura).
        var watts = _sensors?.Latest?.PowerWatts;
        _board.PowerWatts = watts;
        _board.PowerDetail = _sensors?.Power.Stats(300) is { } ps ? $"stimati · media 5 min {ps.Average.ToString("0", It)} W" : "consumo stimato";
        // Batteria (1.1.1): sui portatili nel disegno al posto dell'alimentatore; su un fisso con gruppo di continuità solo in elenco.
        var battery = PowerState.Battery();
        var batteryReport = battery is null ? null : BatteryReport();
        _board.BatteryPercent = battery?.Percent;
        _board.BatteryCharging = battery?.Charging ?? false;
        _board.BatteryDetail = battery is { } bt ? BatteryState(bt, batteryReport) : "non letta da Windows";
        // Allarme: finché un sensore resta oltre la sua soglia. Il rosso va al pezzo che ha il problema, e si spegne alla
        // lettura seguente quando il valore rientra o la soglia viene alzata; l'avviso resta negli elenchi. Prima durava
        // dieci minuti dall'ultimo avviso, qualunque cosa succedesse, e colorava il componente più impegnato (1.3.0).
        var alarms = _sensors?.Active ?? [];
        _board.Alarms = OverviewAlarm.Parts(alarms);
        _board.Alarm = alarms.Count > 0;
        _heroAlarm.Text = alarms.Count == 0 ? "" : "▲ " + OverviewAlarm.Headline(alarms);
        _heroCpu.Text = s.CpuPercent.ToString("0", It) + "%";
        _heroCaption.Text = $"RAM {memory.ToString("0", It)}%" + (gpuTemp is null ? "" : " · GPU " + Degrees(gpuTemp))
            + $" · disco {s.DiskActivePercent.ToString("0", It)}%";
        var hot = new[] { cpuTemp, gpuTemp, diskTemp }.Where(t => t is not null).Max();
        _heroRight.Text = string.Join("\n", new[]
        {
            _board.FanRpm is null ? null : $"Ventola {_board.FanRpm.Value.ToString("N0", It)} RPM",
            hot is null ? null : "Più caldo " + Degrees(hot),
            _laptop && battery is { } hb ? $"Batteria {hb.Percent}%" : null,
            watts is { } pw ? $"Consumo ~{pw.ToString("0", It)} W" : null,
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
            _status.Children.Add(OverviewMode.Row("GPU", Degrees(gpuTemp), "temperatura", gpuTemp.Value / 100, Tone(AlarmParts.Gpu, accent)));
        _status.Children.Add(OverviewMode.Row(_driveText, s.DiskActivePercent.ToString("0", It) + "% attivo", disk, s.DiskActivePercent / 100, Tone(AlarmParts.Disk, Of(BoardPart.Disk))));
        _status.Children.Add(OverviewMode.Row("Rete", ByteFormat.Format((long)net) + "/s", netText, net / netPeak, accent));
        if (battery is { } bat && (_laptop || DeviceForm.Normalize(_settings.DeviceForm) == DeviceForm.Auto))
        {
            // Portatile: la batteria al posto dell'alimentatore. Fisso: la batteria che Windows vede è il gruppo di continuità.
            var name = _laptop ? "Batteria" : "Gruppo di continuità";
            var color = ((SolidColorBrush)BatteryBrush(bat)).Color;
            // Stato su una riga e salute sulla seguente: tutto di fila non stava nell'elenco e finiva con «…».
            _status.Children.Add(OverviewMode.Row(name, bat.Percent + "%", BatteryState(bat, batteryReport) + (_laptop ? "\n" + BatteryHealth(batteryReport) : ""),
                bat.Percent / 100.0, color, _laptop ? BatteryHealthNote : UpsNote, wrap: true));
        }
        if (watts is { } psu && !_laptop)
        {
            var peak = Math.Max(psu, _sensors?.Power.Stats(3600)?.Max ?? psu);
            _status.Children.Add(OverviewMode.Row("Alimentatore", psu.ToString("0", It) + " W", "consumo stimato · picco 1 h " + peak.ToString("0", It) + " W",
                peak > 0 ? psu / peak : 0, accent, SystemView.PowerNote));
        }
    }

    private const string BatteryHealthNote =
        "Salute = capacità a piena carica di oggi rispetto a quella di progetto, come la dà Windows (100% = come nuova).\n" +
        "I cicli di carica compaiono solo se il firmware del portatile li comunica. Nessun permesso di amministratore.";

    private const string UpsNote =
        "Windows vede una batteria ma il PC è un fisso: di solito è un gruppo di continuità collegato via USB.\n" +
        "Se invece è un portatile, sceglilo in Impostazioni › Generale › Tipo di PC.";

    private void RenderUsage()
    {
        if (_system.Last is not { } s)
        {
            _cpuDetail.Text = _system.Failure ?? "in lettura…";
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
        _memoryDetail.Text = $"{ByteFormat.Format((long)s.MemoryUsedBytes)} di {ByteFormat.Format((long)s.MemoryTotalBytes)}";
        _diskDetail.Text = Average(_system.Disk);
        if (BusiestGpu() is { } g)
        {
            Percent(_gpu, g.Utilization, Metric.Gpu);
            _gpuDetail.Text = SystemView.ShortGpu(g.Name);
        }
        else
        {
            _gpu.Text = "—";
            _gpuDetail.Text = GpuPanel.Shared.Failure ?? "in lettura…";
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
        history.Stats(300) is { } stats ? $"media {stats.Average.ToString("0", It)}% · picco {stats.Max.ToString("0", It)}% (5 min)" : "";

    private void RenderSensors()
    {
        var enabled = _settings.SensorThresholds.Count(r => r.Enabled && r.Value > 0);
        _rules.Text = $"{enabled} di {_settings.SensorThresholds.Count}";

        var recent = _sensors?.Recent.ToList() ?? [];
        _alerts.Text = recent.Count.ToString("N0");
        _alerts.Foreground = recent.Count > 0 ? UiParts.WarnBrush : UiParts.GoodBrush;
        _alertsDetail.Text = recent.Count == 0 ? "nessuno da quando l'app è aperta" : $"l'ultimo {DisplayUnits.WhenPhrase(recent[0].Time)}";

        if (_sensors?.Latest is not { } s)
        {
            _hottestDetail.Text = _sensors?.Error ?? "lettura dei sensori…";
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
            ? (s.DriverInstalled ? "nessuna temperatura letta" : "driver PawnIO non installato: solo GPU e dischi")
            : $"{SensorGroups.ComponentOf(hot)} · {hot.Hardware} · {hot.Name}";
        _hottestDetail.ToolTip = _hottestDetail.Text;

        var fans = s.Sensors.Where(x => x.Kind == SensorGroups.Fan).ToList();
        if (_laptop) ShowBattery();
        _fans.Text = fans.Count == 0 ? "—" : $"{fans.Count(f => f.Value > 0)} di {fans.Count}";
        _fansDetail.Text = fans.Count == 0
            ? (s.DriverInstalled ? "nessuna ventola rilevata" : "serve il driver PawnIO")
            : $"attive · la più veloce a {fans.Max(f => f.Value ?? 0).ToString("N0", It)} RPM";

        var over = readings.Select(x => (Sensor: x, Rule: Exceeded(x))).Where(x => x.Rule is not null).ToList();
        _rules.Foreground = over.Count > 0 ? UiParts.AlertBrush : UiParts.GoodBrush;
        if (hot is not null && Exceeded(hot) is not null) _hottest.Foreground = UiParts.AlertBrush;
        else _hottest.ClearValue(TextBlock.ForegroundProperty);
        _rulesDetail.Text = over.Count switch
        {
            0 => "nessun sensore oltre soglia",
            1 => "1 sensore oltre soglia adesso",
            _ => $"{over.Count} sensori oltre soglia adesso",
        };

        RenderComponents(temps, s.DriverInstalled ? "Il PC non ne fa leggere nessuna." : "Serve il driver PawnIO: lo spiega la scheda Sensori.");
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
                $"{SensorGroups.ComponentOf(sensor)}: {sensor.Value?.ToString("0", It)} {rule.Unit} adesso",
                $"{sensor.Name} ({sensor.Hardware}) · soglia {rule.Value.ToString("0", It)} {rule.Unit}", null, null));
        foreach (var alert in recent.Take(_settings.OverviewDynamic ? 8 : 50))
            target.Children.Add(OverviewMode.EventRow(UiParts.WarnBrush, alert.Time, alert.Title, alert.Text, null, null));
        _listEmpty.Visibility = _list.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (target.Children.Count == 0 && _settings.OverviewDynamic)
            target.Children.Add(UiParts.Caption("Nessun avviso: tutti i sensori sono sotto le soglie da quando l'app è aperta.", wrap: true));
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
        _componentsCaption.Text = groups.Count == 0 ? "" : "la più alta di ogni componente, rispetto alla soglia";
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
            var threshold = UiParts.Caption(rule is null ? "nessuna soglia attiva" : $"soglia {DisplayUnits.Temp(rule.Value)}");
            threshold.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(threshold, Dock.Right);
            head.Children.Add(threshold);
            head.Children.Add(new TextBlock { Text = group.Key, TextTrimming = TextTrimming.CharacterEllipsis });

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
