using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Lan;
using IntExt.Core.NetOps;
using IntExt.Core.Sensors;
using IntExt.Windows.NetOps;

namespace IntExt.App;

/// <summary>Contenuto di un riquadro di La mia pagina: titolo, pagina d'origine, aggiornamento e voci proprie del menu.</summary>
public abstract class MyTile : IDisposable
{
    protected MyTile(MyWidget widget) => Widget = widget;

    public MyWidget Widget { get; }

    /// <summary>Titolo del riquadro e da dove vengono i dati.</summary>
    public abstract string Title { get; }
    public abstract string From { get; }

    /// <summary>
    /// Nome del riquadro dove un nome serve sempre (lista dei riquadri tolti, voci di menu, lettori di schermo): il titolo,
    /// oppure un nome breve se il titolo è vuoto.
    /// </summary>
    public string Name => !string.IsNullOrWhiteSpace(Title) ? Title : MyPage.ShortName(Widget) is { Length: > 0 } brief ? brief : L.T("my-page-widgets.card");

    /// <summary>Scheda da aprire col doppio clic (null = nessuna).</summary>
    public virtual string? Nav => null;

    public abstract FrameworkElement Body { get; }

    /// <summary>Aggiorna i valori (ogni secondo mentre la pagina si vede).</summary>
    public abstract void Refresh();

    /// <summary>Voci proprie del riquadro nel menu del tasto destro (intervallo, linee, ripetizione…).</summary>
    public virtual void FillMenu(ContextMenu menu) { }

    public virtual void Dispose() => GC.SuppressFinalize(this);

    /// <summary>La pagina riempie il menu completo del riquadro (anche col tasto destro sopra il grafico).</summary>
    public event Action<ContextMenu>? MenuRequested;

    /// <summary>
    /// Il grafico ha già un menu suo (vuoto senza LookKey, che chiude il clic): qui ci si mettono le voci del riquadro,
    /// così il tasto destro sopra il grafico dà lo stesso menu del pulsante ⋯.
    /// </summary>
    protected void HookMenu(FrameworkElement chart) =>
        chart.AddHandler(FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler((_, e) =>
        {
            e.Handled = false;
            chart.ContextMenu ??= new ContextMenu();
            chart.ContextMenu.Items.Clear();
            MenuRequested?.Invoke(chart.ContextMenu);
            MenuGrammar.Normalize(chart.ContextMenu);
        }), true);

    /// <summary>Intervalli dei grafici dei riquadri: gli stessi di Sistema · Risorse (60 s … 24 h).</summary>
    public static IReadOnlyList<int> Ranges => SystemView.Ranges;

    /// <summary>Sottomenu "Intervallo" con la scelta attuale spuntata; la scelta si salva nel riquadro.</summary>
    protected static MenuItem RangeMenu(int current, Action<int> set)
    {
        var range = MenuGrammar.Sub(L.T("my-page-widgets.interval"), MenuBand.Look);
        foreach (var seconds in Ranges)
            range.Items.Add(MenuGrammar.Check(seconds == 60 ? L.T("my-page-widgets.last-60-seconds-live") : L.T("my-page-widgets.last", MetricChart.Span(seconds)),
                current == seconds, _ => { set(seconds); MyPage.Save(); }));
        return range;
    }

    /// <summary>Sottomenu "Intervallo di tutti i riquadri" della pagina (spuntato se tutti hanno già lo stesso).</summary>
    public static MenuItem AllRangesMenu(MyPageSet page)
    {
        var all = MenuGrammar.Sub(L.T("my-page-widgets.interval-for-all-cards"), MenuBand.Look);
        var common = MyPage.CommonRange(page);
        foreach (var seconds in Ranges)
            all.Items.Add(MenuGrammar.Check(seconds == 60 ? L.T("my-page-widgets.last-60-seconds-live") : L.T("my-page-widgets.last", MetricChart.Span(seconds)),
                common == seconds, _ => MyPage.SetAllRanges(page, seconds)));
        all.IsEnabled = page.Widgets.Any(w => w.Kind is "chart" or "value");
        all.ToolTip = L.T("my-page-widgets.same-interval-for-every-chart-on");
        return all;
    }

    /// <summary>Come scrivere i valori di una linea secondo la sua unità (etichette degli assi e dettaglio).</summary>
    protected static Func<double, string> FormatOf(SeriesUnit unit) => unit switch
    {
        SeriesUnit.Percent => v => $"{v:0}%",
        SeriesUnit.Rate => v => ByteFormat.Rate(v),
        SeriesUnit.Temperature => v => DisplayUnits.Temp(v),
        SeriesUnit.Rpm => v => $"{v:0} RPM",
        SeriesUnit.Watt => v => $"{v:0} W",
        _ => v => v.ToString("0", CultureInfo.CurrentCulture),
    };

    /// <summary>Il riquadro giusto per questo elemento, o null se non esiste più.</summary>
    public static MyTile? Create(MyWidget w) => w.Kind switch
    {
        "value" => MyPage.Resolve(w.Ref) is { } source ? new ValueTile(w, source) : null,
        "overview" => w.Ref is "net" or "sys" or "sentinel" or "lan" or "wifi" ? new OverviewTile(w) : null,
        "chart" => new ChartTile(w),
        "ping" => new PingTile(w),
        _ => null,
    };

    protected static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    protected static App? CurrentApp => Application.Current as App;
}

