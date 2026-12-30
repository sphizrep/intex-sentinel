using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Hardware;
using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>
/// Sistema · Risorse: CPU, memoria, disco, rete, temperature e ventole sull'intervallo scelto (da 60 secondi a 24 ore),
/// ognuno con le sue statistiche. Nei grafici dei sensori le soglie attive compaiono come linee tratteggiate.
/// Raccoglie anche i grafici della vecchia scheda Sistema · Grafici (0.16.2).
/// </summary>
public partial class SystemView : UserControl
{
    /// <summary>Intervalli disponibili, in secondi.</summary>
    public static readonly int[] Ranges = [60, 300, 900, 3600, 4 * 3600, 24 * 3600];

    private static CultureInfo It => L.Culture;
    private readonly SystemPanel _system = SystemPanel.Shared;
    private UiSettings? _settings;
    private int _range = Ranges[0];
    private CardBoard? _cards;
    private SensorMonitor? _sensors;
    private const int MaxFans = 6;

    private readonly LineChart _temps = SensorChart(v => DisplayUnits.Temp(v));
    private readonly LineChart _fans = SensorChart(v => v.ToString("N0", It) + " RPM");
    private readonly LineChart _power = SensorChart(v => v.ToString("0", It) + " W");
    private readonly LineChart _battery = SensorChart(v => v.ToString("0", It) + "%");
    private bool _laptop;

    /// <summary>Spiegazione del "Consumo stimato", ripetuta dove compare.</summary>
    public static string PowerNote =>
        L.T("system.processor-and-graphics-card-only-power");

    public SystemView()
    {
        InitializeComponent();
        CpuCard.Setup("CPU", "M8 8h8v8H8z M10 3v3 M14 3v3 M10 18v3 M14 18v3 M3 10h3 M3 14h3 M18 10h3 M18 14h3", Metric.Cpu, "CPU", lookKey: "system.cpu");
        MemoryCard.Setup(L.T("system.memory"), "M4 8h16v8H4z M8 16v3 M12 16v3 M16 16v3 M8 11v2 M12 11v2 M16 11v2", Metric.Memory, L.T("system.memory"), lookKey: "system.memory");
        DiskCard.Setup(L.T("system.disk"), "M5 5h14v14H5z M5 14h14 M15.5 16.5h0.01", Metric.Disk, L.T("system.disk"), lookKey: "system.disk");
        NetCard.Setup(L.T("system.network"), "M8 4v15 M8 19l-3 -3 M8 19l3 -3 M16 20V5 M16 5l-3 3 M16 5l3 3", Metric.Download, "Download", Metric.Upload, "Upload", lookKey: "system.net");

        CpuCard.Chart.Percent = MemoryCard.Chart.Percent = DiskCard.Chart.Percent = true;
        CpuCard.RingCaption = L.T("system.in-use");
        MemoryCard.RingCaption = L.T("system.used");
        DiskCard.RingCaption = L.T("system.activity");
        NetCard.RingCaption = "download";
        NetCard.Chart.Format = v => ByteFormat.Format((long)v) + "/s";
        NetCard.Chart.PrimaryPrefix = "↓ ";
        NetCard.Chart.SecondaryPrefix = "↑ ";
        NetCard.RingValue = -1;
        CpuCard.Detail = L.T("system.all-processors");
        DiskCard.Detail = L.T("system.active-time-busiest-disk");
        NetCard.Detail = L.T("system.all-network-adapters");
        _temps.LookKey = "system.temps";
        _fans.LookKey = "system.fans";
        _power.LookKey = "system.power";
        TempsCard.Setup(L.T("system.temperatures"), "M10 14V5a2 2 0 0 1 4 0v9 M12 21a4 4 0 1 0 0-8 4 4 0 0 0 0 8z M12 9v8", _temps, () => ThemeManager.Series[0]);
        FansCard.Setup(L.T("system.fans"), "M12 12m-2 0a2 2 0 1 0 4 0a2 2 0 1 0 -4 0 M12 10c0-4 1-7 4-7 M14 12c4 0 7 1 7 4 M12 14c0 4-1 7-4 7 M10 12c-4 0-7-1-7-4", _fans, () => ThemeManager.Series[1 % ThemeManager.Series.Length]);
        FansCard.RingValue = -1;
        FansCard.RingCaption = L.T("system.fastest");
        PowerCard.Setup(L.T("system.estimated-power"), "M13 2L4 14h7l-1 8 9-12h-7z", _power, () => ThemeManager.Series[2 % ThemeManager.Series.Length]);
        PowerCard.RingValue = -1;
        PowerCard.RingCaption = L.T("system.estimate");
        PowerCard.Note = PowerNote;
        _battery.LookKey = "system.battery";
        BatteryCard.Setup(L.T("system.battery"), "M3 8h15a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H3a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z M21 11v2 M5 11v2 M8 11v2", _battery, () => UiParts.GoodColor);
        BatteryCard.RingCaption = L.T("system.charge");
        BatteryCard.Note = BatteryNote;

        _system.Updated += () => { if (IsVisible) Refresh(); };
        GpuCard.Setup("GPU", "", Metric.Gpu, "GPU", lookKey: "system.gpu");
        CpuCard.PinIds = ["sys.cpu"];
        MemoryCard.PinIds = ["sys.memory"];
        DiskCard.PinIds = ["sys.disk"];
        NetCard.PinIds = ["sys.down", "sys.up"];
        PowerCard.PinIds = ["sys.power"];
        GpuCard.Chart.Percent = true;
        GpuCard.RingCaption = L.T("system.in-use");
        GpuCard.Detail = L.T("system.reading-graphics-cards");
        GpuPanel.Shared.Updated += () => { if (IsVisible) RefreshGpu(); };
        ComponentNames.Changed += ShowModels;
        ThemeManager.Changed += () => { if (IsVisible) RefreshSensors(); };
        IsVisibleChanged += async (_, _) =>
        {
            _sensors?.Watch(this, IsVisible);
            if (!IsVisible) return;
            ComponentNames.Ensure();
            ShowModels();
            Refresh();
            RefreshGpu();
            if (_sensors is not null) await _sensors.PollAsync();
        };
        BuildRangeBar();
    }

