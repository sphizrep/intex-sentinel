using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Sensors;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Componenti · Processore: uso nel tempo, ogni processore logico, frequenza, temperature, NPU (acceleratore di IA)
/// e i dati del processore. I riquadri si sistemano in «Personalizza», come in Risorse.
/// </summary>
public sealed class CpuView : UserControl
{
    private static CultureInfo It => L.Culture;
    private readonly UiSettings _settings;
    private readonly SensorMonitor? _sensors;
    private readonly MetricCard _usage = new(), _npu = new();
    private readonly MiniChartGrid _cores = new() { MinCellWidth = 110, FaintAxes = true };
    private readonly TextBlock _coresCaption = Caption("");
    private readonly LineChart _frequency = new() { ByteScale = false, Compact = true, LookKey = "components.cpufreq", FaintAxes = true, EmptyText = L.T("cpu.frequency-not-available") };
    private readonly TextBlock _frequencyCaption = Caption("");
    private readonly LineChart _temps = new() { ByteScale = false, LookKey = "components.cputemp", EmptyText = L.T("cpu.no-processor-temperatures") };
    private readonly TextBlock _tempsCaption = Caption("");
    private readonly Grid _info = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Dictionary<string, TextBlock> _infoValues = new();
    private readonly List<(TextBlock Name, TextBlock Value)> _infoRows = new();
    private int _infoColumns;

    /// <summary>Larghezza da cui «Dati del processore» si dispone su due colonne: sotto, i valori resterebbero tagliati.</summary>
    private const double InfoTwoColumnsFrom = 520;
    private int _range;
    private CardBoard? _board;
    private bool _npuSeen;

    public CpuView(UiSettings settings, SensorMonitor? sensors)
    {
        _settings = settings;
        _sensors = sensors;
        _range = RangeSelector.Valid(settings.ComponentsRangeSeconds);

        _usage.Setup(L.T("cpu.processor"), "", Metric.Cpu, "CPU", lookKey: "components.cpu");
        _usage.Chart.Percent = true;
        _usage.Chart.FaintAxes = true;
        _usage.RingCaption = L.T("cpu.in-use");
        _npu.Setup("NPU", "", Metric.Download, "NPU", lookKey: "components.npu");
        _npu.Chart.Percent = true;
        _npu.Chart.FaintAxes = true;
        _npu.RingCaption = L.T("cpu.in-use");
        _npu.Note = L.T("cpu.npu-processors-artificial-intelligence-accelerator");
        _frequency.Format = v => (v / 1000).ToString("0.00", It) + " GHz";
        _temps.Format = v => DisplayUnits.Temp(v);

        var coresCard = Card(Stack(_cores, Header(L.T("cpu.logical-processors"), _coresCaption)));
        Note(coresCard, L.T("cpu.last-60-seconds"));
        var frequencyCard = Card(Stack(_frequency, Header(L.T("cpu.frequency"), _frequencyCaption)));
        Note(frequencyCard, L.T("cpu.goes-up-with-turbo-down-at"));
        var tempsCard = Card(Stack(_temps, Header(L.T("cpu.temperatures"), _tempsCaption)));
        // Etichetta e valore, due volte: la seconda coppia serve solo quando il riquadro è largo (LayoutInfo).
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _info.ColumnDefinitions.Add(new ColumnDefinition());
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        foreach (var label in new[] { L.T("cpu.model"), L.T("cpu.physical-cores"), L.T("cpu.logical-processors"), L.T("cpu.base-frequency"), L.T("cpu.current-frequency"), L.T("cpu.memory"), L.T("cpu.processes"), L.T("cpu.threads"), L.T("cpu.handles"), L.T("cpu.up-time") })
            AddInfo(label);
        LayoutInfo(0);
        _info.SizeChanged += (_, e) => { if (e.WidthChanged) LayoutInfo(e.NewSize.Width); };
        // Tutte le righe a vista: il riquadro chiede alla pagina l'altezza che gli serve, e se non ci sta scorre la pagina.
        var infoCard = Card(Stack(new FullHeightScroll(_info), Header(L.T("cpu.processor-details"))));

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var ranges = Inset(rangeBar);
        ranges.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(ranges);
        var host = new Grid();
        Content = Stack(host, bar);

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("usage", L.T("cpu.processor"), _usage),
            ("cores", L.T("cpu.logical-processors"), coresCard),
            ("npu", "NPU", _npu),
            ("temps", L.T("cpu.temperatures"), tempsCard),
            ("frequency", L.T("cpu.frequency"), frequencyCard),
            ("info", L.T("cpu.processor-details"), infoCard),
        };
        Loaded += (_, _) =>
        {
            if (_board is not null) return;
            RangeSelector.Build(rangeBar, "componentsCpuRange", _range, seconds =>
            {
                _range = seconds;
                _settings.ComponentsRangeSeconds = seconds;
                _settings.Save();
                Refresh();
            });
            _board = new CardBoard(settings, "NavCpu", host, 2, cards);
            _board.SetPresent("npu", _npuSeen);
        };