/// <summary>Un valore singolo (come nella prima versione di La mia pagina): numero grande, dettaglio e andamento.</summary>
public sealed class ValueTile : MyTile
{
    private readonly PinSource _source;
    private readonly TextBlock _value = UiParts.Big();
    private readonly TextBlock _detail = UiParts.Caption("");
    private readonly LineChart _trend = new()
    {
        MinHeight = 64, Margin = new Thickness(0, 8, 0, 0), Compact = true, FaintAxes = true, ShowLegend = false,
        ChartStyle = HistoryChartStyle.Line, EmptyText = "",
    };
    private readonly SeriesSource? _series;
    private readonly DockPanel _body = new() { LastChildFill = true }; // con l'altezza scelta a mano l'andamento prende lo spazio in più

    public ValueTile(MyWidget widget, PinSource source) : base(widget)
    {
        _source = source;
        // La linea con lo stesso id (CPU, rete, sensori, programmi…) dà l'andamento nell'intervallo scelto.
        _series = MyPage.Series(widget.Ref);
        if (_series is { } s)
        {
            _trend.ByteScale = s.Unit == SeriesUnit.Rate;
            _trend.Format = FormatOf(s.Unit);
        }
        else
        {
            _trend.ByteScale = false;
            _trend.Format = v => v.ToString("0", CultureInfo.CurrentCulture);
        }
        _trend.RangeSeconds = Seconds;
        HookMenu(_trend);
        // La mia pagina più leggera (0.23.0): il valore senza alone sfocato e senza numeri che scorrono,
        // perché su una pagina con trenta riquadri quegli effetti costavano più del resto messo insieme.
        DockPanel.SetDock(_value, Dock.Top);
        DockPanel.SetDock(_detail, Dock.Top);
        _body.Children.Add(_value);
        _body.Children.Add(_detail);
        _body.Children.Add(_trend);
    }

    /// <summary>Secondi mostrati dall'andamento (scelti dal menu, 5 minuti all'inizio).</summary>
    private int Seconds => Ranges.Contains(Widget.TrendSeconds) ? Widget.TrendSeconds : 300;

    public override string Title => _source.Name;
    public override string From => _source.From;
    public override string? Nav => _source.Nav;
    public override FrameworkElement Body => _body;

    private Color? _shownColor;
    private DateTime _nextRead = DateTime.MinValue;
    private int _readSeconds;
    private bool _hasRange;
    private (int Count, double Last) _shownTrend = (-1, double.NaN);

    public override void Refresh()
    {
        PinValue? v;
        try { v = _source.Read(); }
        catch (Exception) { v = null; } // una lettura non disponibile non deve fermare la pagina
        // Testo e colore si toccano solo quando cambiano: niente nuovo pennello e niente ridisegno a ogni secondo.
        var text = v?.Text ?? "—";
        if (_value.Text != text) _value.Text = text;
        var detail = v?.Detail ?? "";
        if (_detail.Text != detail) _detail.Text = detail;
        var color = v?.Color ?? Colors.Gray;
        var recolor = _shownColor != color;
        if (recolor) { _value.Foreground = Brush(color); _shownColor = color; }

        // L'andamento si rilegge solo quando c'è un punto nuovo (ogni passo dell'intervallo), non a ogni secondo.
        var now = DateTime.UtcNow;
        if (_series is { } s && (now >= _nextRead || recolor || _readSeconds != Seconds))
        {
            RangeSeries? range;
            try { range = s.Read(Seconds); }
            catch (Exception) { range = null; }
            _readSeconds = Seconds;
            _hasRange = range is not null;
            if (range is not null)
            {
                _trend.Capacity = Math.Max(2, range.Capacity);
                _trend.StepSeconds = range.StepSeconds;
                _trend.Series = [ChartSeries.From(Title, range, color)];
                _nextRead = now.AddSeconds(Math.Max(1, range.StepSeconds) - 0.05);
            }
            else _nextRead = now.AddSeconds(5);
        }
        if (!_hasRange && v?.Trend is { Count: >= 2 } trend && (recolor || _shownTrend != (trend.Count, trend[^1])))
        {
            // Valori senza linea nel catalogo: l'andamento breve che dà il valore stesso.
            _shownTrend = (trend.Count, trend[^1]);
            _trend.Capacity = trend.Count;
            _trend.StepSeconds = 1;
            _trend.Series = [new ChartSeries(Title, trend.ToArray(), color)];
        }
        var visible = _hasRange || v?.Trend is { Count: >= 2 } ? Visibility.Visible : Visibility.Collapsed;
        if (_trend.Visibility != visible) _trend.Visibility = visible;
    }

    public override void FillMenu(ContextMenu menu)
    {
        if (_series is not null) menu.Items.Add(RangeMenu(Seconds, s => Widget.TrendSeconds = s));
    }
}

/// <summary>Mini-panoramica di una sezione: poche righe essenziali, doppio clic per aprire la pagina intera.</summary>
public sealed class OverviewTile : MyTile
{
    private readonly StackPanel _body = new();
    private readonly List<(TextBlock Value, TextBlock Detail)> _rows = new();
    private readonly List<(RingGauge Ring, TextBlock Text)> _rings = new();

    /// <summary>Segnale Wi-Fi dell'ultima ora, in percentuale sulla scala dell'app (come in Rete di casa › Collegamento).</summary>
    private readonly LineChart _wifiChart = new()
    {
        Height = 70, Compact = true, ShowLegend = false, ByteScale = false, Maximum = 100, RangeSeconds = 3600, StepSeconds = 60, Capacity = 60,
        TimeSpanLabel = L.T("my-page-widgets.1-hour-ago"), NowLabel = L.T("my-page-widgets.now"), EmptyText = L.T("my-page-widgets.no-signal-data-in-last-hour"), Format = v => $"{v:0}%",
    };