    /// <summary>Collega le preferenze (intervallo scelto) e il salvataggio delle dimensioni delle schede.</summary>
    public void Attach(UiSettings settings, SensorMonitor? sensors)
    {
        _settings = settings;
        _sensors = sensors;
        if (sensors is not null) sensors.Updated += () => { if (IsVisible) RefreshSensors(); };
        if (Ranges.Contains(settings.SystemRangeSeconds)) _range = settings.SystemRangeSeconds;
        BuildRangeBar();
        // Riquadri della pagina: all'inizio su due colonne, poi come li si sistema in «Personalizza».
        var cards = new List<(string Key, string Title, FrameworkElement Card)>
        {
            ("cpu", "CPU", CpuCard), ("memory", L.T("system.memory"), MemoryCard), ("disk", L.T("system.disk"), DiskCard), ("gpu", "GPU", GpuCard), ("net", L.T("system.network"), NetCard),
            ("temps", L.T("system.temperatures"), TempsCard), ("fans", L.T("system.fans"), FansCard), ("power", L.T("system.estimated-power"), PowerCard),
        };
        // Riquadro Batteria solo quando InteX vede un portatile (1.1.3; Impostazioni › Generale › Tipo di PC).
        _laptop = PowerState.Form(settings).IsLaptop;
        if (_laptop)
        {
            cards.Add(("battery", L.T("system.battery"), BatteryCard));
            BatteryWatch.Updated += () => { if (IsVisible) RefreshBattery(); };
            BatteryWatch.Start();
        }
        else BoardHost.Children.Remove(BatteryCard);
        _cards = new CardBoard(settings, "NavSystem", BoardHost, 2, cards.ToArray());
        Refresh();
    }

    private void BuildRangeBar()
    {
        RangeBar.Children.Clear();
        foreach (var seconds in Ranges)
        {
            var button = new RadioButton
            {
                Content = MetricChart.Span(seconds),
                GroupName = "systemRange",
                IsChecked = seconds == _range,
                Style = (Style)FindResource("Segment"),
                ToolTip = seconds == 60 ? L.T("system.live-last-60-seconds") : L.T("system.last", MetricChart.Span(seconds)),
            };
            button.Checked += (_, _) =>
            {
                _range = seconds;
                if (_settings is not null)
                {
                    _settings.SystemRangeSeconds = seconds;
                    _settings.Save();
                }
                Refresh();
            };
            RangeBar.Children.Add(button);
        }
    }

