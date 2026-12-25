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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private GpuProcess _item = item;

    public string Name => _item.Name;
    public int Pid => _item.Pid;
    public double Usage => _item.Usage;
    public string UsageText => _item.Usage.ToString(_item.Usage < 10 ? "0.0" : "0", It) + " %";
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
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly UiSettings _settings;
    private readonly SensorMonitor? _sensors;
    private readonly MetricCard _usage = new();
    private readonly MiniChartGrid _engines = new() { MinCellWidth = 150, FaintAxes = true };
    private readonly TextBlock _enginesCaption = Caption("");
    private readonly LineChart _memory = new() { Compact = true, LookKey = "components.gpumem", FaintAxes = true, Format = v => ByteFormat.Format((long)v), EmptyText = "Nessun dato" };
    private readonly TextBlock _memoryCaption = Caption("");
    private readonly LineChart _sensorChart = new() { ByteScale = false, Compact = true, LookKey = "components.gpusensors", FaintAxes = true, EmptyText = "Nessun sensore della scheda video" };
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

    public GpuView(UiSettings settings, LayoutStore layout, SensorMonitor? sensors)
    {
        _settings = settings;
        _sensors = sensors;
        _range = RangeSelector.Valid(settings.ComponentsRangeSeconds);

        _usage.Setup("GPU", "", Metric.Gpu, "GPU", lookKey: "components.gpu");
        _usage.Chart.Percent = true;
        _usage.Chart.FaintAxes = true;
        _usage.RingCaption = "in uso";

        _grid.Columns.Add(TableCells.Named("Programma", nameof(GpuProcessRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(new DataGridTextColumn { Header = "PID", Binding = new System.Windows.Data.Binding(nameof(GpuProcessRow.Pid)), Width = new DataGridLength(70), SortMemberPath = nameof(GpuProcessRow.Pid) });
        _grid.Columns.Add(TableCells.Bar("GPU", nameof(GpuProcessRow.UsageText), nameof(GpuProcessRow.Usage), new DataGridLength(140), 100));
        _table = new TableSetup(_grid, _rows.Rows, null, nameof(GpuProcessRow.Usage), ListSortDirection.Descending).Remember("gpu-processes");
        _table.CountChanged += () => _processCount.Text = _table.CountText + " programmi";

        var enginesCard = Card(Stack(_engines, Header("Motori", _enginesCaption)));
        enginesCard.ToolTip = "Ogni tipo di motore della scheda: 3D (giochi, interfaccia), Copia (trasferimenti di memoria), Decodifica e Codifica video " +
                              "(film, streaming, registrazioni), Calcolo (IA e calcoli). Come la scheda GPU di Gestione attività.";
        var memoryCard = Card(Stack(_memory, Header("Memoria della GPU", _memoryCaption)));
        memoryCard.ToolTip = "Dedicata: la memoria della scheda video (VRAM). Condivisa: memoria del PC prestata alla scheda quando la sua non basta, " +
                             "o usata sempre dalle schede integrate.";
        var sensorCard = Card(Stack(_sensorChart, Header("Temperature e ventole", _sensorCaption)));
        var processCard = Card(Stack(_grid, Header("Programmi che la usano", _processCount),
            Caption("Uso della GPU di ogni programma: il motore più occupato della scheda che usa di più (come Gestione attività).", wrap: true)));

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal };
        var layoutSlot = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(layoutSlot, Dock.Right);
        bar.Children.Add(layoutSlot);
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
            ("usage", "Uso della GPU", _usage),
            ("engines", "Motori", enginesCard),
            ("memory", "Memoria della GPU", memoryCard),
            ("sensors", "Temperature e ventole", sensorCard),
            ("processes", "Programmi che la usano", processCard),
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
            _board = new CardBoard(settings, layout, "components.gpu", host, 2, cards);
            layoutSlot.Content = _board.CreateButton();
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
        if (_selected is null || gpus.All(g => g.Luid != _selected)) _selected = gpus.FirstOrDefault()?.Luid;
        foreach (var gpu in gpus)
        {
            var luid = gpu.Luid;
            var button = new RadioButton
            {
                Content = SystemView.ShortGpu(gpu.Name),
                GroupName = "gpuAdapter",
                IsChecked = luid == _selected,
                ToolTip = gpu.Name + (gpu.Integrated ? " · integrata nel processore" : " · scheda dedicata"),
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
            _usage.Detail = panel.Failure is { } f ? "Non disponibile: " + f : panel.Last is null ? "lettura delle schede video…" : "Nessuna scheda video rilevata";
            _usage.SetPrimary("—", "%");
            _usage.RingValue = -1;
            return;
        }
        _usage.Model = gpu.Name;
        _usage.RingValue = gpu.Utilization;
        _usage.SetPrimary(gpu.Utilization.ToString("0", It), "%");
        _usage.Detail = (gpu.Integrated ? "Integrata" : "Dedicata") + $" · ultimi {MetricChart.Span(_range)}" + SystemView.StepNote(_range);
        if (panel.HistoryOf(gpu.Luid) is not { } h) return;
        _usage.Chart.Show(h.Utilization.Range(_range), _range);
        var stats = h.Utilization.Stats(_range);
        _usage.SetStats(("Media", Percent(stats?.Average)), ("Picco", Percent(stats?.Max)),
            ("Dedicata", SystemView.Memory(gpu.DedicatedUsed, gpu.DedicatedTotal)), ("Condivisa", SystemView.Memory(gpu.SharedUsed, gpu.SharedTotal)));

        // Motori: uno per tipo, ultimo minuto al secondo (o l'intervallo scelto, a passi).
        var engines = h.Engines
            .Select(kv => (Type: kv.Key, Range: kv.Value.Range(_range), Now: gpu.Engines.GetValueOrDefault(kv.Key)))
            .OrderByDescending(e => e.Type == "3D").ThenBy(e => GpuCounters.EngineName(e.Type), StringComparer.OrdinalIgnoreCase)
            .Select(e => new MiniChartItem(GpuCounters.EngineName(e.Type), e.Range.Values, e.Range.Capacity, e.Now.ToString("0", It) + "%"))
            .ToList();
        _engines.Color = ThemeManager.ColorOf(Metric.Gpu);
        _engines.RangeSeconds = _range;
        _engines.Show(engines);
        _enginesCaption.Text = engines.Count == 0 ? "nessun motore in uso finora" : $"{engines.Count} tipi di motore · ultimi {MetricChart.Span(_range)}";

        // Memoria: dedicata e condivisa in uso.
        var dedicated = h.DedicatedUsed.Range(_range);
        _memory.Capacity = dedicated.Capacity;
        _memory.RangeSeconds = _range;
        _memory.StepSeconds = dedicated.StepSeconds;
        _memory.TimeSpanLabel = $"{MetricChart.Span(_range)} fa";
        _memory.Maximum = gpu.DedicatedTotal > 0 && !gpu.Integrated ? gpu.DedicatedTotal : 0;
        _memory.Series =
        [
            ChartSeries.From("Dedicata", dedicated, ThemeManager.ColorOf(Metric.Gpu)),
            ChartSeries.From("Condivisa", h.SharedUsed.Range(_range), ThemeManager.ColorOf(Metric.Memory)),
        ];
        _memory.InvalidateVisual();
        _memoryCaption.Text = $"dedicata {SystemView.Memory(gpu.DedicatedUsed, gpu.DedicatedTotal)} · condivisa {SystemView.Memory(gpu.SharedUsed, gpu.SharedTotal)}";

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
            name = pid == 0 ? "Sistema" : $"(terminato) {pid}";
        }
        return _names[pid] = name;
    }

    /// <summary>Temperature e ventole della scheda scelta, dai sensori (stesso nome, altrimenti tutte quelle della GPU).</summary>
    private void RefreshSensors()
    {
        _sensorChart.RangeSeconds = _range;
        _sensorChart.TimeSpanLabel = $"{MetricChart.Span(_range)} fa";
        _sensorChart.StepSeconds = SampleSteps.For(_range);
        if (_sensors?.Latest is not { } latest)
        {
            _sensorCaption.Text = _sensors is null ? "sensori non disponibili" : _sensors.Error ?? "lettura dei sensori…";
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
        _sensorChart.Format = v => DisplayUnits.Temp(v);
        _sensorChart.Capacity = capacity;
        _sensorChart.Series = series;
        _sensorChart.InvalidateVisual();
        // Elenco di tuple (tipo valore): MaxBy su un elenco vuoto lancia un'eccezione invece di dare null.
        _sensorCaption.Text = series.Count == 0 || gpuSensors.Count == 0
            ? "la scheda non espone temperature (le integrate spesso non lo fanno)"
            : $"adesso {DisplayUnits.Temp(gpuSensors.Max(k => k.Sensor.Value))}" + (mine.Count == 0 ? " · tutte le schede video" : "");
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