    public OverviewTile(MyWidget widget) : base(widget)
    {
        string[] labels = widget.Ref switch
        {
            "net" => [L.T("my-page-widgets.traffic-now"), L.T("my-page-widgets.active-connections"), L.T("my-page-widgets.to-review"), L.T("my-page-widgets.heaviest-program")],
            "sys" => [L.T("my-page-widgets.highest-temperature"), L.T("my-page-widgets.estimated-power")],
            "sentinel" => ["Router", L.T("my-page-widgets.link"), L.T("sentinel.dns-and-dhcp"), L.T("my-page-widgets.open-ports-upnp"), L.T("my-page-widgets.latest-event")],
            "wifi" => [L.T("my-page-widgets.network"), L.T("my-page-widgets.signal"), L.T("my-page-widgets.band-and-channel"), L.T("my-page-widgets.security"), L.T("my-page-widgets.latest-event")],
            _ => [L.T("my-page-widgets.devices-online"), L.T("my-page-widgets.new-today"), L.T("my-page-widgets.to-recognise")],
        };
        if (widget.Ref == "sys")
        {
            var gauges = new UniformGrid3();
            foreach (var (name, metric) in new[] { ("CPU", Metric.Cpu), (L.T("my-page-widgets.memory"), Metric.Memory), (L.T("my-page-widgets.disk"), Metric.Disk) })
            {
                var ring = new RingGauge { Width = 64, Height = 64, Thickness = 6, Color = ThemeManager.ColorOf(metric) };
                var text = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var cell = new Grid();
                cell.Children.Add(ring);
                cell.Children.Add(text);
                var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                stack.Children.Add(cell);
                var caption = UiParts.Caption(name);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                stack.Children.Add(caption);
                gauges.Add(stack);
                _rings.Add((ring, text));
            }
            gauges.Panel.Margin = new Thickness(0, 4, 0, 6);
            _body.Children.Add(gauges.Panel);
        }
        if (widget.Ref == "wifi")
        {
            _wifiChart.Margin = new Thickness(0, 2, 0, 4);
            _body.Children.Add(_wifiChart);
        }
        foreach (var label in labels)
        {
            var value = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            var detail = UiParts.Caption("");
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var name = UiParts.Caption(label);
            name.Width = 150;
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);
            var right = new StackPanel();
            right.Children.Add(value);
            right.Children.Add(detail);
            row.Children.Add(right);
            _body.Children.Add(row);
            _rows.Add((value, detail));
        }
    }

    public override string Title => Widget.Ref switch
    {
        "net" => L.T("my-page-widgets.network"),
        "sys" => L.T("my-page-widgets.system"),
        "sentinel" => L.T("my-page-widgets.sentinel"),
        "wifi" => "Wi-Fi",
        _ => L.T("my-page-widgets.home-network"),
    };

    public override string From => Widget.Ref switch
    {
        "net" => L.T("my-page-widgets.mini-overview-network"),
        "sys" => L.T("my-page-widgets.mini-overview-system"),
        "sentinel" => L.T("my-page-widgets.mini-overview-home-network"),
        "wifi" => L.T("my-page-widgets.mini-overview-home-network-link"),
        _ => L.T("my-page-widgets.mini-overview-home-network"),
    };

    public override string? Nav => Widget.Ref switch
    {
        "net" => "NavNetOverview",
        "sys" => "NavSysOverview",
        "sentinel" => "NavHomeRouter",
        "wifi" => "NavOpsWifi",
        _ => "NavLan",
    };

    public override FrameworkElement Body => _body;

    private void Set(int row, string value, string detail = "", Color? color = null)
    {
        if (row >= _rows.Count) return;
        var (v, d) = _rows[row];
        v.Text = value;
        d.Text = detail;
        d.Visibility = detail.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (color is { } c) v.Foreground = Brush(c);
        else v.ClearValue(TextBlock.ForegroundProperty);
    }

    public override void Refresh()
    {
        try
        {
            switch (Widget.Ref)
            {
                case "net": RefreshNet(); break;
                case "sys": RefreshSys(); break;
                case "sentinel": RefreshSentinel(); break;
                case "wifi": RefreshWifi(); break;
                default: RefreshLan(); break;
            }
        }
        catch (Exception)
        {
            // Un dato non ancora pronto (monitor in avvio) non deve fermare la pagina: resta il valore precedente.
        }
    }

    private void RefreshNet()
    {
        var sys = SystemPanel.Shared;
        Set(0, $"↓ {ByteFormat.Rate(sys.NetReceived.Last)}  ↑ {ByteFormat.Rate(sys.NetSent.Last)}", L.T("my-page-widgets.all-network-adapters"));
        var connections = CurrentApp?.NetworkHistory.ActiveConnections;
        Set(1, connections is null ? "—" : connections.Last.ToString("0", CultureInfo.CurrentCulture), "");
        var pending = MyPage.Model?.Last?.Alerts.Count(a => a.Status == IntExt.Core.Ipc.VettedStatus.Pending) ?? 0;
        Set(2, pending.ToString(CultureInfo.CurrentCulture), pending == 0 ? L.T("my-page-widgets.no-blacklisted-destinations-waiting") : L.T("my-page-widgets.blacklisted-destinations-waiting"),
            pending == 0 ? UiParts.GoodColor : UiParts.AlertColor);
        var top = MyPage.Model?.Rates.TopPrograms(1, 60) is [var program, ..] ? program : null;
        if (top is null) { Set(3, "—", L.T("my-page-widgets.no-traffic-in-last-minute")); return; }
        var r = MyPage.Model!.Rates.ProgramRange(top, 60, 30);
        var rate = r is { } x ? (x.Sent.Values.LastOrDefault() + x.Received.Values.LastOrDefault()) : 0;
        Set(3, top, L.T("my-page-widgets.now-2", ByteFormat.Rate(rate)));
    }

    private void RefreshSys()
    {
        var sys = SystemPanel.Shared;
        var values = new[] { sys.Cpu.Last, sys.Memory.Last, sys.Disk.Last };
        var metrics = new[] { Metric.Cpu, Metric.Memory, Metric.Disk };
        for (var i = 0; i < _rings.Count; i++)
        {
            _rings[i].Ring.Color = ThemeManager.ColorOf(metrics[i]);
            _rings[i].Ring.Value = values[i];
            _rings[i].Ring.InvalidateVisual();
            _rings[i].Text.Text = $"{values[i]:0}%";
        }
        double? hottest = null;
        string? where = null;
        foreach (var id in MyPage.TemperatureKeys())
        {
            if (!id.StartsWith("sensor:", StringComparison.Ordinal) || id.Length == "sensor:".Length) continue;
            var key = id["sensor:".Length..];
            if (CurrentApp?.Sensors?.History(key) is not { } h) continue;
            if (hottest is null || h.Last > hottest) { hottest = h.Last; where = key.Split('|')[0]; }
        }
        Set(0, DisplayUnits.Temp(hottest), where ?? L.T("my-page-widgets.sensors-not-read-yet"),
            hottest is >= 85 ? UiParts.AlertColor : hottest is >= 70 ? UiParts.WarnColor : hottest is null ? null : UiParts.GoodColor);
        Set(1, CurrentApp?.Sensors is { HasPower: true } s ? $"{s.Power.Last:0} W" : "—",
            CurrentApp?.Sensors is { HasPower: true } ? L.T("my-page-widgets.processor-and-graphics-card") : L.T("my-page-widgets.no-power-sensors"));
    }

    private void RefreshWifi()
    {
        var wifi = CurrentApp?.Wifi;
        var r = wifi?.Last;
        if (wifi is null || r is not { Connected: true })
        {
            Set(0, WifiMonitor.Enabled ? L.T("my-page-widgets.not-connected") : L.T("my-page-widgets.off"), r is { HasAdapter: false } ? L.T("my-page-widgets.no-wi-fi-adapter") :
                wifi?.Watch.Data.LastSsid is { } lastSsid ? L.T("my-page-widgets.last-network", lastSsid) : "");
            for (var i = 1; i < 4; i++) Set(i, "—");
        }
        else
        {
            Set(0, r.Detailed ? r.Ssid! : L.T("my-page-widgets.wi-fi-network"), r.Detailed ? r.Adapter ?? "" : L.T("my-page-widgets.name-hidden-location-permission-is-missing"));
            var dbm = r.SignalDbm;
            Set(1, r.SignalPercent is { } p ? $"{p}%" + (dbm is { } d ? $" · {(r.RssiEstimated ? "≈" : "")}{d} dBm" : "") : r.Bars is { } b ? L.T("my-page-widgets.bars-out-5", b) : "—",
                WifiWatch.SignalWord(dbm), dbm is < -75 ? UiParts.WarnColor : dbm is null ? null : UiParts.GoodColor);
            Set(2, WifiWatch.Band(r.FrequencyMhz, r.Channel) == 0 ? "—" : WifiWatch.BandName(r.FrequencyMhz, r.Channel),
                r.Channel is { } c ? L.T("my-page-widgets.channel", c, r.ChannelWidthMhz is { } w ? $" · {w} MHz" : "") : "");
            Set(3, r.Detailed ? WifiWatch.SecurityShort(r.Security) : "—", r.Detailed ? WifiWatch.SecurityDetail(r.Security) : "",
                r.Security is WifiSecurity.Open or WifiSecurity.Wep ? UiParts.AlertColor
                : r.Security is WifiSecurity.Wpa3Personal or WifiSecurity.Wpa3Enterprise ? UiParts.GoodColor : null);
        }
        var last = wifi?.Watch.Data.Events.LastOrDefault();
        Set(4, last is null ? "—" : last.At.ToLocalTime().ToString("dd/MM HH:mm"), last?.Title ?? L.T("my-page-widgets.no-events-recorded"));
        if (wifi is not null)
        {
            var (avg, _, _) = wifi.Watch.Series(3600, DateTimeOffset.Now);
            _wifiChart.Series = avg.Any(v => !double.IsNaN(v))
                ? [new ChartSeries(L.T("my-page-widgets.signal"), avg.Select(v => double.IsNaN(v) ? 0 : WifiSignal.Exact(v)).ToArray(), ThemeManager.ColorOf(Metric.Download))
                       { Note = i => i >= 0 && i < avg.Length && !double.IsNaN(avg[i]) ? $"({WifiSignal.DbmText(avg[i])})" : null }]
                : [];
        }
    }

    private void RefreshSentinel()
    {
        var router = CurrentApp?.Router;
        var lan = CurrentApp?.Lan;
        if (router?.PingMs is { } ms)
            Set(0, NetTarget.Ms(ms), L.T("my-page-widgets.router-replied", router.PingAt is { } at ? L.T("my-page-widgets.at", at.ToLocalTime().ToString("HH:mm")) : ""),
                ms > 50 ? UiParts.WarnColor : UiParts.GoodColor);
        else Set(0, router?.PingFailed == true ? L.T("my-page-widgets.not-responding") : "—", router?.PingFailed == true ? L.T("my-page-widgets.router-didnt-answer-last-check") : L.T("my-page-widgets.press-refresh-now-to-measure-it"),
            router?.PingFailed == true ? UiParts.AlertColor : null);
        if (lan is null) { Set(1, "—"); Set(2, "—"); }
        else
        {
            var link = lan.Sentinel.Link;
            Set(1, link.KindText, string.Join(" · ", new[] { link.Adapter, link.SpeedText }.Where(x => !string.IsNullOrEmpty(x))));
            var (value, detail, warn) = SentinelPanel.SummaryOf(lan);
            Set(2, value, detail, warn ? UiParts.WarnColor : UiParts.GoodColor);
        }
        var reading = router?.Last;
        if (reading is null || !reading.MappingsReadable) Set(3, "—", L.T("my-page-widgets.upnp-off-or-not-readable"));
        else Set(3, reading.Mappings.Count.ToString(CultureInfo.CurrentCulture),
            reading.Mappings.Count == 0 ? L.T("my-page-widgets.no-ports-open-to-internet") : string.Join(", ", reading.Mappings.Take(3).Select(m => $"{m.Protocol} {m.ExternalPort}")),
            reading.Mappings.Count == 0 ? UiParts.GoodColor : UiParts.WarnColor);
        var last = lan?.Sentinel.Data.Events.MaxBy(e => e.LastAt);
        Set(4, last is null ? "—" : last.LastAt.ToLocalTime().ToString("dd/MM HH:mm"), last?.Title ?? L.T("my-page-widgets.no-events-recorded"),
            last?.Status == SentinelStatus.ToReview ? UiParts.WarnColor : null);
    }

    private void RefreshLan()
    {
        if (CurrentApp?.Lan is not { } lan) { Set(0, "—", L.T("my-page-widgets.home-network-not-started")); Set(1, "—"); Set(2, "—"); return; }
        var now = DateTimeOffset.Now;
        var here = lan.Book.Devices.Where(d => !d.IsSelf && (lan.CurrentNetwork is null || d.Network == lan.CurrentNetwork)).ToList();
        var online = here.Count(d => lan.Book.IsOnline(d, now));
        Set(0, online.ToString(CultureInfo.CurrentCulture), L.T("my-page-widgets.on-this-network", L.N("my-page-widgets.known", here.Count)));
        var today = here.Where(d => d.FirstSeen.ToLocalTime().Date == now.Date).ToList();
        Set(1, today.Count.ToString(CultureInfo.CurrentCulture),
            today.Count == 0 ? L.T("my-page-widgets.no-new-devices") : string.Join(", ", today.Take(2).Select(d => LanDeviceBook.DisplayName(d, LanMonitor.VendorOf(d)))),
            today.Count == 0 ? null : UiParts.WarnColor);
        var unknown = here.Count(d => !d.Known);
        Set(2, unknown.ToString(CultureInfo.CurrentCulture), unknown == 0 ? L.T("my-page-widgets.all-recognised") : L.T("my-page-widgets.to-mark-as-known"),
            unknown == 0 ? UiParts.GoodColor : UiParts.WarnColor);
    }
}