    private void Refresh()
    {
        if (_system.Failure is { } failure)
        {
            Subtitle.Text = L.T("system.system-counters-not-available", failure);
            return;
        }
        if (_system.Last is not { } s) return;

        var span = MetricChart.Span(_range);
        Subtitle.Text = _system.SecondsCollected >= _range
            ? StepNote(_range).TrimStart(' ', '·')
            : L.T("system.available-so-far", MetricChart.Span(Math.Max(1, _system.SecondsCollected)));

        // CPU
        Plot(CpuCard, _system.Cpu);
        CpuCard.RingValue = s.CpuPercent;
        CpuCard.SetPrimary(s.CpuPercent.ToString("0", It), "%");
        var cpu = _system.Cpu.Stats(_range);
        CpuCard.SetStats((L.T("system.lowest"), Percent(cpu?.Min)), (L.T("common.average"), Percent(cpu?.Average)), (L.T("system.peak"), Percent(cpu?.Max)));

        // Memoria
        const double gb = 1024.0 * 1024 * 1024;
        Plot(MemoryCard, _system.Memory);
        MemoryCard.RingValue = _system.Memory.Last;
        MemoryCard.SetPrimary(_system.Memory.Last.ToString("0", It), "%");
        MemoryCard.Detail = L.T("system.gb-in-use", (s.MemoryUsedBytes / gb).ToString("0.0", It), (s.MemoryTotalBytes / gb).ToString("0.0", It));
        var free = s.MemoryTotalBytes > s.MemoryUsedBytes ? s.MemoryTotalBytes - s.MemoryUsedBytes : 0;
        MemoryCard.SetStats(
            (L.T("system.in-use-2"), (s.MemoryUsedBytes / gb).ToString("0.0", It) + " GB"),
            (L.T("system.available"), (free / gb).ToString("0.0", It) + " GB"),
            (L.T("system.peak"), Percent(_system.Memory.Stats(_range)?.Max)));

        // Disco
        Plot(DiskCard, _system.Disk);
        DiskCard.RingValue = s.DiskActivePercent;
        DiskCard.SetPrimary(s.DiskActivePercent.ToString("0", It), "%");
        DiskCard.SetStats(
            (L.T("system.read"), Rate(s.DiskReadBytesPerSec)),
            (L.T("system.write"), Rate(s.DiskWriteBytesPerSec)),
            (L.T("system.peak"), Percent(_system.Disk.Stats(_range)?.Max)));

        DiskCard.Model = ComponentNames.Disk(s.BusiestDisk);
        ComponentNames.Ensure(); // le schede di rete si rileggono al massimo una volta al minuto

        // Rete: download come area, upload come linea.
        var down = _system.NetReceived.Range(_range);
        var chart = NetCard.Chart;
        chart.SecondaryValues = _system.NetSent.Range(_range).Values;
        chart.Show(down, _range);
        var (dn, du) = Split(s.NetReceivedBytesPerSec);
        var (un, uu) = Split(s.NetSentBytesPerSec);
        NetCard.SetPrimary(dn, du);
        NetCard.SetSecondary(un, uu);
        // Anello di Rete: il download di adesso rispetto al picco del periodo.
        var downPeak = Math.Max(1, down.Values.DefaultIfEmpty(0).Max());
        NetCard.RingValue = Math.Clamp(100.0 * s.NetReceivedBytesPerSec / downPeak, 0, 100);
        var received = _system.NetReceived.Stats(_range);
        NetCard.SetStats(
            (L.T("system.download-peak"), Rate(received?.Max)),
            (L.T("system.upload-peak"), Rate(_system.NetSent.Stats(_range)?.Max)),
            (L.T("system.average-download"), Rate(received?.Average)));

        RefreshSensors();
    }

    private static LineChart SensorChart(Func<double, string> format) => new()
    {
        ByteScale = false,
        Format = format,
        EmptyText = L.T("system.no-data-in-this-period"),
    };

