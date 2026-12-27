using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using IntExt.Core;
using IntExt.Core.Disks;
using IntExt.Core.Ipc;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>
/// Pagina "Sensori": temperature e ventole lette dal servizio con LibreHardwareMonitor.
/// A sinistra la lista raggruppata per componente (o per tipo), a destra il grafico dei sensori scelti
/// e le soglie con gli avvisi. Storico e avvisi funzionano anche a dashboard chiusa (vedi SensorMonitor).
/// </summary>
public sealed class SensorsView : UserControl
{
    private const int MaxSeries = 6;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private static readonly Brush AlertBrush = ChartShapes.Solid(Color.FromRgb(0xE0, 0x3E, 0x3E));

    private readonly UiSettings _settings;
    private readonly SensorMonitor? _monitor;

    private readonly TextBlock _cpu = Big();
    private readonly TextBlock _gpu = Big();
    private readonly TextBlock _hottest = Big();
    private readonly TextBlock _fans = Big();
    private readonly TextBlock _hottestName = Caption("");
    // Sotto un numero che manca («—») c'è scritto perché: senza, «GPU —» e «Ventole —» sembravano un guasto.
    private readonly TextBlock _cpuNote = Caption(""), _gpuNote = Caption(""), _fansNote = Caption("");
    private readonly Border _banner;
    private readonly TextBlock _status = Caption("");
    private readonly StackPanel _groups = new();
    // Finché non arriva una lettura l'asse è già in gradi, non nei byte al secondo che il grafico scrive di suo.
    private readonly LineChart _chart = new()
    {
        Margin = new Thickness(0, 10, 0, 0), ByteScale = false, EmptyText = "Nessun dato nel periodo",
        Format = v => SensorGroups.WithUnit(v.ToString("0", It), SensorGroups.Unit(SensorGroups.Temperature)),
    };
    private readonly TextBlock _chartCaption = Caption("");
    private readonly StackPanel _rules = new();
    private readonly StackPanel _recent = new();

    /// <summary>Altezza minima del riquadro del grafico: titolo, scelte e un grafico che si legge.</summary>
    private const double ChartFloor = 250;

    /// <summary>
    /// Avvisi recenti mostrati sotto le soglie. Il riquadro è alto quanto il suo contenuto, quindi l'elenco non può
    /// crescere senza fine: gli altri si leggono nel centro avvisi, dove finiscono tutti.
    /// </summary>
    private const int RecentShown = 6;

    private readonly Dictionary<string, SensorLine> _lines = new();
    private readonly Dictionary<string, TextBlock> _summaries = new();
    private readonly Dictionary<string, string> _legendKeys = new(); // nome nella legenda → chiave del sensore
    private string _signature = "";
    private List<string> _selected;
    private int _range;