/// <summary>Tre celle affiancate di uguale larghezza (anelli della mini-panoramica Sistema).</summary>
internal sealed class UniformGrid3
{
    public System.Windows.Controls.Primitives.UniformGrid Panel { get; } = new() { Columns = 3 };
    public void Add(UIElement e) => Panel.Children.Add(e);
}

/// <summary>Un grafico con le linee scelte dall'utente (stessa unità), intervallo e stile propri.</summary>
public sealed class ChartTile : MyTile
{
    private readonly LineChart _chart = new() { Height = 150, Compact = true, FaintAxes = true };
    private List<SeriesSource> _sources = new();

    public ChartTile(MyWidget widget) : base(widget)
    {
        Load();
        HookMenu(_chart);
    }

    /// <summary>Secondi mostrati: quelli scelti, o il più vicino fra gli intervalli disponibili (vecchie scelte).</summary>
    private int Seconds => Ranges.Contains(Widget.RangeSeconds) ? Widget.RangeSeconds : Ranges.MinBy(r => Math.Abs(r - Widget.RangeSeconds));

    /// <summary>I sensori non sono ancora stati letti: il grafico prende le sue temperature appena arrivano.</summary>
    private bool Waiting => TemperatureChart.IsWaiting(Widget.Ref);

    /// <summary>Unità delle linee; null se non ce ne sono.</summary>
    private SeriesUnit? Unit => _sources.FirstOrDefault()?.Unit ?? (Waiting ? SeriesUnit.Temperature : null);