    /// <summary>Temperature (la più alta di ogni componente, con le soglie) e ventole (le sei più veloci).</summary>
    private void RefreshSensors()
    {
        if (_settings is null) return;
        var span = L.T("common.ago", MetricChart.Span(_range));
        _temps.TimeSpanLabel = _fans.TimeSpanLabel = _power.TimeSpanLabel = span;
        _temps.RangeSeconds = _fans.RangeSeconds = _power.RangeSeconds = _range;
        _temps.StepSeconds = _fans.StepSeconds = _power.StepSeconds = SampleSteps.For(_range);
        RefreshPower();
        RefreshBattery();
        if (_sensors?.Latest is not { } latest)
        {
            var waiting = _sensors is null ? L.T("system.sensors-not-available") : _sensors.Error ?? L.T("system.reading-sensors");
            TempsCard.Detail = FansCard.Detail = waiting;
            TempsCard.SetPrimary("—", DisplayUnits.TempUnit);
            FansCard.SetPrimary("—", "RPM");
            TempsCard.SetStats((L.T("common.average"), "—"), (L.T("system.peak"), "—"), (L.T("system.threshold"), "—"));
            FansCard.SetStats((L.T("system.spinning"), "—"), (L.T("common.average"), "—"), (L.T("system.peak"), "—"));
            TempsCard.RingValue = -1;
            return;
        }
        var colors = ThemeManager.Series;
        var keyed = SensorGroups.UniqueKeys(latest.Sensors).Where(k => SensorGroups.Plausible(k.Sensor)).ToList();

        // ---- Temperature: per ogni componente la più alta fra le letture che lo rappresentano, punto per punto ----
        var main = SensorGroups.Main(keyed, k => k.Sensor).Where(k => k.Sensor.Kind == SensorGroups.Temperature).ToList();
        var temps = new List<ChartSeries>();
        var hottestPerPoint = new List<double[]>();
        var capacity = 2;
        var index = 0;
        foreach (var component in SensorGroups.Order)
        {
            var ranges = main.Where(k => SensorGroups.ComponentOf(k.Sensor) == component)
                .Select(k => _sensors.History(k.Key)?.Range(_range)).OfType<RangeSeries>().ToList();
            if (ranges.Count == 0) continue;
            capacity = Math.Max(capacity, ranges.Max(r => r.Capacity));
            var color = colors[index++ % colors.Length];
            var values = SeriesMath.MaxAligned(ranges.Select(r => r.Values));
            hottestPerPoint.Add(values);
            temps.Add(ranges.All(r => r.HasBand)
                ? new ChartSeries(SensorGroups.Label(component), values, color, Min: SeriesMath.MaxAligned(ranges.Select(r => r.Min!)), Max: SeriesMath.MaxAligned(ranges.Select(r => r.Max!)))
                : new ChartSeries(SensorGroups.Label(component), values, color));
            if (Rule(component, SensorGroups.Temperature) is { } rule)
                temps.Add(new ChartSeries(L.T("system.threshold-2", DisplayUnits.Temp(rule.Value)), SeriesMath.Constant(rule.Value, capacity), color, Dashed: true));
        }
        _temps.Capacity = capacity;
        _temps.Series = temps;
        _temps.InvalidateVisual();

        var hot = main.Select(k => k.Sensor).MaxBy(x => x.Value);
        var tempStats = StatsOf(SeriesMath.MaxAligned(hottestPerPoint));
        if (hot?.Value is { } hotValue)
        {
            var component = SensorGroups.ComponentOf(hot);
            var name = SensorGroups.Label(component);
            TempsCard.Detail = L.T("system.each-components-highest-hottest-now", name);
            TempsCard.SetPrimary(DisplayUnits.TempValue(hotValue).ToString("0", It), DisplayUnits.TempUnit);
            TempsCard.RingCaption = name;
            var limit = Rule(component, SensorGroups.Temperature)?.Value;
            TempsCard.RingValue = Math.Clamp(100.0 * hotValue / (limit is > 0 ? limit.Value : 100), 0, 100);
            TempsCard.SetStats(
                (L.T("common.average"), Degrees(tempStats?.Average)),
                (L.T("system.peak"), Degrees(tempStats?.Max)),
                (L.T("system.threshold-3", name), Degrees(limit)));
        }
        else
        {
            TempsCard.Detail = latest.DriverInstalled ? L.T("system.no-temperatures-read") : L.T("system.pawnio-driver-not-installed-gpu-and");
            TempsCard.SetPrimary("—", DisplayUnits.TempUnit);
            TempsCard.RingValue = -1;
            TempsCard.SetStats((L.T("common.average"), "—"), (L.T("system.peak"), "—"), (L.T("system.threshold"), "—"));
        }

        // ---- Ventole: una linea per ventola (al massimo sei, le più veloci) ----
        var fanSensors = keyed.Where(k => k.Sensor.Kind == SensorGroups.Fan && k.Sensor.Value > 0)
            .OrderByDescending(k => k.Sensor.Value).Take(MaxFans).ToList();
        var fans = new List<ChartSeries>();
        var fanCapacity = 2;
        foreach (var (sensor, key) in fanSensors)
        {
            if (_sensors.History(key)?.Range(_range) is not { } range) continue;
            fanCapacity = Math.Max(fanCapacity, range.Capacity);
            var name = fanSensors.Count(f => f.Sensor.Name == sensor.Name) > 1 ? $"{sensor.Name} ({sensor.Hardware})" : sensor.Name;
            if (fans.Any(f => f.Name == name)) name = $"{name} #{fans.Count + 1}";
            fans.Add(ChartSeries.From(name, range, colors[fans.Count % colors.Length]));
        }
        var fanStats = StatsOf(fans.SelectMany(f => f.Values));
        if (fans.Count > 0 && _settings.SensorThresholds.FirstOrDefault(r => r.Enabled && r.Value > 0 && r.Kind == SensorGroups.Fan) is { } fanRule)
            fans.Add(new ChartSeries(L.T("system.threshold-rpm", fanRule.Value.ToString("N0", It)), SeriesMath.Constant(fanRule.Value, fanCapacity), colors[^1], Dashed: true));
        _fans.Capacity = fanCapacity;
        _fans.Series = fans;
        _fans.InvalidateVisual();

        var all = latest.Sensors.Count(x => x.Kind == SensorGroups.Fan);
        var moving = latest.Sensors.Count(x => x.Kind == SensorGroups.Fan && x.Value > 0);
        FansCard.Detail = all == 0
            ? (latest.DriverInstalled ? L.T("system.no-fans-detected") : L.T("system.needs-pawnio-driver"))
            : all > MaxFans ? L.T("system.chart-shows-fastest", MaxFans) : L.T("system.one-line-per-fan");
        FansCard.SetPrimary(fanSensors.Count > 0 ? (fanSensors[0].Sensor.Value ?? 0).ToString("N0", It) : "—", "RPM");
        FansCard.RingValue = fanSensors.Count > 0 && fanStats?.Max is > 0
            ? Math.Clamp(100.0 * (fanSensors[0].Sensor.Value ?? 0) / fanStats.Value.Max, 0, 100) : -1;
        FansCard.SetStats(
            (L.T("system.spinning"), all == 0 ? "—" : L.T("system.text", moving, all)),
            (L.T("common.average"), Rpm(fanStats?.Average)),
            (L.T("system.peak"), Rpm(fanStats?.Max)));
    }

