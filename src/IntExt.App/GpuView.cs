using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Hardware;
using IntExt.Core.Sensors;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>Un programma che usa la GPU (pagina Componenti · GPU).</summary>
public sealed record GpuProcess(int Pid, string Name, double Usage);

public sealed class GpuProcessRow(GpuProcess item) : LiveRow, ISearchable
{
    private static CultureInfo It => L.Culture;
    private GpuProcess _item = item;

    public string Name => _item.Name;
    public int Pid => _item.Pid;
    public double Usage => _item.Usage;
    public string UsageText => _item.Usage.ToString(_item.Usage < 10 ? "0.0" : "0", It) + "%";
    public string SearchText => $"{Name} {Pid}";

    public void Update(GpuProcess item)
    {
        if (item == _item) return;
        _item = item;
        RaiseAll();
    }
}

/// <summary>
/// Componenti · GPU: ogni scheda video come in Gestione attività. Uso nel tempo, ogni motore (3D, copia, video…),
/// memoria dedicata e condivisa, temperature e ventole dai sensori, programmi che la usano. Con più schede si sceglie
/// quale guardare in alto. L'NPU è nella pagina del processore.
/// </summary>
public sealed class GpuView : UserControl
{
    private static CultureInfo It => L.Culture;
    private readonly UiSettings _settings;
    private readonly SensorMonitor? _sensors;
    private readonly MetricCard _usage = new();
    private readonly MiniChartGrid _engines = new() { MinCellWidth = 150, FaintAxes = true };
    private readonly TextBlock _enginesCaption = Caption("");
    private readonly LineChart _memory = new() { Compact = true, LookKey = "components.gpumem", FaintAxes = true, Format = v => ByteFormat.Format((long)v), EmptyText = L.T("gpu.no-data") };
    private readonly TextBlock _memoryCaption = Caption("");
    // L'asse è in gradi da subito: impostato solo all'arrivo dei sensori, senza servizio il grafico vuoto diceva «1 B/s».
    private readonly LineChart _sensorChart = new()
    {
        ByteScale = false, Compact = true, LookKey = "components.gpusensors", FaintAxes = true, EmptyText = L.T("gpu.no-graphics-card-sensors"),
        Format = v => DisplayUnits.Temp(v),
    };
    private readonly TextBlock _sensorCaption = Caption("");
    private readonly DataGrid _grid = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly RowSync<GpuProcess, GpuProcessRow> _rows = new(p => p.Pid.ToString(CultureInfo.InvariantCulture), p => new GpuProcessRow(p), (r, p) => r.Update(p), paced: true);
    private readonly TableSetup _table;
    private readonly TextBlock _processCount = Caption("");
    private readonly StackPanel _adapterBar = new() { Orientation = Orientation.Horizontal };
    private readonly Dictionary<int, string> _names = new();
    private string? _selected;
    private string _adapterSignature = "";
    private int _range;
    private CardBoard? _board;