    private void Load()
    {
        _sources = Widget.Ref.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(MyPage.Series).OfType<SeriesSource>().ToList();
        var unit = Unit ?? SeriesUnit.Percent;
        _chart.ChartStyle = Widget.Style switch { "Line" => HistoryChartStyle.Line, "Bars" => HistoryChartStyle.Bars, _ => HistoryChartStyle.Area };
        _chart.ByteScale = unit == SeriesUnit.Rate;
        _chart.Maximum = unit == SeriesUnit.Percent ? 100 : 0;
        _chart.Format = FormatOf(unit);
        _chart.EmptyText = _sources.Count == 0 ? L.T("my-page-widgets.this-line-is-no-longer-available") : L.T("my-page-widgets.no-data-in-this-period-yet");
        _chart.RangeSeconds = Seconds;
        _chart.TimeSpanLabel = MetricChart.Ago(Seconds);
    }

    public override string Title => _sources.Count switch
    {
        0 => Waiting ? L.T("my-page-widgets.temperatures") : L.T("my-page-widgets.chart"),
        1 => _sources[0].Name,
        _ when _sources.All(s => s.Unit == SeriesUnit.Temperature) => L.T("my-page-widgets.temperatures"),
        _ when Widget.Ref == "sys.down,sys.up" => L.T("my-page-widgets.total-traffic"),
        _ => string.Join(", ", _sources.Take(3).Select(s => s.Name)),
    };

