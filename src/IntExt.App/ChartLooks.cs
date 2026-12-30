using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using IntExt.Core.Charts;

namespace IntExt.App;

/// <summary>
/// Personalizzazione dei grafici col tasto destro. Ogni grafico ha una chiave (es. "system.cpu"): il suo aspetto
/// (<see cref="ChartLook"/>) sta in UiSettings.Charts, i colori delle serie in UiSettings.ChartColors. Ogni scelta
/// si salva subito e resta finché non la si cambia.
/// </summary>
public static class ChartLooks
{
    private static readonly ChartLook Empty = new();

    /// <summary>Nomi dei grafici, per il titolo del loro menu (chiave → testo).</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["traffic.total"] = L.T("chart-looks.total-traffic"),
        ["traffic.connections"] = L.T("chart-looks.active-connections"),
        ["traffic.programs"] = L.T("chart-looks.traffic-by-program"),
        ["traffic.top"] = L.T("chart-looks.busiest-programs"),
        ["traffic.blocked"] = L.T("chart-looks.blocked-attempts"),
        ["system.cpu"] = "CPU",
        ["system.memory"] = L.T("chart-looks.memory"),
        ["system.disk"] = L.T("chart-looks.disk"),
        ["system.net"] = L.T("chart-looks.network"),
        ["system.gpu"] = "GPU",
        ["components.cpu"] = L.T("chart-looks.processor"),
        ["components.npu"] = "NPU",
        ["components.gpu"] = L.T("chart-looks.gpu-resources-gpu"),
        ["components.gpumem"] = L.T("chart-looks.gpu-memory"),
        ["components.cpufreq"] = L.T("chart-looks.processor-frequency"),
        ["components.cputemp"] = L.T("chart-looks.processor-temperatures"),
        ["components.gpusensors"] = L.T("chart-looks.gpu-sensors"),
        ["system.temps"] = L.T("chart-looks.temperatures"),
        ["system.fans"] = L.T("chart-looks.fans"),
        ["system.power"] = L.T("chart-looks.estimated-power"),
        ["apps.cpu"] = L.T("chart-looks.cpu-by-app"),
        ["apps.memory"] = L.T("chart-looks.memory-by-app"),
        ["apps.disk"] = L.T("chart-looks.disk-by-app"),
        ["apps.net"] = L.T("chart-looks.network-by-app"),
        ["nethistory"] = L.T("chart-looks.network-history"),
        ["syshistory.cpu"] = L.T("chart-looks.cpu-history"),
        ["syshistory.memory"] = L.T("chart-looks.memory-history"),
        ["syshistory.disk"] = L.T("chart-looks.disk-history"),
        ["syshistory.net"] = L.T("chart-looks.network-history-2"),
        ["syshistory.power"] = L.T("chart-looks.power-history"),
        ["syshistory.writes"] = L.T("chart-looks.disk-write-history"),
        ["syshistory.gpu"] = L.T("chart-looks.gpu-history"),
        ["sensors"] = L.T("chart-looks.sensor-trend"),
        ["details.connection"] = L.T("chart-looks.connection-window"),
        ["details.program"] = L.T("chart-looks.program-window"),
        ["details.destination"] = L.T("chart-looks.destination-window"),
        ["disks.donut"] = L.T("chart-looks.space-ring"),
        ["netops.ping"] = L.T("chart-looks.ping-response-time"),
        ["netops.history"] = L.T("chart-looks.ping-test-history"),
        ["netops.latency"] = L.T("chart-looks.log-latency-history"),
        ["netops.loss"] = L.T("chart-looks.log-packets-lost"),
        ["netops.throughput"] = L.T("chart-looks.throughput-speed-during-test"),
        ["netops.throughputHistory"] = L.T("chart-looks.throughput-test-history"),
    };

    /// <summary>Un aspetto o un colore è cambiato: i grafici a schermo si ridisegnano.</summary>
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    /// <summary>Ridisegna tutti i grafici a schermo (per esempio dopo un cambio dello spessore globale).</summary>
    public static void RedrawAll() => ChangedEvent.Handlers?.Invoke();

    /// <summary>Aspetto del grafico (mai null; senza chiave o senza scelte = quello iniziale).</summary>
    public static ChartLook Of(string? key) =>
        key is not null && UiSettings.Current?.Charts.TryGetValue(key, out var look) == true && look is not null ? look : Empty;

    /// <summary>Cambia l'aspetto del grafico, salva e lo ridisegna.</summary>
    public static void Change(string key, Action<ChartLook> change)
    {
        if (UiSettings.Current is not { } settings) return;
        if (!settings.Charts.TryGetValue(key, out var look) || look is null) look = new ChartLook();
        change(look);
        if (look.IsDefault) settings.Charts.Remove(key);
        else settings.Charts[key] = look;
        settings.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Tipo scelto col tasto destro, se c'è.</summary>
    public static HistoryChartStyle? Style(string? key) =>
        Enum.TryParse<HistoryChartStyle>(Of(key).Style, ignoreCase: true, out var s) && Enum.IsDefined(s) ? s : null;

    /// <summary>I pulsanti della pagina (Linee, Aree, Colonne) valgono per tutti: tolgono le scelte fatte grafico per grafico.</summary>
    public static void ClearStyle(params string[] keys)
    {
        if (UiSettings.Current is not { } settings) return;
        var changed = false;
        foreach (var key in keys)
            if (settings.Charts.TryGetValue(key, out var look) && look?.Style is not null)
            {
                look.Style = null;
                if (look.IsDefault) settings.Charts.Remove(key);
                changed = true;
            }
        if (!changed) return;
        settings.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    private static string ColorKey(string scope, string series) => scope + "|" + L.SavedName(series);

    /// <summary>Colore della serie scelto a mano, se c'è.</summary>
    public static Color? CustomColor(string? scope, string series) =>
        scope is not null && UiSettings.Current?.ChartColors.TryGetValue(ColorKey(scope, series), out var hex) == true
            ? ColorMenu.Parse(hex) : null;

    /// <summary>Colore della serie: quello scelto a mano, altrimenti <paramref name="fallback"/>.</summary>
    public static Color ColorOf(string? scope, string series, Color fallback) => CustomColor(scope, series) ?? fallback;

    /// <summary>Salva il colore di una serie (null = torna a quello automatico).</summary>
    public static void SetColor(string scope, string series, Color? color)
    {
        if (UiSettings.Current is not { } settings) return;
        if (color is { } c) settings.ChartColors[ColorKey(scope, series)] = ColorMenu.ToHex(c);
        else settings.ChartColors.Remove(ColorKey(scope, series));
        settings.Save();
        ChangedEvent.Handlers?.Invoke();
    }

    /// <summary>Iscrive l'elemento ai cambi di aspetto solo mentre è a schermo.</summary>
    public static void Track(FrameworkElement chart)
    {
        void Redraw() => chart.InvalidateVisual();
        chart.Loaded += (_, _) => { Changed -= Redraw; Changed += Redraw; };
        chart.Unloaded += (_, _) => Changed -= Redraw;
    }
}

/// <summary>Cosa offre il menu del tasto destro di un grafico.</summary>
public sealed class ChartMenuSpec
{
    /// <summary>Chiave del grafico: con questa si salva il suo aspetto.</summary>
    public required string Key { get; init; }

    /// <summary>Serie del grafico con il colore che hanno adesso.</summary>
    public IReadOnlyList<(string Name, Color Color)> Series { get; init; } = [];

    /// <summary>Gruppo dei colori (di norma la chiave; es. "apps" per avere lo stesso colore di un'app in tutti i suoi grafici).</summary>
    public string? ColorScope { get; init; }

    /// <summary>Colori gestiti dalla pagina (es. sensori, misure della palette): voci di menu per una serie, o null.</summary>
    public Func<string, (Color Current, bool Custom, Action<Color?> Set, string ResetLabel)?>? ColorSource { get; init; }

    public bool Colors { get; init; } = true;
    public bool Hide { get; init; } = true;

    /// <summary>Serie che si possono nascondere (null = tutte).</summary>
    public IReadOnlyList<string>? Hideable { get; init; }
    public bool Styles { get; init; } = true;

    /// <summary>Tipo usato quando non c'è una scelta del grafico (per segnare la voce attuale).</summary>
    public HistoryChartStyle PageStyle { get; init; } = HistoryChartStyle.Line;

    /// <summary>True se nella pagina ci sono già i pulsanti Linee/Aree/Colonne (la voce "Come nella pagina" ha senso).</summary>
    public bool PageHasStyleButtons { get; init; }

    public bool AveragePeak { get; init; } = true;
    public bool Grid { get; init; } = true;
    public bool Legend { get; init; }
    public bool Values { get; init; }

    /// <summary>Voce «Asse verticale» (da zero, stretto sui dati, manuale): solo i grafici che la sanno disegnare.</summary>
    public bool Axis { get; init; }

    /// <summary>False = niente «Manuale…» (es. grafici in byte, dove scrivere i numeri a mano sarebbe scomodo).</summary>
    public bool AxisManual { get; init; } = true;

    /// <summary>Asse mostrato adesso (per riempire la finestra «Manuale…»).</summary>
    public Func<(double Min, double Max)>? CurrentAxis { get; init; }

    /// <summary>Unità dei valori da scrivere in «Manuale…» (es. "ms").</summary>
    public string AxisUnit { get; init; } = "";

    /// <summary>
    /// Grafico di prove nel tempo (latenza storica, 1.0.1): in «Mostra» anche fascia minimo–massimo, linea di tendenza e
    /// periodo intero (asse del tempo su tutto il periodo invece che solo dove ci sono prove).
    /// </summary>
    public bool Probes { get; init; }
}

/// <summary>
/// Il menu del tasto destro dei grafici, costruito a ogni apertura da un <see cref="ChartMenuSpec"/>. Parla solo del
/// grafico: colori, serie, tipo, «Mostra», asse e «Ripristina il grafico». Quello che vale per tutta l'app (spessore delle
/// linee, periodi degli storici, unità) si sceglie in Impostazioni; la disposizione dei riquadri in «Personalizza».
/// </summary>
public static class ChartMenu
{
    /// <summary>Voce che riporta il grafico com'era all'inizio.</summary>
    public static string ResetHeader => L.T("chart-looks.reset-chart");

    /// <summary>Dà al grafico il suo menu; <paramref name="spec"/> null = nessun menu (es. grafico vuoto).</summary>
    public static void Attach(FrameworkElement chart, Func<ChartMenuSpec?> spec)
    {
        chart.ContextMenu = new ContextMenu();
        chart.ContextMenuOpening += (_, e) =>
        {
            if (spec() is not { } s) { e.Handled = true; return; }
            chart.ContextMenu.Items.Clear();
            Fill(chart.ContextMenu, s);
            MenuGrammar.Normalize(chart.ContextMenu);
        };
    }

    /// <summary>Aggiunge le voci del grafico a un menu (anche dopo voci della pagina, come i colori di una scheda).</summary>
    public static void Fill(ItemsControl menu, ChartMenuSpec spec)
    {
        var look = ChartLooks.Of(spec.Key);
        var scope = spec.ColorScope ?? spec.Key;
        var title = ChartLooks.Names.TryGetValue(spec.Key, out var name) ? name : L.T("chart-looks.chart");
        menu.Items.Add(MenuGrammar.Header(L.T("chart-looks.chart-2", title)));
        var firstOwn = menu.Items.Count;

        if (spec.Colors && spec.Series.Count > 0)
        {
            if (spec.Series.Count == 1)
            {
                var root = new MenuItem { Header = L.T("chart-looks.colour"), Icon = ColorMenu.Swatch(spec.Series[0].Color) };
                AddColorItems(root, spec, scope, spec.Series[0]);
                menu.Items.Add(root);
            }
            else
            {
                var root = new MenuItem { Header = L.T("chart-looks.colours") };
                foreach (var s in spec.Series.Take(16))
                {
                    var sub = new MenuItem { Header = s.Name, Icon = ColorMenu.Swatch(s.Color) };
                    AddColorItems(sub, spec, scope, s);
                    root.Items.Add(sub);
                }
                menu.Items.Add(root);
            }
        }

        var hideable = spec.Series.Where(s => spec.Hideable?.Contains(s.Name) ?? true).ToList();
        if (spec.Hide && spec.Series.Count > 1 && hideable.Count > 0)
        {
            var root = new MenuItem { Header = L.T("chart-looks.series-shown") };
            var names = spec.Series.Select(s => s.Name).ToList();
            foreach (var s in hideable.Take(16))
            {
                var item = new MenuItem { Header = s.Name, IsCheckable = true, IsChecked = !look.IsHidden(s.Name), StaysOpenOnClick = true };
                item.Click += (_, _) =>
                {
                    var show = item.IsChecked;
                    ChartLooks.Change(spec.Key, l =>
                    {
                        if (!l.SetHidden(s.Name, !show, names)) item.IsChecked = !l.IsHidden(s.Name);
                    });
                };
                root.Items.Add(item);
            }
            if (look.Hidden.Count > 0)
            {
                root.Items.Add(new Separator());
                var all = new MenuItem { Header = L.T("chart-looks.show-all") };
                all.Click += (_, _) => ChartLooks.Change(spec.Key, l => l.Hidden.Clear());
                root.Items.Add(all);
            }
            menu.Items.Add(root);
        }

        if (spec.Styles)
        {
            var root = new MenuItem { Header = L.T("chart-looks.chart-type") };
            var chosen = ChartLooks.Style(spec.Key);
            var current = chosen ?? spec.PageStyle;
            foreach (var (style, label) in new[] { (HistoryChartStyle.Line, L.T("chart-looks.lines")), (HistoryChartStyle.Area, L.T("chart-looks.areas")), (HistoryChartStyle.Bars, L.T("chart-looks.columns")) })
            {
                var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = current == style };
                item.Click += (_, _) => ChartLooks.Change(spec.Key, l => l.Style = style.ToString());
                root.Items.Add(item);
            }
            root.Items.Add(new Separator());
            var page = new MenuItem
            {
                Header = spec.PageHasStyleButtons ? L.T("chart-looks.same-as-page-buttons") : L.T("chart-looks.original-type"),
                IsEnabled = chosen is not null,
            };
            page.Click += (_, _) => ChartLooks.Change(spec.Key, l => l.Style = null);
            root.Items.Add(page);
            menu.Items.Add(root);
        }

        if (spec.AveragePeak || spec.Grid || spec.Legend || spec.Values)
        {
            var root = new MenuItem { Header = L.T("chart-looks.show") };
            if (spec.AveragePeak)
            {
                root.Items.Add(Check(L.T("chart-looks.average-line"), look.Average, v => ChartLooks.Change(spec.Key, l => l.Average = v)));
                root.Items.Add(Check(L.T("chart-looks.peak-line"), look.Peak, v => ChartLooks.Change(spec.Key, l => l.Peak = v)));
            }
            if (spec.Grid) root.Items.Add(Check(L.T("chart-looks.grid"), !look.HideGrid, v => ChartLooks.Change(spec.Key, l => l.HideGrid = !v)));
            if (spec.Legend) root.Items.Add(Check(L.T("chart-looks.legend"), !look.HideLegend, v => ChartLooks.Change(spec.Key, l => l.HideLegend = !v)));
            if (spec.Values) root.Items.Add(Check(L.T("chart-looks.values-next-to-bars"), !look.HideValues, v => ChartLooks.Change(spec.Key, l => l.HideValues = !v)));
            if (spec.Probes)
            {
                root.Items.Add(new Separator());
                root.Items.Add(Check(L.T("chart-looks.lowest-peak-band"), !look.HideRange, v => ChartLooks.Change(spec.Key, l => l.HideRange = !v)));
                root.Items.Add(Check(L.T("chart-looks.trend-line"), !look.HideTrend, v => ChartLooks.Change(spec.Key, l => l.HideTrend = !v)));
                root.Items.Add(Check(L.T("chart-looks.whole-period"), look.FullPeriod, v => ChartLooks.Change(spec.Key, l => l.FullPeriod = v)));
            }
            menu.Items.Add(root);
        }

        if (spec.Axis)
        {
            var root = new MenuItem { Header = L.T("chart-looks.vertical-axis") };
            root.Items.Add(Radio(L.T("chart-looks.from-zero-automatic"), look.Axis is null, () => ChartLooks.Change(spec.Key, l => l.Axis = null)));
            root.Items.Add(Radio(L.T("chart-looks.fit-to-data"), look.Axis == ChartAxis.Fit, () => ChartLooks.Change(spec.Key, l => l.Axis = ChartAxis.Fit),
                L.T("chart-looks.minimum-and-maximum-follow-values-shown")));
            if (spec.AxisManual)
            {
                var manual = Radio(L.T("chart-looks.manual"), look.Axis == ChartAxis.Manual, () => AskManualAxis(menu, spec));
                manual.IsCheckable = false;
                manual.IsChecked = look.Axis == ChartAxis.Manual;
                root.Items.Add(manual);
            }
            root.Items.Add(new Separator());
            root.Items.Add(new MenuItem { Header = L.T("chart-looks.ctrl-wheel-on-chart-vertical-zoom"), IsEnabled = false });
            menu.Items.Add(root);
        }

        // Il terzo livello di ripristino, quello del singolo oggetto: tipo, serie, linee, griglia e asse tornano com'erano.
        // I colori hanno la loro voce («Colore automatico») nel sottomenu dei colori.
        var reset = new MenuItem { Header = ResetHeader, IsEnabled = !look.IsDefault };
        reset.Click += (_, _) => ChartLooks.Change(spec.Key, l =>
        {
            var fresh = new ChartLook();
            l.Style = fresh.Style;
            l.Hidden.Clear();
            l.Average = l.Peak = l.HideGrid = l.HideLegend = l.HideValues = false;
            l.HideRange = l.HideTrend = l.FullPeriod = false;
            l.Axis = null;
            l.AxisMin = l.AxisMax = null;
        });
        menu.Items.Add(reset);

        // Tutte le voci del grafico stanno nella fascia "Aspetto di questo elemento": sotto resta solo la riga della pagina.
        for (var i = firstOwn; i < menu.Items.Count; i++)
            if (menu.Items[i] is MenuItem item) item.In(MenuBand.Look);
    }

    private static void AddColorItems(MenuItem root, ChartMenuSpec spec, string scope, (string Name, Color Color) s)
    {
        if (spec.ColorSource?.Invoke(s.Name) is { } source)
        {
            foreach (var item in ColorMenu.Items(source.Current, source.Custom, source.Set, source.ResetLabel)) root.Items.Add(item);
            return;
        }
        var custom = ChartLooks.CustomColor(scope, s.Name) is not null;
        foreach (var item in ColorMenu.Items(s.Color, custom, c => ChartLooks.SetColor(scope, s.Name, c), L.T("chart-looks.automatic-colour")))
            root.Items.Add(item);
    }

    private static MenuItem Radio(string header, bool value, Action pick, string? tip = null)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = value, ToolTip = tip };
        item.Click += (_, _) => pick();
        return item;
    }

    /// <summary>Finestrella con minimo e massimo dell'asse, nell'unità del grafico; OK salva la scelta «Manuale».</summary>
    private static void AskManualAxis(ItemsControl menu, ChartMenuSpec spec)
    {
        var owner = (menu as ContextMenu)?.PlacementTarget is DependencyObject target ? Window.GetWindow(target) : null;
        owner ??= Application.Current?.MainWindow;
        var look = ChartLooks.Of(spec.Key);
        var now = spec.CurrentAxis?.Invoke() ?? (0, 100);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        string Text(double v) => v.ToString("0.###", culture);
        var unit = spec.AxisUnit.Length > 0 ? $" ({spec.AxisUnit})" : "";
        var minBox = new TextBox { Text = Text(look.AxisMin ?? now.Min), Width = 110 };
        var maxBox = new TextBox { Text = Text(look.AxisMax ?? now.Max), Width = 110 };
        var error = new TextBlock { Foreground = UiParts.AlertBrush, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap };
        var dialog = new Window
        {
            Owner = owner, Icon = owner?.Icon, Title = L.T("chart-looks.vertical-axis"), Width = 380, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "AppPageBrush");
        double? Parse(TextBox box) => double.TryParse(box.Text.Trim(), System.Globalization.NumberStyles.Float, culture, out var v)
                                      && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
        var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(16, 4, 16, 4) };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) =>
        {
            if (Parse(minBox) is not { } lo || Parse(maxBox) is not { } hi) { error.Text = L.T("chart-looks.type-two-numbers"); return; }
            if (hi <= lo) { error.Text = L.T("chart-looks.maximum-must-be-greater-than-minimum"); return; }
            ChartLooks.Change(spec.Key, l => { l.Axis = ChartAxis.Manual; l.AxisMin = lo; l.AxisMax = hi; });
            dialog.DialogResult = true;
        };
        var cancel = new Button { Content = L.T("chart-looks.cancel"), IsCancel = true, Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        grid.RowDefinitions.Add(new RowDefinition());
        void Row(int r, string label, TextBox box)
        {
            var t = new TextBlock { Text = label + unit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            Grid.SetRow(t, r);
            Grid.SetRow(box, r);
            Grid.SetColumn(box, 1);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(t);
            grid.Children.Add(box);
        }
        Row(0, L.T("chart-looks.minimum"), minBox);
        Row(2, L.T("chart-looks.maximum"), maxBox);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(22, 16, 22, 20) };
        panel.Children.Add(new TextBlock
        {
            Text = L.T("chart-looks.values-outside-range-are-still-drawn"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Opacity = 0.8,
        });
        panel.Children.Add(grid);
        panel.Children.Add(error);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { minBox.Focus(); minBox.SelectAll(); };
        dialog.ShowDialog();
    }

    private static MenuItem Check(string header, bool value, Action<bool> set)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = value };
        item.Click += (_, _) => set(item.IsChecked);
        return item;
    }
}