    /// <summary>"Consumo stimato": un solo valore in watt, senza il dettaglio per componente.</summary>
    public static string BatteryNote =>
        L.T("system.health-capacity-full-charge-compared-with");

    private void RefreshBattery()
    {
        if (!_laptop) return;
        if (BatteryWatch.Latest is not { } b)
        {
            BatteryCard.Detail = L.T("system.battery-not-read-by-windows");
            BatteryCard.SetPrimary("—", "%");
            BatteryCard.RingValue = -1;
            BatteryCard.SetStats((L.T("system.status"), "—"), (L.T("system.left"), "—"), (L.T("system.health"), "—"));
            _battery.Series = [];
            _battery.InvalidateVisual();
            return;
        }
        var report = BatteryWatch.Report;
        var range = BatteryWatch.Charge.Range(_range);
        _battery.Capacity = range.Capacity;
        _battery.Series = [ChartSeries.From(L.T("system.charge-2"), range, UiParts.GoodColor)];
        _battery.TimeSpanLabel = MetricChart.Span(_range);
        _battery.RangeSeconds = _range;
        _battery.StepSeconds = SampleSteps.For(_range);
        _battery.InvalidateVisual();
        BatteryCard.SetPrimary(b.Percent.ToString(It), "%");
        BatteryCard.RingValue = b.Percent;
        var watts = report?.RateMilliwatts is { } rate && Math.Abs(rate) > 500 ? (Math.Abs(rate) / 1000.0).ToString("0", It) + " W" : null;
        var state = b.Charging ? b.Percent >= 100 ? L.T("system.fully-charged") : L.T("system.charging") : L.T("system.on-battery");
        BatteryCard.Detail = IntExt.Core.Hardware.DeviceForm.HealthText(report?.FullChargeMilliwattHours, report?.DesignMilliwattHours, report?.Cycles);
        BatteryCard.SetStats(
            (L.T("system.status"), watts is null ? state : $"{state} · {watts}"),
            (L.T("system.left"), b.Charging ? "—" : b.Left is { } left ? IntExt.Core.Hardware.DeviceForm.LeftText(left) : L.T("system.working-it-out")),
            (L.T("system.health"), IntExt.Core.Hardware.DeviceForm.HealthPercent(report?.FullChargeMilliwattHours, report?.DesignMilliwattHours) is { } h ? h.ToString("0", It) + "%" : L.T("system.not-read")));
    }

