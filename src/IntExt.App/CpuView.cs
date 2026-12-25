using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IntExt.Core;
using IntExt.Core.Sensors;
using static IntExt.App.UiParts;

namespace IntExt.App;

/// <summary>
/// Componenti · Processore: uso nel tempo, ogni processore logico, frequenza, temperature, NPU (acceleratore di IA)
/// e i dati del processore. Riquadri spostabili come in Risorse (trascina, Layout, tasto destro).
/// </summary>
public sealed class CpuView : UserControl
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly UiSettings _settings;
    private readonly SensorMonitor? _sensors;
    private readonly MetricCard _usage = new(), _npu = new();
    private readonly MiniChartGrid _cores = new() { MinCellWidth = 110, FaintAxes = true };
    private readonly TextBlock _coresCaption = Caption("");
    private readonly LineChart _frequency = new() { ByteScale = false, Compact = true, LookKey = "components.cpufreq", FaintAxes = true, EmptyText = "Frequenza non disponibile" };
    private readonly TextBlock _frequencyCaption = Caption("");
    private readonly LineChart _temps = new() { ByteScale = false, LookKey = "components.cputemp", EmptyText = "Nessuna temperatura del processore" };
    private readonly TextBlock _tempsCaption = Caption("");
    private readonly Grid _info = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Dictionary<string, TextBlock> _infoValues = new();
    private int _range;
    private CardBoard? _board;

    public CpuView(UiSettings settings, LayoutStore layout, SensorMonitor? sensors)
    {
        _settings = settings;
        _sensors = sensors;
        _range = RangeSelector.Valid(settings.ComponentsRangeSeconds);

        _usage.Setup("Processore", "", Metric.Cpu, "CPU", lookKey: "components.cpu");
        _usage.Chart.Percent = true;
        _usage.Chart.FaintAxes = true;
        _usage.RingCaption = "in uso";
        _npu.Setup("NPU", "", Metric.Download, "NPU", lookKey: "components.npu");
        _npu.Chart.Percent = true;
        _npu.Chart.FaintAxes = true;
        _npu.RingCaption = "in uso";
        _npu.ToolTip = "NPU: acceleratore di intelligenza artificiale del processore (es. Intel AI Boost). " +
                       "La usano Windows e alcune app per effetti video, sottotitoli, riconoscimento… Uso letto come in Gestione attività.";
        _frequency.Format = v => (v / 1000).ToString("0.00", It) + " GHz";
        _temps.Format = v => DisplayUnits.Temp(v);

        var coresCard = Card(Stack(_cores, Header("Processori logici", _coresCaption)));
        coresCard.ToolTip = "Uso di ogni processore logico negli ultimi 60 secondi, come la vista «Processori logici» di Gestione attività.";
        var frequencyCard = Card(Stack(_frequency, Header("Frequenza", _frequencyCaption)));
        frequencyCard.ToolTip = "Frequenza attuale: frequenza base × prestazioni del processore (come Gestione attività). Sale col turbo, scende a riposo.";
        var tempsCard = Card(Stack(_temps, Header("Temperature", _tempsCaption)));
        _info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _info.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var label in new[] { "Modello", "Core fisici", "Processori logici", "Frequenza base", "Frequenza attuale", "Memoria", "Processi", "Thread", "Handle", "Acceso da" })
            AddInfo(label);
        var infoCard = Card(Stack(new ScrollViewer { Content = _info, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Header("Dati del processore")));

        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal };
        var layoutSlot = new ContentControl { VerticalAlignment = VerticalAlignment.Center };
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(layoutSlot, Dock.Right);
        bar.Children.Add(layoutSlot);
        var ranges = Inset(rangeBar);
        ranges.HorizontalAlignment = HorizontalAlignment.Left;
        bar.Children.Add(ranges);
        var host = new Grid();
        Content = Stack(host, bar);

        var cards = new (string Key, string Title, FrameworkElement Card)[]
        {
            ("usage", "Uso del processore", _usage),
            ("cores", "Processori logici", coresCard),
            ("npu", "NPU", _npu),
            ("temps", "Temperature", tempsCard),
            ("frequency", "Frequenza", frequencyCard),
            ("info", "Dati del processore", infoCard),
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
            _board = new CardBoard(settings, layout, "components.cpu", host, 2, cards);
            layoutSlot.Content = _board.CreateButton();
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
        var row = _info.RowDefinitions.Count;
        _info.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = Caption(label);
        name.Margin = new Thickness(0, 3, 18, 3);
        var value = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 3, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis, Text = "—" };
        Grid.SetRow(name, row);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        _info.Children.Add(name);
        _info.Children.Add(value);
        _infoValues[label] = value;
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
        Info("Modello", ComponentNames.Cpu);
        Info("Memoria", ComponentNames.Memory);
        Info("Processori logici", Environment.ProcessorCount.ToString(It));
        Info("Acceso da", Uptime(TimeSpan.FromMilliseconds(Environment.TickCount64)));
        if (system.Last is not { } s) return;
        _usage.Chart.Show(system.Cpu.Range(_range), _range);
        _usage.RingValue = s.CpuPercent;
        _usage.SetPrimary(s.CpuPercent.ToString("0", It), "%");
        var stats = system.Cpu.Stats(_range);
        _usage.Detail = $"Ultimi {MetricChart.Span(_range)}{Step}";
        var detail = CpuDetailPanel.Shared.Last;
        _usage.SetStats(("Media", Percent(stats?.Average)), ("Picco", Percent(stats?.Max)),
            ("Frequenza", detail is { FrequencyMhz: > 0 } d ? Ghz(d.FrequencyMhz) : "—"),
            ("Processi", detail is null ? "—" : detail.Processes.ToString("N0", It)));
        RefreshFrequency();
    }

    private void RefreshDetail()
    {
        var panel = CpuDetailPanel.Shared;
        if (panel.Failure is { } failure)
        {
            _coresCaption.Text = "non disponibile: " + failure;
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
        _coresCaption.Text = (cores is { } c ? $"{c} core fisici · " : "") + $"{d.Logical.Count} processori logici · ultimi 60 s";
        Info("Core fisici", cores?.ToString(It));
        Info("Frequenza base", d.BaseFrequencyMhz > 0 ? Ghz(d.BaseFrequencyMhz) : null);
        Info("Frequenza attuale", d.FrequencyMhz > 0 ? Ghz(d.FrequencyMhz) : null);
        Info("Processi", d.Processes.ToString("N0", It));
        Info("Thread", d.Threads.ToString("N0", It));
        Info("Handle", d.Handles.ToString("N0", It));
        RefreshFrequency();
    }

    private void RefreshFrequency()
    {
        var history = CpuDetailPanel.Shared.Frequency;
        var range = history.Range(_range);
        _frequency.Capacity = range.Capacity;
        _frequency.RangeSeconds = _range;
        _frequency.StepSeconds = range.StepSeconds;
        _frequency.TimeSpanLabel = $"{MetricChart.Span(_range)} fa";
        _frequency.Series = [ChartSeries.From("Frequenza", range, ThemeManager.ColorOf(Metric.Cpu))];
        _frequency.InvalidateVisual();
        var stats = history.Stats(_range);
        _frequencyCaption.Text = stats is { } s
            ? $"adesso {Ghz(history.Last)} · media {Ghz(s.Average)} · picco {Ghz(s.Max)} · raccolta solo con questa pagina aperta"
            : "raccolta solo con questa pagina aperta";
    }

    /// <summary>NPU: l'acceleratore di IA del processore, letto come le schede video (Gestione attività lo mostra a parte).</summary>
    private void RefreshNpu()
    {
        var panel = GpuPanel.Shared;
        if (panel.Npu is not { } npu)
        {
            _npu.Model = null;
            _npu.Detail = panel.Failure is { } f ? "Non disponibile: " + f
                : panel.Last is null ? "lettura…" : "Nessuna NPU su questo PC (o il driver non ne espone l'uso)";
            _npu.SetPrimary("—", "%");
            _npu.RingValue = -1;
            _npu.SetStats(("Media", "—"), ("Picco", "—"), ("Memoria", "—"));
            return;
        }
        _npu.Model = npu.Name;
        _npu.Detail = $"Acceleratore di IA · ultimi {MetricChart.Span(_range)}";
        _npu.RingValue = npu.Utilization;
        _npu.SetPrimary(npu.Utilization.ToString("0", It), "%");
        if (panel.HistoryOf(npu.Luid) is not { } h) return;
        _npu.Chart.Show(h.Utilization.Range(_range), _range);
        var stats = h.Utilization.Stats(_range);
        _npu.SetStats(("Media", Percent(stats?.Average)), ("Picco", Percent(stats?.Max)),
            ("Memoria", SystemView.Memory(npu.DedicatedUsed + npu.SharedUsed, 0)));
    }

    /// <summary>Temperature del processore dai sensori (le sei più alte), con la stessa raccolta di Sensori.</summary>
    private void RefreshTemps()
    {
        _temps.RangeSeconds = _range;
        _temps.TimeSpanLabel = $"{MetricChart.Span(_range)} fa";
        _temps.StepSeconds = SampleSteps.For(_range);
        if (_sensors?.Latest is not { } latest)
        {
            _tempsCaption.Text = _sensors is null ? "sensori non disponibili" : _sensors.Error ?? "lettura dei sensori…";
            return;
        }
        var colors = ThemeManager.Series;
        var series = new List<ChartSeries>();
        var capacity = 2;
        foreach (var (sensor, key) in SensorGroups.UniqueKeys(latest.Sensors)
                     .Where(k => k.Sensor.Kind == SensorGroups.Temperature && SensorGroups.ComponentOf(k.Sensor) == SensorGroups.Cpu && SensorGroups.Plausible(k.Sensor))
                     .OrderByDescending(k => k.Sensor.Value).Take(6))
        {
            if (_sensors.History(key)?.Range(_range) is not { } range) continue;
            capacity = Math.Max(capacity, range.Capacity);
            series.Add(ChartSeries.From(sensor.Name, range, colors[series.Count % colors.Length]));
        }
        _temps.Capacity = capacity;
        _temps.Series = series;
        _temps.InvalidateVisual();
        _tempsCaption.Text = series.Count == 0
            ? (latest.DriverInstalled ? "nessuna temperatura del processore letta" : "serve il driver PawnIO (vedi Sistema · Sensori)")
            : "le sei più alte · tasto destro per l'aspetto";
    }

    private static string Percent(double? v) => v is { } x ? x.ToString("0", It) + "%" : "—";

    private static string Ghz(double mhz) => (mhz / 1000).ToString("0.00", It) + " GHz";

    private static string Uptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} g {t.Hours} h {t.Minutes} min" : $"{t.Hours} h {t.Minutes} min";
}