/// <summary>Disegno delle linee della media e del picco, uguale in tutti i grafici.</summary>
internal static class ChartGuides
{
    /// <summary>Linea orizzontale tratteggiata (media) o punteggiata (picco) del colore della serie, con l'etichetta a destra.</summary>
    public static void Draw(FrameworkElement chart, DrawingContext dc, Rect plot, ChartLook look, Color color, IEnumerable<double> values,
        Func<double, double> y, Func<double, string> format, bool label)
    {
        if (!look.Average && !look.Peak) return;
        if (ChartLook.Stats(values) is not { } stats) return;
        void Line(double v, double[] dashes, string name)
        {
            var py = Math.Clamp(y(v), plot.Top, plot.Bottom);
            var pen = new Pen(ChartShapes.Solid(Color.FromArgb(0xC0, color.R, color.G, color.B)), 1.2) { DashStyle = new DashStyle(dashes, 0) };
            pen.Freeze();
            dc.DrawLine(pen, new Point(plot.Left, py), new Point(plot.Right, py));
            if (!label) return;
            var t = ChartText.Make(chart, $"{name} {format(v)}", 10, ChartShapes.Solid(color));
            dc.DrawText(t, new Point(Math.Max(plot.Left, plot.Right - t.Width - 2), Math.Max(plot.Top, py - t.Height - 1)));
        }
        if (look.Average) Line(stats.Average, [6, 4], "media");
        if (look.Peak) Line(stats.Peak, [1, 3], L.T("chart-looks.peak"));
    }
}