    public override string From => L.T("my-page-widgets.chart-last", MetricChart.Span(Seconds));
    public override string? Nav => _sources.FirstOrDefault()?.Nav ?? (Waiting ? "NavSensors" : null);
    public override FrameworkElement Body => _chart;

    public override void Refresh()
    {
        if (Waiting)
        {
            var sensors = CurrentApp?.Sensors;
            if (!MyPage.TemperatureKeys().Contains(TemperatureChart.Automatic))
                _chart.Dispatcher.BeginInvoke(MyPage.ResolveTemperatures); // dopo il giro dei riquadri: la pagina si ricostruisce
            var text = sensors?.Latest is not null ? L.T("my-page-widgets.no-temperatures-read-see-system-sensors") : sensors?.Error ?? L.T("my-page-widgets.sensors-not-read-yet-2");
            if (_chart.EmptyText != text)
            {
                _chart.EmptyText = text;
                _chart.InvalidateVisual();
            }
        }
        var series = new List<ChartSeries>();
        var capacity = 0;
        var step = 1;
        var palette = ChartPalette.Series;
        var used = new HashSet<Color>();
        for (var i = 0; i < _sources.Count; i++)
        {
            var s = _sources[i];
            RangeSeries? range;
            try { range = s.Read(Seconds); }
            catch (Exception) { range = null; }
            if (range is null) continue;
            var color = s.Color;
            // Due linee dello stesso colore (es. due sensori) prendono colori diversi dalla tavolozza.
            if (!used.Add(color) && palette.Length > 0) { color = palette[i % palette.Length]; used.Add(color); }
            series.Add(ChartSeries.From(s.Name, range, color));
            capacity = Math.Max(capacity, range.Capacity);
            step = range.StepSeconds;
        }
        _chart.Capacity = Math.Max(2, capacity);
        _chart.StepSeconds = step;
        // Una linea sola che si chiama come il riquadro: la legenda ripeterebbe il titolo.
        _chart.ShowLegend = !(series.Count == 1 && series[0].Name == Title);
        _chart.Series = series;
    }

    public override void FillMenu(ContextMenu menu)
    {
        menu.Items.Add(RangeMenu(Seconds, s => Widget.RangeSeconds = s));

        var style = MenuGrammar.Sub(L.T("my-page-widgets.style"), MenuBand.Look);
        foreach (var (label, key) in new[] { (L.T("my-page-widgets.lines"), "Line"), (L.T("my-page-widgets.areas"), "Area"), (L.T("my-page-widgets.columns"), "Bars") })
            style.Items.Add(MenuGrammar.Check(label, Widget.Style == key, _ => { Widget.Style = key; MyPage.Save(); }));
        menu.Items.Add(style);

        var ids = TemperatureChart.Split(Widget.Ref).Where(id => id != TemperatureChart.Automatic).ToList();
        var unit = Unit;
        var add = MenuGrammar.Sub(L.T("my-page-widgets.add-line"), MenuBand.Look);
        foreach (var s in MyPage.SeriesCatalog(unit).Where(s => !ids.Contains(s.Id)))
            add.Items.Add(MenuGrammar.Item(s.Name, () => { Widget.Ref = string.Join(",", ids.Append(s.Id)); MyPage.Save(); }));
        if (add.Items.Count == 0) add.Items.Add(new MenuItem { Header = L.T("my-page-widgets.no-other-lines-with-same-unit"), IsEnabled = false });
        add.ToolTip = L.T("my-page-widgets.chart-can-only-hold-lines-with");
        menu.Items.Add(add);

        if (ids.Count > 1)
        {
            var remove = MenuGrammar.Sub(L.T("my-page-widgets.remove-line"), MenuBand.Look);
            foreach (var id in ids)
                remove.Items.Add(MenuGrammar.Item(MyPage.Series(id)?.Name ?? id, () => { Widget.Ref = string.Join(",", ids.Where(x => x != id)); MyPage.Save(); }));
            menu.Items.Add(remove);
        }
    }
}

/// <summary>
/// Ping rapido: parte solo col pulsante o, se l'utente lo accende, ogni 5, 15 o 60 minuti mentre la finestra della
/// dashboard è aperta. Ogni prova finisce nel registro del Net-Ops Center.
/// </summary>
public sealed class PingTile : MyTile
{
    /// <summary>Prossima ripetizione per riquadro: sopravvive alla ricostruzione della pagina.</summary>
    private static readonly Dictionary<MyWidget, DateTimeOffset> NextRun = new();