    private void RefreshPower()
    {
        if (_sensors is null || !_sensors.HasPower)
        {
            PowerCard.Detail = _sensors?.Latest is null ? L.T("system.reading-sensors") : L.T("system.no-readable-power-sensors-on-this");
            PowerCard.SetPrimary("—", "W");
            PowerCard.SetStats((L.T("common.average"), "—"), (L.T("system.peak"), "—"), (L.T("system.energy"), "—"));
            _power.Series = [];
            _power.InvalidateVisual();
            return;
        }
        var range = _sensors.Power.Range(_range);
        _power.Capacity = range.Capacity;
        _power.Series = [ChartSeries.From(L.T("system.estimated-power"), range, ThemeManager.Series[2 % ThemeManager.Series.Length])];
        _power.InvalidateVisual();
        var now = _sensors.Latest?.PowerWatts;
        PowerCard.Detail = ComponentNames.Gpus.Count > 0
            ? L.T("system.processor-and-graphics-card-low-estimate", string.Join(", ", ComponentNames.Gpus))
            : L.T("system.processor-and-graphics-card-low-estimate-2");
        PowerCard.SetPrimary(now is { } w ? w.ToString("0", It) : "—", "W");
        var stats = _sensors.Power.Stats(_range);
        PowerCard.RingValue = now is { } pw && stats is { Max: > 0 } ps ? Math.Clamp(100.0 * pw / ps.Max, 0, 100) : -1;
        // Energia del periodo: media × durata (solo per il tempo effettivamente raccolto).
        var hours = Math.Min(_range, _sensors.SecondsCollected) / 3600.0;
        PowerCard.SetStats(
            (L.T("common.average"), stats is { } a ? a.Average.ToString("0", It) + " W" : "—"),
            (L.T("system.peak"), stats is { } m ? m.Max.ToString("0", It) + " W" : "—"),
            (L.T("system.energy"), stats is { } e ? Energy(e.Average * hours) : "—"));
    }

    /// <summary>Wattora in testo: "35 Wh" oppure "1,25 kWh".</summary>
    public static string Energy(double wattHours) =>
        wattHours >= 1000 ? (wattHours / 1000).ToString("0.00", It) + " kWh" : wattHours.ToString(wattHours < 10 ? "0.0" : "0", It) + " Wh";

    private SensorThresholdRule? Rule(string component, string kind) =>
        _settings?.SensorThresholds.FirstOrDefault(r => r.Enabled && !r.Below && r.Value > 0 && r.Kind == kind && r.Component == component);

    /// <summary>Media e massimo dei punti validi (i buchi della serie valgono -∞ o NaN e non contano).</summary>
    private static RangeStats? StatsOf(IEnumerable<double> values)
    {
        var valid = values.Where(double.IsFinite).ToList();
        return valid.Count == 0 ? null : new RangeStats(valid.Min(), valid.Average(), valid.Max());
    }

    private static string Degrees(double? v) => DisplayUnits.Temp(v);

    private static string Rpm(double? v) => v is { } x ? x.ToString("N0", It) + " RPM" : "—";

    private void Plot(MetricCard card, MetricHistory history)
    {
        card.Chart.Show(history.Range(_range), _range);
    }

    private string _gpuSignature = "";