        SystemPanel.Shared.Updated += () => { if (IsVisible) Refresh(); };
        CpuDetailPanel.Shared.Updated += () => { if (IsVisible) RefreshDetail(); };
        GpuPanel.Shared.Updated += () => { if (IsVisible) RefreshNpu(); };
        if (sensors is not null) sensors.Updated += () => { if (IsVisible) RefreshTemps(); };
        ComponentNames.Changed += () => { if (IsVisible) Refresh(); };
        UiScope.OnEnd(() => CpuDetailPanel.Shared.Watch(false)); // dashboard chiusa: niente letture al secondo
        IsVisibleChanged += async (_, _) =>
        {
            CpuDetailPanel.Shared.Watch(IsVisible);
            _sensors?.Watch(this, IsVisible);
            if (!IsVisible) return;
            ComponentNames.Ensure();
            Refresh();
            RefreshDetail();
            RefreshNpu();
            RefreshTemps();
            if (_sensors is not null) await _sensors.PollAsync();
        };
    }

    private void AddInfo(string label)
    {
        var name = Caption(label);
        name.Margin = new Thickness(0, 3, 18, 3);
        var value = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis, Text = "—" };
        _info.Children.Add(name);
        _info.Children.Add(value);
        _infoValues[label] = value;
        _infoRows.Add((name, value));
    }

    /// <summary>
    /// Dispone i dati del processore: in un riquadro largo su due colonne, così le dieci righe diventano sei e stanno
    /// nell'altezza degli altri riquadri; in uno stretto su una sola. La prima riga (il modello, spesso lungo) prende
    /// sempre tutta la larghezza.
    /// </summary>
    private void LayoutInfo(double width)
    {
        var columns = width >= InfoTwoColumnsFrom ? 2 : 1;
        if (columns == _infoColumns) return;
        _infoColumns = columns;
        var rest = _infoRows.Count - 1;
        var perColumn = columns == 2 ? (rest + 1) / 2 : rest;
        _info.RowDefinitions.Clear();
        for (var i = 0; i <= perColumn; i++) _info.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _info.ColumnDefinitions[2].Width = new GridLength(columns == 2 ? 28 : 0);
        _info.ColumnDefinitions[4].Width = columns == 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        for (var i = 0; i < _infoRows.Count; i++)
        {
            var (name, value) = _infoRows[i];
            var second = i > perColumn;
            var row = second ? i - perColumn : i;
            Grid.SetRow(name, row);
            Grid.SetRow(value, row);
            Grid.SetColumn(name, second ? 3 : 0);
            Grid.SetColumn(value, second ? 4 : 1);
            Grid.SetColumnSpan(value, i == 0 ? 4 : 1);
        }
    }

    private void Info(string label, string? value)
    {
        if (_infoValues.TryGetValue(label, out var t)) t.Text = string.IsNullOrEmpty(value) ? "—" : value;
    }

    private string Step => SystemView.StepNote(_range);

    /// <summary>Uso del processore nel tempo: lo stesso storico di Risorse.</summary>
    private void Refresh()
    {
        var system = SystemPanel.Shared;
        _usage.Model = ComponentNames.Cpu;
        Info(L.T("cpu.model"), ComponentNames.Cpu);
        Info(L.T("cpu.memory"), ComponentNames.Memory);
        Info(L.T("cpu.logical-processors"), Environment.ProcessorCount.ToString(It));
        Info(L.T("cpu.up-time"), Uptime(TimeSpan.FromMilliseconds(Environment.TickCount64)));
        if (system.Last is not { } s) return;
        _usage.Chart.Show(system.Cpu.Range(_range), _range);
        _usage.RingValue = s.CpuPercent;
        _usage.SetPrimary(s.CpuPercent.ToString("0", It), "%");
        var stats = system.Cpu.Stats(_range);
        _usage.Detail = L.T("cpu.last", MetricChart.Span(_range), Step);
        var detail = CpuDetailPanel.Shared.Last;
        _usage.SetStats((L.T("common.average"), Percent(stats?.Average)), (L.T("cpu.peak"), Percent(stats?.Max)),
            (L.T("cpu.frequency"), detail is { FrequencyMhz: > 0 } d ? Ghz(d.FrequencyMhz) : "—"),
            (L.T("cpu.processes"), detail is null ? "—" : detail.Processes.ToString("N0", It)));
        RefreshFrequency();
    }

    private void RefreshDetail()
    {
        var panel = CpuDetailPanel.Shared;
        if (panel.Failure is { } failure)
        {
            _coresCaption.Text = L.T("cpu.not-available", failure);
            return;
        }
        if (panel.Last is not { } d) return;
        var items = panel.Logical.Select((h, i) =>
        {
            var values = h.ToArray();
            return new MiniChartItem($"CPU {i}", values, CpuDetailPanel.CoreSeconds, values.Length == 0 ? "" : values[^1].ToString("0", It) + "%");
        }).ToList();
        _cores.Color = ThemeManager.ColorOf(Metric.Cpu);
        _cores.RangeSeconds = _range;
        _cores.Show(items);
        var cores = panel.PhysicalCores;
        _coresCaption.Text = L.T("cpu.last-60-s", cores is { } c ? $"{L.N("cpu.physical-core", c)} · " : "", L.N("cpu.logical-processor", d.Logical.Count));
        Info(L.T("cpu.physical-cores"), cores?.ToString(It));
        Info(L.T("cpu.base-frequency"), d.BaseFrequencyMhz > 0 ? Ghz(d.BaseFrequencyMhz) : null);
        Info(L.T("cpu.current-frequency"), d.FrequencyMhz > 0 ? Ghz(d.FrequencyMhz) : null);
        Info(L.T("cpu.processes"), d.Processes.ToString("N0", It));
        Info(L.T("cpu.threads"), d.Threads.ToString("N0", It));
        Info(L.T("cpu.handles"), d.Handles.ToString("N0", It));
        RefreshFrequency();
    }

    private void RefreshFrequency()
    {
        var history = CpuDetailPanel.Shared.Frequency;
        var range = history.Range(_range);
        _frequency.Capacity = range.Capacity;
        _frequency.RangeSeconds = _range;
        _frequency.StepSeconds = range.StepSeconds;
        _frequency.TimeSpanLabel = L.T("common.ago", MetricChart.Span(_range));
        _frequency.Series = [ChartSeries.From(L.T("cpu.frequency"), range, ThemeManager.ColorOf(Metric.Cpu))];
        _frequency.InvalidateVisual();
        var stats = history.Stats(_range);
        _frequencyCaption.Text = stats is { } s
            ? L.T("cpu.now-average-peak-collected-only-with", Ghz(history.Last), Ghz(s.Average), Ghz(s.Max))
            : L.T("cpu.collected-only-with-this-page-open");
    }

    /// <summary>NPU: l'acceleratore di IA del processore, letto come le schede video (Gestione attività lo mostra a parte).</summary>
    private void RefreshNpu()
    {
        var panel = GpuPanel.Shared;
        // Il riquadro c'è solo sui PC che hanno una NPU (scelta dell'utente, 2026-12-27): compare alla prima lettura che
        // la trova e da lì resta, anche se una lettura fallisce.
        if (panel.Npu is not null && !_npuSeen)
        {
            _npuSeen = true;
            _board?.SetPresent("npu", true);
        }
        if (panel.Npu is not { } npu)
        {
            _npu.Model = null;
            _npu.Detail = panel.Failure is { } f ? L.T("cpu.not-available-2", f) : L.T("cpu.npu-can-no-longer-be-read");
            _npu.SetPrimary("—", "%");
            _npu.RingValue = -1;
            _npu.SetStats((L.T("common.average"), "—"), (L.T("cpu.peak"), "—"), (L.T("cpu.memory"), "—"));
            return;
        }
        _npu.Model = npu.Name;
        _npu.Detail = L.T("cpu.ai-accelerator-last", MetricChart.Span(_range));
        _npu.RingValue = npu.Utilization;
        _npu.SetPrimary(npu.Utilization.ToString("0", It), "%");
        if (panel.HistoryOf(npu.Luid) is not { } h) return;
        _npu.Chart.Show(h.Utilization.Range(_range), _range);
        var stats = h.Utilization.Stats(_range);
        _npu.SetStats((L.T("common.average"), Percent(stats?.Average)), (L.T("cpu.peak"), Percent(stats?.Max)),
            (L.T("cpu.memory"), SystemView.Memory(npu.DedicatedUsed + npu.SharedUsed, 0)));
    }

    /// <summary>Temperature del processore dai sensori (media, massimo e package, poi i core più caldi: sei in tutto), con la stessa raccolta di Sensori.</summary>
    private void RefreshTemps()
    {
        _temps.RangeSeconds = _range;
        _temps.TimeSpanLabel = L.T("common.ago", MetricChart.Span(_range));
        _temps.StepSeconds = SampleSteps.For(_range);
        if (_sensors?.Latest is not { } latest)
        {
            _tempsCaption.Text = _sensors is null ? L.T("cpu.sensors-not-available") : _sensors.Error ?? L.T("cpu.reading-sensors");
            return;
        }
        var colors = ThemeManager.Series;
        var series = new List<ChartSeries>();
        var capacity = 2;
        foreach (var (sensor, key) in SensorGroups.CpuTemperatures(latest.Sensors, 6))
        {
            if (_sensors.History(key)?.Range(_range) is not { } range) continue;
            capacity = Math.Max(capacity, range.Capacity);
            series.Add(ChartSeries.From(sensor.Name, range, colors[series.Count % colors.Length]));
        }
        _temps.Capacity = capacity;
        _temps.Series = series;
        _temps.InvalidateVisual();
        _tempsCaption.Text = series.Count == 0
            ? (latest.DriverInstalled ? L.T("cpu.no-processor-temperatures-read") : L.T("cpu.needs-pawnio-driver-see-system-sensors"))
            : L.T("cpu.average-maximum-and-package-then-hottest");
    }

    private static string Percent(double? v) => v is { } x ? x.ToString("0", It) + "%" : "—";

    private static string Ghz(double mhz) => (mhz / 1000).ToString("0.00", It) + " GHz";

    private static string Uptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} g {t.Hours} h {t.Minutes} min" : $"{t.Hours} h {t.Minutes} min";
}