    /// <summary>Riquadri di ping vivi (pagina mostrata): da qui il Net-Ops Center legge i ping automatici in programma.</summary>
    private static readonly HashSet<PingTile> Live = new();

    /// <summary>Ping ripetuti in programma da La mia pagina (bersaglio, ogni quanti minuti, prossimo), il più vicino per primo.</summary>
    public static IReadOnlyList<(string Target, int Minutes, DateTimeOffset Due)> Scheduled() =>
        Live.Where(t => t.Widget.RepeatMinutes > 0 && NextRun.ContainsKey(t.Widget))
            .Select(t => (t.Widget.Target, t.Widget.RepeatMinutes, NextRun[t.Widget]))
            .OrderBy(x => x.Item3).ToList();

    /// <summary>Testo breve per il Net-Ops Center: "Ping automatici da La mia pagina: 8.8.8.8 ogni 5 min, prossimo alle 23:15".</summary>
    public static string ScheduleText()
    {
        var list = Scheduled();
        var mine = list.Count == 0 ? "" : L.T("my-page-widgets.automatic-pings-from-my-page-only", string.Join(" · ", list.Select(x =>
            L.T("my-page-widgets.every-min-next-at", x.Target, x.Minutes, x.Due.ToLocalTime()))));
        var ops = PingRepeat.NetOpsText();
        var netOps = ops.Length == 0 ? "" : L.T("my-page-widgets.repeated-ping-from-tools-only-while", ops);
        return string.Join("\n", new[] { netOps, mine }.Where(t => t.Length > 0));
    }

    private readonly StackPanel _body = new();
    private readonly ComboBox _target = new() { IsEditable = true, MinWidth = 150 };
    private readonly ComboBox _count = new() { Width = 70, Margin = new Thickness(6, 0, 0, 0) };
    private readonly CheckBox _rapid = new() { Content = L.T("my-page-widgets.rapid"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _repeat;
    private readonly Button _run;
    private readonly LineChart _chart = new()
    {
        Height = 84, Compact = true, FaintAxes = true, NowLabel = L.T("my-page-widgets.last-2"), ByteScale = false, ChartStyle = HistoryChartStyle.Bars, TimeSpanLabel = L.T("my-page-widgets.first"),
        Format = v => NetTarget.Ms(v), EmptyText = L.T("my-page-widgets.press-ping-to-try"),
    };
    private readonly TextBlock _stats = UiParts.Caption("", wrap: true);
    private readonly TextBlock _next = UiParts.Caption("");
    private readonly DispatcherTimer _timer = UiScope.Track(new() { Interval = TimeSpan.FromSeconds(20) });
    private readonly List<double?> _replies = new();
    private CancellationTokenSource? _running;
    private FrameworkElement? _host;

    public PingTile(MyWidget widget) : base(widget)
    {
        foreach (var fav in Favourites()) _target.Items.Add(fav);
        _target.Text = widget.Target;
        _target.ToolTip = L.T("my-page-widgets.address-or-name-to-test");
        foreach (var n in new[] { 4, 20, 100 }) _count.Items.Add(new ComboBoxItem { Content = n.ToString(CultureInfo.CurrentCulture), Tag = n });
        _count.SelectedIndex = widget.Count switch { >= 100 => 2, >= 20 => 1, _ => 0 };
        _count.ToolTip = L.T("my-page-widgets.how-many-packets-to-send");
        _rapid.IsChecked = widget.Rapid;
        _rapid.ToolTip = L.T("my-page-widgets.one-after-another-without-waiting-second");
        _repeat = PingRepeat.Combo(widget.RepeatMinutes); // stesse scelte e stessa regola della scheda Ping del Net-Ops Center
        _run = UiParts.Button("Ping", () => _ = RunAsync(), accent: true);
        _run.Margin = new Thickness(8, 0, 0, 0);

        var row1 = new DockPanel();
        DockPanel.SetDock(_run, Dock.Right);
        row1.Children.Add(_run);
        DockPanel.SetDock(_count, Dock.Right);
        row1.Children.Add(_count);
        row1.Children.Add(_target);
        // A capo se il riquadro è stretto: prima "prossimo alle" finiva fuori dal bordo e non si vedeva.
        var row2 = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        row2.Children.Add(_repeat);
        row2.Children.Add(_rapid);
        _next.Margin = new Thickness(10, 2, 0, 0);
        _next.VerticalAlignment = VerticalAlignment.Center;
        row2.Children.Add(_next);
        _chart.Margin = new Thickness(0, 8, 0, 0);
        _body.Children.Add(row1);
        _body.Children.Add(row2);
        _body.Children.Add(_chart);
        _body.Children.Add(_stats);

        _target.LostKeyboardFocus += (_, _) => SaveOptions();
        _target.SelectionChanged += (_, _) => _body.Dispatcher.BeginInvoke(SaveOptions);
        _target.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) _ = RunAsync(); };
        _count.SelectionChanged += (_, _) => SaveOptions();
        _rapid.Click += (_, _) => SaveOptions();
        _repeat.SelectionChanged += (_, _) =>
        {
            SaveOptions();
            if (Widget.RepeatMinutes > 0) NextRun[Widget] = DateTimeOffset.Now.AddMinutes(Widget.RepeatMinutes);
            else NextRun.Remove(Widget);
            UpdateNext();
        };
        if (Widget.RepeatMinutes > 0 && !NextRun.ContainsKey(Widget)) NextRun[Widget] = DateTimeOffset.Now.AddMinutes(Widget.RepeatMinutes);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Live.Add(this);
        UiScope.OnEnd(Dispose); // dashboard chiusa: timer fermo e riquadro tolto dall'elenco statico
        UpdateNext();
    }