    public GpuView(UiSettings settings, SensorMonitor? sensors)
    {
        _settings = settings;
        _sensors = sensors;
        _range = RangeSelector.Valid(settings.ComponentsRangeSeconds);

        _usage.Setup("GPU", "", Metric.Gpu, "GPU", lookKey: "components.gpu");
        _usage.Chart.Percent = true;
        _usage.Chart.FaintAxes = true;
        _usage.RingCaption = L.T("gpu.in-use");

        _grid.Columns.Add(TableCells.Named(L.T("gpu.program"), nameof(GpuProcessRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(new DataGridTextColumn { Header = "PID", Binding = new System.Windows.Data.Binding(nameof(GpuProcessRow.Pid)), Width = new DataGridLength(70), SortMemberPath = nameof(GpuProcessRow.Pid) });
        _grid.Columns.Add(TableCells.Bar("GPU", nameof(GpuProcessRow.UsageText), nameof(GpuProcessRow.Usage), new DataGridLength(140), 100));
        _table = new TableSetup(_grid, _rows.Rows, null, nameof(GpuProcessRow.Usage), ListSortDirection.Descending).Remember("gpu-processes");
        _table.CountChanged += () => _processCount.Text = _table.Counted(L.T("gpu.program-2"), L.T("gpu.programs"));

        var enginesCard = Card(Stack(_engines, Header(L.T("gpu.engines"), _enginesCaption)));
        Note(enginesCard, L.T("gpu.3d-copy-video-decode-and-encode"));
        var memoryCard = Card(Stack(_memory, Header(L.T("gpu.gpu-memory"), _memoryCaption)));
        Note(memoryCard, L.T("gpu.dedicated-cards-own-memory-vram-shared"));
        var sensorCard = Card(Stack(_sensorChart, Header(L.T("gpu.temperatures-and-fans"), _sensorCaption)));
        var processCard = Card(Stack(_grid, Header(L.T("gpu.programs-using-it"), _processCount),
            Caption(L.T("gpu.cards-busiest-engine-that-each-program"), wrap: true)));

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(Inset(_adapterBar));
        var ranges = Inset(rangeBar);
        ranges.Margin = new Thickness(12, 0, 0, 0);
        left.Children.Add(ranges);
        bar.Children.Add(left);
        var host = new Grid();
        Content = Stack(host, bar);

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("usage", "GPU", _usage),
            ("engines", L.T("gpu.engines"), enginesCard),
            ("memory", L.T("gpu.gpu-memory"), memoryCard),
            ("sensors", L.T("gpu.temperatures-and-fans"), sensorCard),
            ("processes", L.T("gpu.programs-using-it"), processCard),
        };
        Loaded += (_, _) =>
        {
            if (_board is not null) return;
            RangeSelector.Build(rangeBar, "componentsGpuRange", _range, seconds =>
            {
                _range = seconds;
                _settings.ComponentsRangeSeconds = seconds;
                _settings.Save();
                Refresh();
            });
            _board = new CardBoard(settings, "NavGpu", host, 2, cards);
        };

        GpuPanel.Shared.Updated += () => { if (IsVisible) Refresh(); };
        if (sensors is not null) sensors.Updated += () => { if (IsVisible) RefreshSensors(); };
        IsVisibleChanged += async (_, _) =>
        {
            _sensors?.Watch(this, IsVisible);
            if (!IsVisible) return;
            Refresh();
            if (_sensors is not null) await _sensors.PollAsync();
        };
    }

    /// <summary>Pulsanti per scegliere la scheda, rifatti solo quando cambia l'elenco delle schede.</summary>
    private void BuildAdapterBar(IReadOnlyList<GpuAdapterSample> gpus)
    {
        var signature = string.Join("|", gpus.Select(g => g.Luid));
        if (signature == _adapterSignature) return;
        _adapterSignature = signature;
        _adapterBar.Children.Clear();
        if (_selected is null || gpus.All(g => g.Luid != _selected)) _selected = gpus is [var firstGpu, ..] ? firstGpu.Luid : null;
        foreach (var gpu in gpus)
        {
            var luid = gpu.Luid;
            var button = new RadioButton
            {
                Content = SystemView.ShortGpu(gpu.Name),
                GroupName = "gpuAdapter",
                IsChecked = luid == _selected,
                ToolTip = gpu.Name + (gpu.Integrated ? L.T("gpu.built-into-processor") : L.T("gpu.dedicated-card")),
            };
            button.SetResourceReference(StyleProperty, "Segment");
            button.Checked += (_, _) =>
            {
                _selected = luid;
                Refresh();
            };
            _adapterBar.Children.Add(button);
        }
    }

    private void Refresh()
    {
        var panel = GpuPanel.Shared;
        var gpus = panel.Gpus.ToList();
        BuildAdapterBar(gpus);
        var gpu = gpus.FirstOrDefault(g => g.Luid == _selected);
        if (gpu is null)
        {
            _usage.Detail = panel.Failure is { } f ? L.T("gpu.not-available", f) : panel.Last is null ? L.T("gpu.reading-graphics-cards") : L.T("gpu.no-graphics-card-detected");
            _usage.SetPrimary("—", "%");
            _usage.RingValue = -1;
            return;
        }
        _usage.Model = gpu.Name;
        _usage.RingValue = gpu.Utilization;
        _usage.SetPrimary(gpu.Utilization.ToString("0", It), "%");
        _usage.Detail = L.T("gpu.last", gpu.Integrated ? L.T("gpu.integrated") : L.T("gpu.dedicated"), MetricChart.Span(_range), SystemView.StepNote(_range));
        if (panel.HistoryOf(gpu.Luid) is not { } h) return;
        _usage.Chart.Show(h.Utilization.Range(_range), _range);
        var stats = h.Utilization.Stats(_range);
        _usage.SetStats((L.T("common.average"), Percent(stats?.Average)), (L.T("gpu.peak"), Percent(stats?.Max)),
            (L.T("gpu.dedicated"), SystemView.Memory(gpu.DedicatedUsed, gpu.DedicatedTotal)), (L.T("gpu.shared"), SystemView.Memory(gpu.SharedUsed, gpu.SharedTotal)));

        // Motori: uno per tipo, ultimo minuto al secondo (o l'intervallo scelto, a passi).
        var engines = h.Engines
            .Select(kv => (Type: kv.Key, Range: kv.Value.Range(_range), Now: gpu.Engines.GetValueOrDefault(kv.Key)))
            .OrderByDescending(e => e.Type == "3D").ThenBy(e => GpuCounters.EngineName(e.Type), StringComparer.OrdinalIgnoreCase)
            .Select(e => new MiniChartItem(GpuCounters.EngineName(e.Type), e.Range.Values, e.Range.Capacity, e.Now.ToString("0", It) + "%"))
            .ToList();
        _engines.Color = ThemeManager.ColorOf(Metric.Gpu);
        _engines.RangeSeconds = _range;
        _engines.Show(engines);
        _enginesCaption.Text = engines.Count == 0 ? L.T("gpu.no-engines-in-use-so-far") : L.T("gpu.engine-types-last", engines.Count, MetricChart.Span(_range));

        // Memoria: dedicata e condivisa in uso.
        var dedicated = h.DedicatedUsed.Range(_range);
        _memory.Capacity = dedicated.Capacity;
        _memory.RangeSeconds = _range;
        _memory.StepSeconds = dedicated.StepSeconds;
        _memory.TimeSpanLabel = L.T("common.ago", MetricChart.Span(_range));
        _memory.Maximum = gpu.DedicatedTotal > 0 && !gpu.Integrated ? gpu.DedicatedTotal : 0;
        _memory.Series =
        [
            ChartSeries.From(L.T("gpu.dedicated"), dedicated, ThemeManager.ColorOf(Metric.Gpu)),
            ChartSeries.From(L.T("gpu.shared"), h.SharedUsed.Range(_range), ThemeManager.ColorOf(Metric.Memory)),
        ];
        _memory.InvalidateVisual();
        _memoryCaption.Text = L.T("gpu.dedicated-shared", SystemView.Memory(gpu.DedicatedUsed, gpu.DedicatedTotal), SystemView.Memory(gpu.SharedUsed, gpu.SharedTotal));

        RefreshProcesses(panel);
        RefreshSensors();
    }

    private void RefreshProcesses(GpuPanel panel)
    {
        if (panel.Last is not { } last) return;
        var items = last.PerProcess.Where(kv => kv.Value >= 0.1)
            .Select(kv => new GpuProcess(kv.Key, NameOf(kv.Key), Math.Round(kv.Value, 1)))
            .ToList();
        foreach (var gone in _names.Keys.Where(pid => !last.PerProcess.ContainsKey(pid)).ToList()) _names.Remove(gone);
        _rows.Apply(items);
    }

    /// <summary>Nome del programma dal PID, ricordato finché il processo usa la GPU.</summary>
    private string NameOf(int pid)
    {
        if (_names.TryGetValue(pid, out var name)) return name;
        try
        {
            using var p = Process.GetProcessById(pid);
            name = p.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            name = pid == 0 ? L.T("gpu.system") : L.T("gpu.ended", pid);
        }
        return _names[pid] = name;
    }

    /// <summary>Temperature e ventole della scheda scelta, dai sensori (stesso nome, altrimenti tutte quelle della GPU).</summary>
    private void RefreshSensors()
    {
        _sensorChart.RangeSeconds = _range;
        _sensorChart.TimeSpanLabel = L.T("common.ago", MetricChart.Span(_range));
        _sensorChart.StepSeconds = SampleSteps.For(_range);
        if (_sensors?.Latest is not { } latest)
        {
            _sensorCaption.Text = _sensors is null ? L.T("gpu.sensors-not-available") : _sensors.Error ?? L.T("gpu.reading-sensors");
            return;
        }
        var name = GpuPanel.Shared.Gpus.FirstOrDefault(g => g.Luid == _selected)?.Name ?? "";
        var gpuSensors = SensorGroups.UniqueKeys(latest.Sensors)
            .Where(k => SensorGroups.ComponentOf(k.Sensor) == SensorGroups.Gpu && SensorGroups.Plausible(k.Sensor) && k.Sensor.Kind == SensorGroups.Temperature)
            .ToList();
        var mine = gpuSensors.Where(k => Matches(k.Sensor.Hardware, name)).ToList();
        if (mine.Count > 0) gpuSensors = mine;
        var colors = ThemeManager.Series;
        var series = new List<ChartSeries>();
        var capacity = 2;
        foreach (var (sensor, key) in gpuSensors.OrderByDescending(k => k.Sensor.Value).Take(5))
        {
            if (_sensors.History(key)?.Range(_range) is not { } range) continue;
            capacity = Math.Max(capacity, range.Capacity);
            series.Add(ChartSeries.From(mine.Count > 0 ? sensor.Name : $"{sensor.Name} ({sensor.Hardware})", range, colors[series.Count % colors.Length]));
        }
        _sensorChart.Capacity = capacity;
        _sensorChart.Series = series;
        _sensorChart.InvalidateVisual();
        // Elenco di tuple (tipo valore): MaxBy su un elenco vuoto lancia un'eccezione invece di dare null.
        _sensorCaption.Text = series.Count == 0 || gpuSensors.Count == 0
            ? L.T("gpu.card-doesnt-report-temperatures")
            : L.T("gpu.now", DisplayUnits.Temp(gpuSensors.Max(k => k.Sensor.Value)), mine.Count == 0 ? L.T("gpu.all-graphics-cards") : "");
    }

    private static bool Matches(string hardware, string adapter)
    {
        if (adapter.Length == 0) return false;
        static string Clean(string s) => s.Replace("(R)", "").Replace("(TM)", "").Trim();
        var a = Clean(hardware);
        var b = Clean(adapter);
        return a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase);
    }

    private static string Percent(double? v) => v is { } x ? x.ToString("0", It) + "%" : "—";
}