    public SensorsView(UiSettings settings, SensorMonitor? monitor)
    {
        _settings = settings;
        _monitor = monitor;
        _selected = settings.SensorChart.Take(MaxSeries).ToList();
        _range = RangeSelector.Valid(settings.SensorRangeSeconds);

        // ---- Riepilogo in alto ----
        var kpis = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 12) };
        // Il nome è scritto qui: con il puntino l'etichetta scende di un livello e «Personalizza», che prende il primo
        // testo del riquadro, troverebbe prima il valore («52 °C»).
        kpis.Children.Add(Kpi("CPU", _cpu, detail: _cpuNote).CardId("kpi.cpu", "CPU"));
        kpis.Children.Add(Kpi("GPU", _gpu, detail: _gpuNote).CardId("kpi.gpu", "GPU"));
        kpis.Children.Add(Kpi("Sensore più caldo", _hottest, detail: _hottestName).CardId("kpi.hottest", "Sensore più caldo"));
        kpis.Children.Add(Kpi("Ventole", _fans, last: true, detail: _fansNote).CardId("kpi.fans", "Ventole"));
        // Il puntino colorato accanto all'etichetta, come nei numeri in alto delle altre pagine.
        UiParts.AddBeacon((Border)kpis.Children[0], metric: Metric.Cpu);
        UiParts.AddBeacon((Border)kpis.Children[1], metric: Metric.Memory);
        UiParts.AddBeacon((Border)kpis.Children[2], UiParts.WarnColor);
        UiParts.AddBeacon((Border)kpis.Children[3], metric: Metric.Download);

        _banner = new Border
        {
            Child = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = "Driver PawnIO non installato: vedi solo GPU e dischi. Per CPU, scheda madre e ventole riapri " +
                       "l'installer di InteX Sentinel (anche quello della versione attuale) e spunta «Installa il driver PawnIO».",
            },
            Padding = new Thickness(14, 10, 14, 10),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 12),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0xF7, 0xA4, 0x1D)),
            Visibility = Visibility.Collapsed,
        };

        // ---- Lista dei sensori ----
        var grouping = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(grouping, Dock.Right);
        grouping.Children.Add(Segment("Per componente", !settings.SensorsByKind, () => SetGrouping(false)));
        grouping.Children.Add(Segment("Per tipo", settings.SensorsByKind, () => SetGrouping(true)));
        var listHeader = new DockPanel();
        listHeader.Children.Add(grouping);
        listHeader.Children.Add(UiParts.TitleDot());
        listHeader.Children.Add(Title("Temperature e ventole"));
        _status.Margin = new Thickness(10, 0, 10, 0);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        listHeader.Children.Add(_status);

        var listCaption = Caption("Clic su un sensore per aggiungerlo al grafico o toglierlo. Minimo e massimo dall'avvio del servizio. Nessun dato esce dal PC.");
        listCaption.TextWrapping = TextWrapping.Wrap;
        listCaption.Margin = new Thickness(0, 6, 0, 8);

        var columns = SensorLine.Layout();
        columns.Margin = new Thickness(26, 0, 14, 4);
        AddHeader(columns, 1, "Sensore", HorizontalAlignment.Left);
        AddHeader(columns, 2, "Valore", HorizontalAlignment.Right);
        AddHeader(columns, 3, "Minimo", HorizontalAlignment.Right);
        AddHeader(columns, 4, "Massimo", HorizontalAlignment.Right);

        var scroll = new ScrollViewer { Content = _groups, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var listCard = Card(Stack(Dock.Top, scroll, listHeader, listCaption, columns)).CardId("list");

        // ---- Grafico ----
        var rangeBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rangeBar, Dock.Right);
        var chartHeader = new DockPanel();
        chartHeader.Children.Add(rangeBar);
        chartHeader.Children.Add(UiParts.TitleDot());
        chartHeader.Children.Add(Title("Andamento"));
        _chartCaption.Margin = new Thickness(10, 0, 10, 0);
        _chartCaption.TextTrimming = TextTrimming.CharacterEllipsis;
        chartHeader.Children.Add(_chartCaption);
        // Tipo di grafico (come in Storico) e suggerimento per i colori, sotto l'intestazione.
        _chart.ChartStyle = ParseStyle(settings.SensorChartStyle);
        var styles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(styles, Dock.Right);
        foreach (var (style, label, tip) in new[]
                 {
                     (HistoryChartStyle.Line, "Linee", "Linee morbide, comode per vedere l'andamento"),
                     (HistoryChartStyle.Area, "Aree", "Linee con l'area sotto colorata"),
                     (HistoryChartStyle.Bars, "Colonne", "Colonne affiancate: ognuna è la media di un breve intervallo"),
                 })
        {
            var button = new RadioButton { Content = label, GroupName = "sensorChartStyle", ToolTip = tip, IsChecked = _chart.ChartStyle == style };
            button.SetResourceReference(StyleProperty, "Segment");
            button.Checked += (_, _) =>
            {
                _chart.ChartStyle = style;
                ChartLooks.ClearStyle("sensors");
                _settings.SensorChartStyle = style.ToString();
                _settings.Save();
                _chart.InvalidateVisual();
            };
            styles.Children.Add(button);
        }
        var colorHint = Caption("Tasto destro su un sensore o sulla legenda per sceglierne il colore, sul grafico per le altre opzioni");
        colorHint.TextTrimming = TextTrimming.CharacterEllipsis;
        colorHint.VerticalAlignment = VerticalAlignment.Center;
        var chartTools = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        chartTools.Children.Add(styles);
        chartTools.Children.Add(colorHint);
        // Tasto destro sul grafico: colori dei sensori (come dalla lista), tipo, media e picco, griglia.
        _chart.LookKey = "sensors";
        _chart.AllowHide = false; // i sensori nel grafico si scelgono dalla lista
        _chart.ColorSource = name =>
        {
            if (!_legendKeys.TryGetValue(name, out var key)) return null;
            return (ColorOf(key), _settings.SensorColors.ContainsKey(key), c => SetColor(key, c), "Colore automatico");
        };
        _chart.LegendRightClicked += name =>
        {
            if (!_legendKeys.TryGetValue(name, out var key)) return;
            var menu = new ContextMenu { PlacementTarget = _chart, Placement = PlacementMode.MousePoint };
            FillColorMenu(menu, key);
            menu.IsOpen = true;
        };
        var chartCard = Card(Stack(Dock.Top, _chart, chartHeader, chartTools)).CardId("chart");

        // ---- Soglie e avvisi ----
        var reset = new Button { Content = "Soglie consigliate", Padding = new Thickness(10, 3, 10, 3), VerticalAlignment = VerticalAlignment.Center };
        reset.Click += (_, _) =>
        {
            _settings.SensorThresholds = SensorThresholdRule.Suggested();
            DiskLimitChanged(); // la soglia dei dischi è la stessa della pagina Dischi: torna consigliata anche lì
            _settings.Save();
            BuildRules();
        };
        DockPanel.SetDock(reset, Dock.Right);
        var rulesHeader = new DockPanel();
        rulesHeader.Children.Add(reset);
        rulesHeader.Children.Add(UiParts.TitleDot());
        rulesHeader.Children.Add(Title("Soglie e avvisi"));
        var rulesCaption = Caption("Ricevi una notifica di Windows quando un sensore resta oltre la soglia per il tempo indicato, anche a dashboard chiusa. " +
                                   "Dopo un avviso, lo stesso sensore non avvisa di nuovo per 10 minuti. " +
                                   "La soglia dei dischi è la stessa della pagina Dischi.");
        rulesCaption.TextWrapping = TextWrapping.Wrap;
        rulesCaption.Margin = new Thickness(0, 6, 0, 8);
        var recentTitle = Caption("Avvisi recenti");
        recentTitle.Margin = new Thickness(0, 12, 0, 4);
        recentTitle.FontWeight = FontWeights.SemiBold;
        var rulesBody = new StackPanel();
        rulesBody.Children.Add(_rules);
        rulesBody.Children.Add(recentTitle);
        rulesBody.Children.Add(_recent);
        // La barra di scorrimento serve solo se in «Personalizza» si dà al riquadro meno altezza di quella che gli serve.
        var rulesScroll = new FullHeightScroll(rulesBody);
        var rulesCard = Card(Stack(Dock.Top, rulesScroll, rulesHeader, rulesCaption)).CardId("rules");

        // ---- Disposizione: lista a sinistra, grafico e soglie a destra (le misure si cambiano in «Personalizza») ----
        // Le soglie hanno l'altezza che serve loro, senza scorrere dentro il riquadro: fino alla 1.3.0 si dividevano lo
        // spazio col grafico e sul portatile restavano in una finestrella di 150 px. Il grafico prende il resto, mai meno
        // di quanto serve per leggerlo; se la finestra è più bassa scorre la pagina intera.
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = ChartFloor });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowsPanel.Gap) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(right, chartCard, 0, 0);
        Place(right, rulesCard, 2, 0);

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MinWidth = 320 });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowsPanel.Gap) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });
        Place(main, listCard, 0, 0);
        Place(main, right, 0, 2);

        Content = Stack(Dock.Top, main, kpis, _banner);

        // Le risorse dell'app (stili dei segmenti) sono raggiungibili solo quando la pagina è nell'albero visivo.
        Loaded += (_, _) =>
        {
            if (rangeBar.Children.Count > 0) return;
            RangeSelector.Build(rangeBar, "sensorRange", _range, seconds =>
            {
                _range = seconds;
                _settings.SensorRangeSeconds = seconds;
                _settings.Save();
                UpdateChart();
            });
        };

        BuildRules();
        BuildRecent();
        if (monitor is not null)
        {
            monitor.Updated += () => { if (IsVisible) Render(); };
            UiScope.Subscribe(monitor.Recent, (_, _) => BuildRecent());
        }
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible) BuildRules(); // la soglia dei dischi può essere stata cambiata dalla pagina Dischi
            if (_monitor is null) return;
            _monitor.Watch(this, IsVisible);
            if (!IsVisible) return;
            Render();
            await _monitor.PollAsync();
        };
    }

    // ---------------- Aggiornamento ----------------

    private void Render()
    {
        if (_monitor is null)
        {
            _status.Text = "Sensori non disponibili.";
            return;
        }
        if (_monitor.Latest is not { } s)
        {
            _status.Text = _monitor.Error ?? "Lettura dei sensori…";
            return;
        }
        _banner.Visibility = s.DriverInstalled ? Visibility.Collapsed : Visibility.Visible;
        _status.Text = _monitor.Error ?? s.Error ?? $"{Counted.Of(s.Sensors.Count, "sensore", "sensori")} · aggiornato alle {s.Time.ToLocalTime():HH:mm:ss}";

        var temps = SensorGroups.Main(s.Sensors).Where(x => x.Kind == SensorGroups.Temperature).ToList();
        var cpu = temps.Where(x => SensorGroups.ComponentOf(x) == SensorGroups.Cpu).Select(x => x.Value).Max();
        var gpu = temps.Where(x => SensorGroups.ComponentOf(x) == SensorGroups.Gpu).Select(x => x.Value).Max();
        _cpu.Text = Temp(cpu);
        _gpu.Text = Temp(gpu);
        const string needsDriver = "serve il driver PawnIO: vedi l'avviso qui sopra";
        Why(_cpuNote, cpu is null, s.DriverInstalled ? "il processore non espone la temperatura" : needsDriver);
        Why(_gpuNote, gpu is null, "la scheda video non espone la temperatura", "Succede con molte schede integrate nel processore.");
        var hot = temps.MaxBy(x => x.Value);
        // Il nome da solo spesso non dice nulla ("Temperature"): si indica anche il componente e il suo modello.
        _hottest.Text = Temp(hot?.Value);
        _hottestName.Text = hot is null ? "" : $"{SensorGroups.ComponentOf(hot)} · {hot.Hardware} · {hot.Name}";
        _hottestName.ToolTip = _hottestName.Text;
        var fans = s.Sensors.Where(x => x.Kind == SensorGroups.Fan).ToList();
        _fans.Text = fans.Count == 0 ? "—" : $"{fans.Count(f => f.Value > 0)} di {fans.Count} {Counted.Word(fans.Count, "attiva", "attive")}";
        Why(_fansNote, fans.Count == 0, s.DriverInstalled ? "il PC non fa leggere le ventole" : needsDriver,
            s.DriverInstalled ? "Succede su molti portatili: la scheda madre non espone la velocità delle ventole." : null);

        // Le versioni precedenti potevano aver messo nel grafico una soglia ("Critical Temperature"): si toglie.
        var thresholds = SensorGroups.UniqueKeys(s.Sensors).Where(k => SensorGroups.IsThreshold(k.Sensor)).Select(k => k.Key).ToHashSet();
        if (_selected.RemoveAll(thresholds.Contains) > 0)
        {
            _settings.SensorChart = _selected.ToList();
            _settings.Save();
        }

        // Prima apertura: nel grafico vanno le temperature che rappresentano processore e scheda video.
        if (_selected.Count == 0) _selected.AddRange(SensorGroups.DefaultChart(s.Sensors));

        UpdateList(s.Sensors);
        UpdateChart();
    }

    /// <summary>Ricostruisce i gruppi solo se cambia l'elenco dei sensori; altrimenti aggiorna i valori sul posto.</summary>
    private void UpdateList(IReadOnlyList<SensorDto> sensors)
    {
        var byKind = _settings.SensorsByKind;
        string GroupOf(SensorDto x) => byKind ? Plural(x.Kind) : SensorGroups.ComponentOf(x);
        string SubGroupOf(SensorDto x) => byKind ? SensorGroups.ComponentOf(x) + " · " + x.Hardware : x.Hardware;

        var keyed = SensorGroups.UniqueKeys(sensors);
        var signature = (byKind ? "K|" : "C|") + string.Join("\n", keyed.Select(k => k.Key));
        if (signature != _signature)
        {
            _signature = signature;
            _groups.Children.Clear();
            _lines.Clear();
            _summaries.Clear();
            var order = byKind ? SensorGroups.KindOrder.Select(Plural).ToList() : SensorGroups.Order.ToList();
            foreach (var group in keyed.GroupBy(k => GroupOf(k.Sensor)).OrderBy(g => order.IndexOf(g.Key)))
            {
                var body = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
                var subGroups = group.GroupBy(k => SubGroupOf(k.Sensor)).ToList();
                foreach (var sub in subGroups)
                {
                    if (subGroups.Count > 1 || byKind)
                    {
                        var heading = Caption(sub.Key);
                        heading.HorizontalAlignment = HorizontalAlignment.Left;
                        heading.Margin = new Thickness(26, 6, 0, 2);
                        body.Children.Add(heading);
                    }
                    foreach (var (_, key) in sub.OrderBy(x => SensorGroups.KindOrder.ToList().IndexOf(x.Sensor.Kind)).ThenBy(x => x.Sensor.Name, StringComparer.CurrentCulture))
                    {
                        var line = new SensorLine(key, () => Toggle(key));
                        line.ContextMenu = new ContextMenu();
                        line.ContextMenuOpening += (_, e) =>
                        {
                            if (!FillColorMenu(line.ContextMenu, key)) e.Handled = true; // le soglie non vanno nel grafico
                        };
                        _lines[key] = line;
                        body.Children.Add(line);
                    }
                }

                var name = new TextBlock { Text = group.Key, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var summary = Caption("");
                summary.Margin = new Thickness(10, 0, 0, 0);
                _summaries[group.Key] = summary;
                var header = new StackPanel { Orientation = Orientation.Horizontal };
                header.Children.Add(name);
                header.Children.Add(summary);
                var expander = new Expander
                {
                    Header = header,
                    Content = body,
                    IsExpanded = !_settings.SensorCollapsed.Contains(group.Key),
                    Margin = new Thickness(0, 0, 0, 6),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                var groupName = group.Key;
                expander.Expanded += (_, _) => SetCollapsed(groupName, false);
                expander.Collapsed += (_, _) => SetCollapsed(groupName, true);
                _groups.Children.Add(expander);
            }
        }

        // Il triangolo rosso segue gli avvisi: solo le letture che rappresentano il componente (per un disco la Composite).
        var main = SensorGroups.Main(sensors).ToHashSet();
        foreach (var (sensor, key) in keyed)
        {
            if (!_lines.TryGetValue(key, out var line)) continue;
            line.Update(sensor, _selected.Contains(key) ? ColorOf(key) : null, main.Contains(sensor) && OverThreshold(sensor));
        }
        foreach (var group in sensors.GroupBy(GroupOf))
            if (_summaries.TryGetValue(group.Key, out var summary))
                summary.Text = Summary(group.ToList());
    }

    private static string Summary(List<SensorDto> sensors)
    {
        var parts = new List<string> { Counted.Of(sensors.Count, "sensore", "sensori") };
        var hottest = SensorGroups.Main(sensors).Where(x => x.Kind == SensorGroups.Temperature).Select(x => x.Value).Max();
        if (hottest is not null) parts.Add($"max {Temp(hottest)}");
        var fans = sensors.Where(x => x.Kind == SensorGroups.Fan).ToList();
        if (fans.Count > 0) parts.Add($"{fans.Count(f => f.Value > 0)} di {Counted.Of(fans.Count, "ventola attiva", "ventole attive")}");
        return string.Join(" · ", parts);
    }

    private bool OverThreshold(SensorDto sensor)
    {
        if (!SensorGroups.Plausible(sensor)) return false;
        var component = SensorGroups.ComponentOf(sensor);
        return _settings.SensorThresholds.Any(r =>
            r.Enabled && !r.Below && r.Value > 0 && r.Kind == sensor.Kind && r.Component == component && sensor.Value > r.Value);
    }

    private void UpdateChart()
    {
        if (_monitor?.Latest is not { } s) return;
        var byKey = SensorGroups.UniqueKeys(s.Sensors).ToDictionary(k => k.Key, k => k.Sensor);
        var shown = _selected.Where(byKey.ContainsKey).Select(k => (Key: k, Sensor: byKey[k])).ToList();
        var kind = shown.FirstOrDefault().Sensor?.Kind ?? SensorGroups.Temperature;
        var unit = SensorGroups.Unit(kind);
        var span = MetricChart.Span(_range);
        var series = new List<ChartSeries>();
        _legendKeys.Clear();
        var capacity = 2;
        foreach (var (key, sensor) in shown.Where(x => x.Sensor.Kind == kind))
        {
            if (_monitor.History(key)?.Range(_range) is not { } range) continue;
            capacity = range.Capacity;
            // Più sensori possono avere lo stesso nome (es. "Temperature" su dischi diversi): si aggiunge il componente.
            var name = shown.Count(x => x.Sensor.Name == sensor.Name) > 1 ? $"{sensor.Name} ({sensor.Hardware})" : sensor.Name;
            if (series.Any(x => x.Name == name)) name = $"{name} #{series.Count + 1}"; // la legenda distingue le serie per nome
            series.Add(ChartSeries.From(name, range, ColorOf(key)));
            _legendKeys[name] = key;
        }
        _chart.Format = v => SensorGroups.WithUnit(v.ToString("0", It), unit);
        _chart.Capacity = capacity;
        _chart.TimeSpanLabel = $"{span} fa";
        _chart.RangeSeconds = _range;
        _chart.StepSeconds = SampleSteps.For(_range);
        _chart.Series = series;
        _chart.InvalidateVisual();

        // Finché lo storico è più corto dell'intervallo la didascalia lo dice in breve («raccolti 4 min su 5 min»): la
        // frase lunga («ultimi 5 min · raccolti finora 4 min») finiva tagliata con i puntini proprio sull'unità, accanto
        // ai pulsanti dell'intervallo. Per esteso sta nel suggerimento.
        var collected = _monitor.SecondsCollected;
        var partial = shown.Count > 0 && collected < _range;
        var soFar = MetricChart.Span(Math.Max(1, collected));
        _chartCaption.Text = shown.Count == 0
            ? "scegli uno o più sensori dalla lista"
            : partial
                ? $"{Plural(kind).ToLower(It)} · raccolti {soFar} su {span}"
                : $"{Plural(kind).ToLower(It)} · ultimi {span}";
        _chartCaption.ToolTip = partial ? $"Il grafico copre gli ultimi {span}: finora ne sono stati raccolti {soFar}." : null;
    }

    // ---------------- Colori e tipo di grafico ----------------

    /// <summary>Colore del sensore nel grafico: quello scelto a mano, altrimenti quello della palette per la sua posizione.</summary>
    private Color ColorOf(string key)
    {
        if (_settings.SensorColors.TryGetValue(key, out var hex) && ColorMenu.Parse(hex) is { } custom) return custom;
        var colors = ThemeManager.Series;
        var index = _selected.IndexOf(key);
        return colors[Math.Max(0, index) % colors.Length];
    }

    /// <summary>Riempie il menu dei colori di un sensore; false se il sensore non può andare nel grafico (soglia).</summary>
    private bool FillColorMenu(ContextMenu menu, string key)
    {
        if (_monitor?.Latest is not { } s) return false;
        var sensor = SensorGroups.UniqueKeys(s.Sensors).FirstOrDefault(k => k.Key == key).Sensor;
        if (sensor is null || SensorGroups.IsThreshold(sensor)) return false;
        menu.Items.Clear();
        menu.Items.Add(MenuGrammar.Header($"Colore di «{sensor.Name}» nel grafico"));
        var custom = _settings.SensorColors.ContainsKey(key);
        foreach (var item in ColorMenu.Items(ColorOf(key), custom, c => SetColor(key, c), "Colore automatico"))
            menu.Items.Add(item);
        return true;
    }

    /// <summary>Salva il colore scelto (null = automatico). Un sensore che non è nel grafico ci viene aggiunto.</summary>
    private void SetColor(string key, Color? color)
    {
        if (color is { } c) _settings.SensorColors[key] = ColorMenu.ToHex(c);
        else _settings.SensorColors.Remove(key);
        _settings.Save();
        if (!_selected.Contains(key))
        {
            Toggle(key); // salva, aggiorna lista e grafico
            return;
        }
        if (_monitor?.Latest is { } s) UpdateList(s.Sensors);
        UpdateChart();
    }

    /// <summary>Tipo salvato; se manca o non è valido, linee (il grafico dal vivo nasce a linee).</summary>
    private static HistoryChartStyle ParseStyle(string? saved) =>
        Enum.TryParse<HistoryChartStyle>(saved, ignoreCase: true, out var style) && Enum.IsDefined(style) ? style : HistoryChartStyle.Line;

    // ---------------- Azioni ----------------

    /// <summary>Aggiunge o toglie un sensore dal grafico. Il grafico mostra un solo tipo per volta (°C, RPM o %).</summary>
    private void Toggle(string key)
    {
        if (_monitor?.Latest is not { } s) return;
        var byKey = SensorGroups.UniqueKeys(s.Sensors).ToDictionary(k => k.Key, k => k.Sensor);
        if (!byKey.TryGetValue(key, out var sensor)) return;
        if (SensorGroups.IsThreshold(sensor)) return; // una soglia fissa non ha storico da disegnare

        if (!_selected.Remove(key))
        {
            var current = _selected.Where(byKey.ContainsKey).Select(k => byKey[k].Kind).FirstOrDefault();
            if (current is not null && current != sensor.Kind) _selected.Clear(); // unità diversa: si riparte da questo sensore
            if (_selected.Count >= MaxSeries) _selected.RemoveAt(0);
            _selected.Add(key);
        }
        _settings.SensorChart = _selected.ToList();
        _settings.Save();
        UpdateList(s.Sensors);
        UpdateChart();
    }

    private void SetGrouping(bool byKind)
    {
        if (_settings.SensorsByKind == byKind) return;
        _settings.SensorsByKind = byKind;
        _settings.Save();
        if (_monitor?.Latest is { } s) UpdateList(s.Sensors);
    }

    private void SetCollapsed(string group, bool collapsed)
    {
        _settings.SensorCollapsed.Remove(group);
        if (collapsed) _settings.SensorCollapsed.Add(group);
        _settings.Save();
    }

    // ---------------- Soglie e avvisi ----------------

    private void BuildRules()
    {
        _rules.Children.Clear();
        foreach (var rule in _settings.SensorThresholds)
        {
            // Due pezzi che stanno in fila finché c'è posto: in un riquadro stretto (tre affiancati in «Personalizza»)
            // «per oltre … secondi» scende sulla riga sotto, sotto il nome della soglia, invece di uscire tagliato.
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            var what = new StackPanel { Orientation = Orientation.Horizontal };
            var howLong = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(24, 0, 0, 0) };
            var check = new CheckBox { IsChecked = rule.Enabled, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
            check.Click += (_, _) =>
            {
                rule.Enabled = check.IsChecked == true;
                _settings.Save();
            };
            what.Children.Add(check);
            what.Children.Add(new TextBlock { Text = rule.Label, MinWidth = 210, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var value = DiskTemperatureLimit.IsRule(rule) ? NumberBox(rule.Value, v => SetDiskLimit(rule, v)) : NumberBox(rule.Value, v => rule.Value = v);
            if (DiskTemperatureLimit.IsRule(rule))
                value.ToolTip = "Da 30 a 100 °C. È la stessa soglia di Dischi › «Temperatura: attenzione oltre».";
            what.Children.Add(value);
            what.Children.Add(new TextBlock { Text = rule.Unit, MinWidth = 30, VerticalAlignment = VerticalAlignment.Center });
            howLong.Children.Add(new TextBlock { Text = "per oltre", VerticalAlignment = VerticalAlignment.Center });
            howLong.Children.Add(NumberBox(rule.Seconds, v => rule.Seconds = (int)Math.Clamp(v, 0, 3600)));
            howLong.Children.Add(new TextBlock { Text = "secondi", VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(what);
            row.Children.Add(howLong);
            _rules.Children.Add(row);
        }
    }

    private void BuildRecent()
    {
        _recent.Children.Clear();
        if (_monitor is null || _monitor.Recent.Count == 0)
        {
            var none = Caption("Nessun avviso da quando l'app è aperta.");
            none.HorizontalAlignment = HorizontalAlignment.Left;
            _recent.Children.Add(none);
            return;
        }
        foreach (var alert in _monitor.Recent.Take(RecentShown))
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            var time = new Run(alert.TimeText + "  ");
            time.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
            text.Inlines.Add(time);
            text.Inlines.Add(new Run(alert.Title) { FontWeight = FontWeights.SemiBold });
            text.Inlines.Add(new Run("  " + alert.Text));
            _recent.Children.Add(text);
        }
        if (_monitor.Recent.Count > RecentShown)
        {
            var more = Caption($"{IntExt.Core.Counted.Of(_monitor.Recent.Count - RecentShown, "altro avviso", "altri avvisi")} nel centro avvisi (pulsante «Avvisi» in alto).");
            more.HorizontalAlignment = HorizontalAlignment.Left;
            _recent.Children.Add(more);
        }
    }

    /// <summary>
    /// La temperatura dei dischi ha una soglia sola, la stessa della pagina Dischi: un numero intero tra 30 e 100 °C.
    /// Un valore fuori misura (anche lo zero, che per le altre regole vuol dire «spenta») non viene preso e resta quello
    /// di prima: per spegnere l'avviso c'è la spunta. Così un numero scritto per sbaglio non fa scattare la salute dei dischi.
    /// </summary>
    private double SetDiskLimit(SensorThresholdRule rule, double typed)
    {
        if (!DiskTemperatureLimit.IsValid(typed)) return rule.Value;
        rule.Value = DiskTemperatureLimit.Whole(typed);
        DiskLimitChanged();
        return rule.Value;
    }

    /// <summary>Porta la soglia dei dischi nelle soglie della pagina Dischi e fa rivalutare subito la salute dei dischi.</summary>
    private void DiskLimitChanged()
    {
        var before = _settings.DiskThresholds;
        _settings.DiskThresholds = DiskTemperatureLimit.FromSensors(_settings.SensorThresholds, before);
        if (_settings.DiskThresholds != before) (Application.Current as App)?.Disks?.Check();
    }

    /// <summary>Una casella per un numero. <paramref name="set"/> salva il valore e restituisce quello rimasto davvero.</summary>
    private TextBox NumberBox(double value, Func<double, double> set)
    {
        var box = new TextBox
        {
            Text = value.ToString("0.##", It),
            Width = 66,
            MinHeight = 30,
            Margin = new Thickness(8, 0, 8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Right,
        };
        void Commit()
        {
            if (double.TryParse(box.Text.Replace('.', ','), NumberStyles.Float, It, out var v) && v >= 0)
            {
                value = set(v);
                _settings.Save();
                if (_monitor?.Latest is { } s) UpdateList(s.Sensors);
            }
            box.Text = value.ToString("0.##", It);
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        return box;
    }

    // ---------------- Elementi ----------------

    private static string Temp(float? v) => DisplayUnits.Temp(v);

    private static string Plural(string kind) => kind switch
    {
        SensorGroups.Temperature => "Temperature",
        SensorGroups.Fan => "Ventole",
        _ => "Controllo ventole",
    };

    private static RadioButton Segment(string text, bool isChecked, Action onChecked)
    {
        var button = new RadioButton { Content = text, GroupName = "sensorGrouping", IsChecked = isChecked };
        button.SetResourceReference(StyleProperty, "Segment");
        button.Checked += (_, _) => onChecked();
        return button;
    }

    private static void AddHeader(Grid grid, int column, string text, HorizontalAlignment alignment)
    {
        var t = Caption(text);
        t.HorizontalAlignment = alignment;
        Grid.SetColumn(t, column);
        grid.Children.Add(t);
    }

    private static void Place(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    /// <summary>DockPanel con gli elementi "docked" in alto e l'ultimo (fill) che riempie il resto.</summary>
    private static DockPanel Stack(Dock dock, UIElement fill, params UIElement[] docked)
    {
        var panel = new DockPanel();
        foreach (var d in docked)
        {
            DockPanel.SetDock(d, dock);
            panel.Children.Add(d);
        }
        panel.Children.Add(fill);
        return panel;
    }

    private static Border Card(UIElement child)
    {
        var card = new Border { Child = child };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }

    private static TextBlock Title(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(StyleProperty, "CardTitle");
        return t;
    }

    private static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(StyleProperty, "Caption");
        return t;
    }

    private static TextBlock Big()
    {
        var t = new TextBlock { Text = "—", TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(StyleProperty, "BigValue");
        return t;
    }

    /// <summary>Scrive sotto un numero che manca il motivo, e lo toglie quando il numero c'è.</summary>
    private static void Why(TextBlock note, bool missing, string reason, string? more = null)
    {
        note.Text = missing ? reason : "";
        note.ToolTip = missing ? (more is null ? reason : reason + ". " + more) : null;
    }

    private static Border Kpi(string label, TextBlock value, bool last = false, TextBlock? detail = null)
    {
        var caption = Caption(label);
        caption.HorizontalAlignment = HorizontalAlignment.Left;
        var panel = new StackPanel();
        panel.Children.Add(caption);
        panel.Children.Add(value);
        if (detail is not null)
        {
            detail.HorizontalAlignment = HorizontalAlignment.Left;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(detail);
        }
        var b = Card(panel);
        b.Margin = new Thickness(0, 0, last ? 0 : 12, 0);
        return b;
    }

    /// <summary>Una riga della lista: pallino del colore nel grafico, nome, valore, minimo e massimo.</summary>
    private sealed class SensorLine : Border
    {
        private readonly Rectangle _swatch = new() { Width = 10, Height = 10, RadiusX = 3, RadiusY = 3, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _value = new() { FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _min = Caption("");
        private readonly TextBlock _max = Caption("");

        public string Key { get; }

        public SensorLine(string key, Action clicked)
        {
            Key = key;
            var grid = Layout();
            Grid.SetColumn(_name, 1);
            Grid.SetColumn(_value, 2);
            Grid.SetColumn(_min, 3);
            Grid.SetColumn(_max, 4);
            _min.HorizontalAlignment = _max.HorizontalAlignment = HorizontalAlignment.Right;
            grid.Children.Add(_swatch);
            grid.Children.Add(_name);
            grid.Children.Add(_value);
            grid.Children.Add(_min);
            grid.Children.Add(_max);
            Child = grid;
            Padding = new Thickness(26, 5, 14, 5);
            CornerRadius = new CornerRadius(6);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => SetResourceReference(BackgroundProperty, "AppSelectedBrush");
            MouseLeave += (_, _) => Background = Brushes.Transparent;
            MouseLeftButtonUp += (_, _) => clicked();
        }

        /// <summary>Colonne condivise da righe e intestazione: pallino, nome, valore, minimo, massimo.</summary>
        public static Grid Layout()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            return grid;
        }

        public void Update(SensorDto sensor, Color? chartColor, bool over)
        {
            var threshold = SensorGroups.IsThreshold(sensor);
            var margin = SensorGroups.IsMargin(sensor);
            _name.Text = threshold ? sensor.Name + " · soglia" : margin ? sensor.Name + " · margine" : sensor.Name;
            ToolTip = threshold
                ? $"{sensor.Hardware} · limite fissato dal produttore, non è una lettura: non conta come temperatura del componente"
                : (margin ? $"{sensor.Hardware} · gradi che mancano al limite del processore: più è alto, più è fresco, e non conta come temperatura" : $"{sensor.Hardware} · {sensor.Kind}") + (chartColor is null ? " · clic per aggiungerlo al grafico" : " · clic per toglierlo dal grafico") + " · tasto destro per il colore";
            Cursor = threshold ? Cursors.Arrow : Cursors.Hand;
            _value.Text = (over ? "▲ " : "") + Format(sensor, sensor.Value);
            if (over) _value.Foreground = AlertBrush;
            else if (threshold || margin) _value.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            else _value.ClearValue(TextBlock.ForegroundProperty);
            _min.Text = threshold ? "" : Format(sensor, sensor.Min);
            _max.Text = threshold ? "" : Format(sensor, sensor.Max);
            if (threshold)
            {
                _swatch.Fill = Brushes.Transparent;
                _swatch.Stroke = null;
                return;
            }
            if (chartColor is { } c)
            {
                _swatch.Fill = ChartShapes.Solid(c);
                _swatch.Stroke = null;
            }
            else
            {
                // Il bordo del quadratino vuoto col colore della griglia quasi non si vedeva: è una casella da spuntare.
                _swatch.Fill = Brushes.Transparent;
                _swatch.SetResourceReference(Shape.StrokeProperty, "TextFillColorTertiaryBrush");
                _swatch.StrokeThickness = 1.5;
            }
        }

        private static string Format(SensorDto sensor, float? v) => v is not { } x ? "—" : sensor.Kind switch
        {
            SensorGroups.Temperature => DisplayUnits.Temp(x, "0.0"),
            SensorGroups.Fan => x.ToString("0", It) + " RPM",
            _ => x.ToString("0", It) + "%",
        };
    }
}