    public override string Title => L.T("my-page-widgets.quick-ping");
    public override string From => L.T("my-page-widgets.tool-tools");
    public override string? Nav => "NavOpsPing";
    public override FrameworkElement Body => _body;

    /// <summary>Elemento della pagina che dice se la finestra della dashboard è aperta.</summary>
    public void AttachHost(FrameworkElement host) => _host = host;

    private static IEnumerable<string> Favourites()
    {
        if (CurrentApp?.Lan?.Current?.Gateway is { } gw) yield return gw.ToString();
        yield return "1.1.1.1";
        yield return "8.8.8.8";
        yield return "google.com";
    }

    private void SaveOptions()
    {
        var text = (_target.Text ?? "").Trim();
        if (text.Length > 0) Widget.Target = text;
        Widget.Count = _count.SelectedItem is ComboBoxItem { Tag: int n } ? n : 4;
        Widget.Rapid = _rapid.IsChecked == true;
        Widget.RepeatMinutes = PingRepeat.MinutesOf(_repeat);
        MyPage.SaveQuietly();
    }

    private void Tick()
    {
        UpdateNext();
        if (Widget.RepeatMinutes <= 0 || _running is not null) return;
        if (!NextRun.TryGetValue(Widget, out var due) || DateTimeOffset.Now < due) return;
        // Solo con la finestra della dashboard aperta: chiusa nell'area di notifica non si prova nulla.
        if (!PingRepeat.DashboardOpen(_host)) return;
        NextRun[Widget] = DateTimeOffset.Now.AddMinutes(Widget.RepeatMinutes);
        _ = RunAsync(repeat: true);
    }

    private void UpdateNext()
    {
        if (Widget.RepeatMinutes > 0 && !NextRun.ContainsKey(Widget)) NextRun[Widget] = DateTimeOffset.Now.AddMinutes(Widget.RepeatMinutes);
        _next.Text = Widget.RepeatMinutes > 0 && NextRun.TryGetValue(Widget, out var due)
            ? (_running is not null ? L.T("my-page-widgets.running") : L.T("my-page-widgets.next-at", due.ToLocalTime().ToString("HH:mm")))
            : "";
        _next.ToolTip = Widget.RepeatMinutes > 0 ? L.T("my-page-widgets.only-while-dashboard-window-is-open") : null;
    }

    public override void Refresh() { }

    private async Task RunAsync(bool repeat = false)
    {
        if (_running is not null) { _running.Cancel(); return; }
        SaveOptions();
        var target = NetTarget.Parse(Widget.Target, out var error);
        if (target is null) { _stats.Text = error ?? L.T("my-page-widgets.invalid-address"); return; }
        using var cancel = new CancellationTokenSource();
        _running = cancel;
        _run.Content = L.T("my-page-widgets.stop");
        var count = Widget.Count;
        var rapid = Widget.Rapid;
        _replies.Clear();
        _chart.Capacity = count;
        Draw();
        try
        {
            _stats.Text = target.HostName is { } h && target.Address is null ? L.T("my-page-widgets.looking-up-address", h) : "";
            var ip = target.Address ?? await NetProbes.ResolveAsync(target, cancel.Token);
            if (ip is null) { _stats.Text = L.T("my-page-widgets.name-doesnt-resolve-to-address", target.HostName); return; }
            var scope = NetTarget.ScopeOf(ip);
            await PingRepeat.RunAsync(ip, count, rapid, 500, (_, result) => { _replies.Add(result.Ms); Draw(); }, cancel.Token);
            var stats = PingStats.Of(_replies);
            if (PingRepeat.Entry(target.Text, _replies,
                    L.T("my-page-widgets.ping-from-my-page", stats.Sent, rapid ? L.T("my-page-widgets.rapid-2") : "", repeat ? L.T("my-page-widgets.every-min", Widget.RepeatMinutes) : "")) is not { } entry)
                return;
            NetOpsLogStore.AddFromOutside(entry, target.Text);
            _stats.Text = $"{DateTimeOffset.Now:HH:mm} · {stats.Verdict(scope)}.";
        }
        catch (OperationCanceledException)
        {
            _stats.Text = L.T("my-page-widgets.test-stopped");
        }
        catch (Exception ex)
        {
            CrashLog.Write("La mia pagina: ping", ex);
            _stats.Text = L.T("my-page-widgets.test-failed", ex.Message);
        }
        finally
        {
            _running = null;
            _run.Content = "Ping";
            UpdateNext();
        }
    }

    private void Draw()
    {
        _chart.Series = [new ChartSeries(L.T("my-page-widgets.response-time"), _replies.Select(r => r ?? 0).ToArray(), ThemeManager.ColorOf(Metric.Download))];
        var s = PingStats.Of(_replies);
        if (s.Sent > 0)
            _stats.Text = L.T("my-page-widgets.lowest-average-highest-lost", NetTarget.Ms(s.Min), NetTarget.Ms(s.Avg), NetTarget.Ms(s.Max), s.Lost, s.Sent);
    }

    public override void Dispose()
    {
        _timer.Stop();
        _running?.Cancel();
        Live.Remove(this);
    }
}