    /// <summary>
    /// GPU come in Gestione attività: la scheda più potente (la prima: dedicate prima delle integrate) come area, la seconda come
    /// linea; l'anello e il numero grande sono della prima. L'NPU è nella pagina Componenti · Processore.
    /// </summary>
    private void RefreshGpu()
    {
        var panel = GpuPanel.Shared;
        var gpus = panel.Gpus.ToList();
        if (gpus.Count == 0)
        {
            GpuCard.Detail = panel.Failure is { } f ? L.T("system.not-available", f) : panel.Last is null ? L.T("system.reading-graphics-cards") : L.T("system.no-graphics-card-detected");
            GpuCard.SetPrimary("—", "%");
            GpuCard.RingValue = -1;
            GpuCard.SetStats((L.T("system.dedicated-memory"), "—"), (L.T("system.shared"), "—"), (L.T("system.peak"), "—"));
            return;
        }
        var main = gpus[0];
        var second = gpus.Count > 1 ? gpus[1] : null;
        var signature = main.Luid + "|" + second?.Luid;
        if (signature != _gpuSignature)
        {
            _gpuSignature = signature;
            if (second is null) GpuCard.Setup("GPU", "", Metric.Gpu, ShortGpu(main.Name), lookKey: "system.gpu");
            else GpuCard.Setup("GPU", "", Metric.Gpu, ShortGpu(main.Name), Metric.Memory, ShortGpu(second.Name), lookKey: "system.gpu");
            GpuCard.Chart.Format = v => $"{v:0}%";
        }
        GpuCard.Model = second is null ? main.Name : $"{main.Name} + {second.Name}";
        if (panel.HistoryOf(main.Luid) is not { } history) return;
        GpuCard.Chart.SecondaryValues = second is not null && panel.HistoryOf(second.Luid) is { } h2 ? h2.Utilization.Range(_range).Values : [];
        GpuCard.Chart.Show(history.Utilization.Range(_range), _range);
        GpuCard.RingValue = main.Utilization;
        GpuCard.SetPrimary(main.Utilization.ToString("0", It), "%");
        if (second is not null) GpuCard.SetSecondary(second.Utilization.ToString("0", It), "%");
        var busiest = main.Engines.Count == 0 ? null : main.Engines.MaxBy(e => e.Value).Key;
        GpuCard.Detail = busiest is null || main.Utilization < 1 ? L.T("system.busiest-card-busiest-engine")
            : L.T("system.busiest-engine", GpuCounters.EngineName(busiest));
        GpuCard.SetStats(
            (L.T("system.dedicated-memory"), Memory(main.DedicatedUsed, main.DedicatedTotal)),
            (L.T("system.shared"), Memory(main.SharedUsed, main.SharedTotal)),
            (L.T("system.peak"), Percent(history.Utilization.Stats(_range)?.Max)));
    }

    /// <summary>"3,1 di 8,0 GB".</summary>
    public static string Memory(long used, long total)
    {
        const double gb = 1024.0 * 1024 * 1024;
        return total > 0 ? L.T("system.gb", (used / gb).ToString("0.0", It), (total / gb).ToString("0.0", It)) : $"{(used / gb).ToString("0.0", It)} GB";
    }

    /// <summary>"NVIDIA GeForce RTX 3060 Ti" → "RTX 3060 Ti", "Intel(R) UHD Graphics 770" → "Intel UHD Graphics 770" (per la legenda).</summary>
    public static string ShortGpu(string name) => IntExt.Core.Hardware.HardwareNames.ShortGpu(name);

    /// <summary>Modelli accanto ai nomi: "CPU · Intel Core Ultra 7 265K", memoria, scheda di rete (il disco segue il più attivo).</summary>
    private void ShowModels()
    {
        CpuCard.Model = ComponentNames.Cpu;
        MemoryCard.Model = ComponentNames.Memory;
        NetCard.Model = ComponentNames.Network();
        DiskCard.Model = ComponentNames.Disk(_system.Last?.BusiestDisk);
    }

    /// <summary>" · un punto ogni 15 s (media, con minimo e picco)" sugli intervalli lunghi.</summary>
    public static string StepNote(int rangeSeconds)
    {
        var step = SampleSteps.For(rangeSeconds);
        return step > 1 ? L.T("system.one-point-every-average-light-band", SampleSteps.Label(step)) : "";
    }

    private static string Percent(double? v) => v is { } x ? x.ToString("0", It) + "%" : "—";

    private static string Rate(double? bytesPerSecond) => bytesPerSecond is { } x ? ByteFormat.Format((long)x) + "/s" : "—";

    /// <summary>"3,4 MB" diventa ("3,4", "MB/s"), per scrivere il numero grande e l'unità piccola.</summary>
    private static (string Number, string Unit) Split(double bytesPerSecond)
    {
        var parts = ByteFormat.Format((long)bytesPerSecond).Split(' ');
        return parts.Length == 2 ? (parts[0], parts[1] + "/s") : (parts[0], "");
    }
}
