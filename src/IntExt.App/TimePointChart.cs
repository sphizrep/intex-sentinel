using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core.Charts;

namespace IntExt.App;

/// <summary>
/// Grafico di prove sparse nel tempo (latenza e pacchetti persi del Registro Net-Ops): un vero asse del tempo con data e ora,
/// e ogni prova come un punto nel momento in cui è stata fatta (non più a distanze uguali). Dalla 1.0.1: tipo di grafico
/// (aree dal tempo medio allo zero, linee o colonne) e linee della media e del picco dal tasto destro; asse verticale sui tempi
/// medi (un picco isolato non schiaccia più il resto: resta sul bordo, segnato con un triangolino, col valore vero passando il
/// mouse); fascia tenue fra minimo e massimo di ogni prova, linea di tendenza che pesa meno le prove molto irregolari, asse
/// del tempo stretto sul tratto con prove (tasto destro › Mostra › Periodo intero per tutto il periodo). Passando il mouse
/// vicino a un punto compaiono data, ora e valori di quella prova. Trascinando sul grafico si ingrandisce un tratto (doppio clic
/// torna al periodo intero); Ctrl + rotella ingrandisce l'asse verticale attorno al mouse (doppio clic torna); l'asse si
/// sceglie anche col tasto destro (da zero, stretto sui dati, manuale); con <see cref="HeightKey"/> il bordo in basso si trascina per cambiare l'altezza, che resta.
/// </summary>
public sealed class TimePointChart : FrameworkElement
{
    /// <summary>Una serie: un valore per prova (null = nessuna risposta), con minimo e massimo facoltativi.</summary>
    public sealed record Series(string Name, Color Color, double?[] Values, double?[]? Min = null, double?[]? Max = null);

    private DateTimeOffset[] _times = [];
    private IReadOnlyList<Series> _series = [];
    private DateTimeOffset _from = DateTimeOffset.Now.AddDays(-1), _to = DateTimeOffset.Now;
    /// <summary>Periodo intero (quello di <see cref="Show"/>); <see cref="_from"/>–<see cref="_to"/> è la vista disegnata.</summary>
    private DateTimeOffset _fullFrom = DateTimeOffset.Now.AddDays(-1), _fullTo = DateTimeOffset.Now;
    /// <summary>Tratto scelto trascinando (null = vista normale: il tratto con prove, o il periodo intero).</summary>
    private (DateTimeOffset From, DateTimeOffset To)? _zoom;
    private int _hover = -1;
    private double? _dragFrom, _dragTo;
    private double? _resizeFrom;
    private double _resizeStartHeight;
    /// <summary>Asse disegnato adesso; zoom verticale con Ctrl + rotella (non salvato) e la scelta di asse a cui si riferisce.</summary>
    private (double Min, double Max) _axis = (0, 1);
    private (double Min, double Max)? _yZoom;
    private (string?, double?, double?) _yZoomLook;

    /// <summary>Altezza minima e massima trascinando il bordo in basso.</summary>
    private const double MinResize = 70, MaxResize = 700, Grip = 6;

    /// <summary>Zoom cambiato col trascinamento (null, null = periodo intero): serve a tenere allineati due grafici.</summary>
    public event Action<DateTimeOffset?, DateTimeOffset?>? ZoomChanged;

    /// <summary>True se la vista è ingrandita su un tratto scelto trascinando.</summary>
    public bool Zoomed => _zoom is not null;

    /// <summary>
    /// Vista normale (senza zoom): il tratto in cui ci sono prove, con un po' di margine, oppure tutto il periodo se così è
    /// scelto (tasto destro › Mostra › Periodo intero) o se le prove lo coprono quasi tutto.
    /// </summary>
    private (DateTimeOffset From, DateTimeOffset To) Home()
    {
        if (_times.Length == 0 || ChartLooks.Of(PeriodLookKey ?? LookKey).FullPeriod) return (_fullFrom, _fullTo);
        var first = _times.Min();
        var last = _times.Max();
        var span = last - first;
        var pad = TimeSpan.FromSeconds(Math.Max(span.TotalSeconds * 0.04, 30 * 60));
        var from = first - pad < _fullFrom ? _fullFrom : first - pad;
        var to = last + pad > _fullTo ? _fullTo : last + pad;
        var full = (_fullTo - _fullFrom).TotalSeconds;
        return to <= from || full <= 0 || (to - from).TotalSeconds >= full * 0.75 ? (_fullFrom, _fullTo) : (from, to);
    }

    /// <summary>Vista disegnata: lo zoom, altrimenti la vista normale.</summary>
    private void UpdateView() => (_from, _to) = _zoom ?? Home();

    /// <summary>True se la vista normale è stretta sul tratto con prove (non tutto il periodo).</summary>
    private bool Fitted => !Zoomed && (_from != _fullFrom || _to != _fullTo);

    /// <summary>
    /// Chiave con cui ricordare l'altezza scelta trascinando il bordo in basso (null = altezza fissa). Diversa per ogni posto
    /// in cui compare il grafico (scheda Registro, mini finestra), così ognuno tiene la sua.
    /// </summary>
    public string? HeightKey
    {
        get => _heightKey;
        set
        {
            _heightKey = value;
            if (value is not null && UiSettings.Current?.Layout.TryGetValue("chartHeight." + value, out var saved) == true
                && saved.Length == 1 && saved[0] is >= MinResize and <= MaxResize)
                Height = saved[0];
        }
    }
    private string? _heightKey;

    public TimePointChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null || _series.Count == 0 ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = _series.Select(s => (s.Name, ColorOf(s))).ToList(),
            Axis = true,
            CurrentAxis = () => _axis,
            AxisUnit = AxisUnit,
            PageStyle = DefaultStyle,
            Probes = ShowTrend,
        });
        MouseWheel += OnWheel;
        ThemeManager.Changed += InvalidateVisual;
        MouseMove += (_, e) => OnMove(e.GetPosition(this));
        MouseEnter += (_, _) => { if (HeightKey is not null) InvalidateVisual(); };
        MouseLeave += (_, _) => { if (_dragFrom is null && _resizeFrom is null) { SetHover(-1); InvalidateVisual(); } };
        MouseLeftButtonDown += OnDown;
        MouseLeftButtonUp += OnUp;
        LostMouseCapture += (_, _) => { _resizeFrom = null; if (_dragFrom is not null) { _dragFrom = _dragTo = null; InvalidateVisual(); } };
    }

    private bool OnGrip(Point p) => HeightKey is not null && p.Y >= ActualHeight - Grip;

    private void OnMove(Point p)
    {
        if (_resizeFrom is { } y0)
        {
            Height = Math.Clamp(_resizeStartHeight + p.Y - y0, MinResize, MaxResize); // il bordo in alto resta fermo
            return;
        }
        if (_dragFrom is not null)
        {
            _dragTo = Math.Clamp(p.X, Left, Left + PlotW);
            InvalidateVisual();
            return;
        }
        Cursor = OnGrip(p) ? Cursors.SizeNS : _times.Length > 0 ? Cursors.Cross : null;
        SetHover(Nearest(p));
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(this);
        if (OnGrip(p))
        {
            _resizeFrom = p.Y;
            _resizeStartHeight = ActualHeight;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (_times.Length == 0 || p.X < Left || p.X > Left + PlotW || p.Y > ActualHeight - Bottom) return;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            _dragFrom = _dragTo = null;
            if (_yZoom is not null) { _yZoom = null; InvalidateVisual(); }
            if (Zoomed) { SetView(null, null); ZoomChanged?.Invoke(null, null); }
            return;
        }
        _dragFrom = _dragTo = p.X;
        CaptureMouse();
    }

    /// <summary>Ctrl + rotella: zoom verticale attorno al valore sotto il mouse. Senza Ctrl la rotella scorre la pagina.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || _times.Length == 0) return;
        var plotH = ActualHeight - Top - Bottom;
        if (plotH <= 10) return;
        var y = Math.Clamp(e.GetPosition(this).Y, Top, Top + plotH);
        var at = _axis.Min + (1 - (y - Top) / plotH) * (_axis.Max - _axis.Min);
        var look = ChartLooks.Of(LookKey);
        _yZoomLook = (look.Axis, look.AxisMin, look.AxisMax);
        _yZoom = ChartAxis.Zoom(_axis, at, e.Delta > 0 ? 0.8 : 1.25, keepNonNegative: _axis.Min >= 0);
        e.Handled = true;
        InvalidateVisual();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_resizeFrom is not null)
        {
            _resizeFrom = null;
            ReleaseMouseCapture();
            if (HeightKey is { } key && UiSettings.Current is { } settings)
            {
                settings.Layout["chartHeight." + key] = [Math.Round(ActualHeight)];
                settings.Save();
            }
            return;
        }
        if (_dragFrom is not { } a) return;
        var b = _dragTo ?? a;
        _dragFrom = _dragTo = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (Math.Abs(b - a) < 8) return;
        var from = TimeAt(Math.Min(a, b));
        var to = TimeAt(Math.Max(a, b));
        SetView(from, to);
        ZoomChanged?.Invoke(from, to);
    }

    private DateTimeOffset TimeAt(double x) =>
        _from + TimeSpan.FromSeconds(Math.Clamp((x - Left) / PlotW, 0, 1) * Math.Max(1, (_to - _from).TotalSeconds));

    /// <summary>Ingrandisce sul tratto dato (null = vista normale), per esempio per seguire lo zoom di un altro grafico.</summary>
    public void SetView(DateTimeOffset? from, DateTimeOffset? to)
    {
        _zoom = from is { } f && to is { } t && t - f >= TimeSpan.FromSeconds(10)
            ? (f < _fullFrom ? _fullFrom : f, t > _fullTo ? _fullTo : t)
            : null;
        UpdateView();
        _hover = -1;
        ToolTip = Zoomed ? L.T("time-point-chart.double-click-back-to-view-before") : null;
        InvalidateVisual();
    }

    /// <summary>Chiave per la personalizzazione col tasto destro (vedi <see cref="ChartLooks"/>).</summary>
    public string? LookKey { get; set; }

    public Func<double, string> Format { get; set; } = v => v.ToString("0");

    /// <summary>Unità dei valori, per la finestra «Asse verticale › Manuale…» (es. "ms").</summary>
    public string AxisUnit { get; set; } = "";

    /// <summary>Massimo fisso della scala (es. 100 per le percentuali); 0 = si adatta ai valori.</summary>
    public double Maximum { get; set; }

    /// <summary>Testo quando non c'è nessuna prova nel periodo.</summary>
    public string EmptyText { get; set; } = "";

    /// <summary>Tipo di grafico finché l'utente non ne sceglie un altro col tasto destro (latenza: aree dal tempo medio allo zero).</summary>
    public HistoryChartStyle DefaultStyle { get; set; } = HistoryChartStyle.Area;

    /// <summary>Linea di tendenza e fascia minimo–massimo (scelte in «Mostra»): solo per la latenza, non per i pacchetti persi.</summary>
    public bool ShowTrend { get; set; }

    /// <summary>
    /// Latenza storica (1.4.0): due gruppi di prove lontani tornano uniti, ma da un tratto tratteggiato e tenue che scende
    /// alla media in cui i tempi più bassi pesano di più (<see cref="LatencyScale.LowWeightedMean"/>) e ci resta per tutto
    /// il vuoto. Così il grafico non resta spezzato e il tratto non sembra una misura. Spento negli altri grafici.
    /// </summary>
    public bool BridgePauses { get; set; }

    /// <summary>Aspetto da cui leggere «Periodo intero» (null = il proprio): i pacchetti persi seguono la latenza sopra di loro.</summary>
    public string? PeriodLookKey { get; set; }

    /// <summary>Le prove (dalla più vecchia) e il tratto dell'asse.</summary>
    public void Show(DateTimeOffset[] times, IReadOnlyList<Series> series, DateTimeOffset from, DateTimeOffset to)
    {
        _times = times;
        _series = series;
        var end = to > from ? to : from.AddMinutes(10);
        // Lo zoom resta finché il tratto scelto sta ancora nel nuovo periodo (es. aggiornamento dei dati), altrimenti si azzera.
        if (_zoom is { } z && (z.From < from || z.To > end)) _zoom = null;
        _fullFrom = from;
        _fullTo = end;
        UpdateView();
        _hover = -1;
        ToolTip = Zoomed ? L.T("time-point-chart.double-click-back-to-view-before") : null;
        InvalidateVisual();
    }

    private const double Left = 56, Bottom = 22, Right = 8;

    /// <summary>
    /// Spazio sopra il grafico. Quando c'è una nota («Zoom · doppio clic per tornare», «Solo il tratto con prove…») il
    /// grafico scende e la nota sta sopra, nel suo spazio: fino alla 1.3.0 era scritta dentro il grafico, sopra i dati.
    /// </summary>
    private double Top => Zoomed || _yZoom is not null || Fitted ? 22 : 8;

    private Color ColorOf(Series s) => ChartLooks.ColorOf(LookKey, s.Name, s.Color);
    private double PlotW => Math.Max(1, ActualWidth - Left - Right);
    private double X(DateTimeOffset t) => Left + (t - _from).TotalSeconds / Math.Max(1, (_to - _from).TotalSeconds) * PlotW;

    private int Nearest(Point p)
    {
        var best = -1;
        var dist = 14.0;
        for (var i = 0; i < _times.Length; i++)
        {
            var d = Math.Abs(X(_times[i]) - p.X);
            if (d < dist) { dist = d; best = i; }
        }
        return best;
    }

    private void SetHover(int i)
    {
        if (i == _hover) return;
        _hover = i;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (w <= Left + 20 || h <= Top + Bottom + 10) return;
        var look = ChartLooks.Of(LookKey);
        var fg = ChartText.Foreground(this);
        var grid = ChartShapes.DottedGrid(this);
        UpdateView(); // «Periodo intero» può essere appena cambiato dal menu
        var shown = _series.Where(s => !look.IsHidden(s.Name)).Select(s => s with { Color = ColorOf(s) }).ToList();
        var style = ChartLooks.Style(LookKey) ?? DefaultStyle;
        // Asse sui tempi medi delle prove visibili (1.0.1): minimi e massimi non contano, così un picco isolato non schiaccia
        // tutto il resto; ciò che supera l'asse resta sul bordo, segnato. Asse manuale e massimo fisso (percentuali) come prima.
        bool InView(int i) => i < _times.Length && _times[i] >= _from && _times[i] <= _to;
        var points = shown.SelectMany(s => s.Values.Select((v, i) => (v, i))).Where(p => p.v is not null && InView(p.i)).Select(p => p.v!.Value).ToList();
        if (_yZoom is not null && _yZoomLook != (look.Axis, look.AxisMin, look.AxisMax)) _yZoom = null; // asse cambiato dal menu
        _axis = _yZoom
                ?? (Maximum > 0 || look.Axis == ChartAxis.Manual ? ChartAxis.Range(look, points, ChartShapes.NiceDecimal, Maximum > 0 ? Maximum : null)
                    : look.Axis == ChartAxis.Fit ? (points.Count == 0 ? (0, 1) : ChartAxis.Tight(LatencyScale.RobustBottom(points), LatencyScale.RobustTop(points)))
                    : (0, ChartShapes.NiceDecimal(Math.Max(1, LatencyScale.RobustTop(points)))));
        var (min, max) = _axis;
        var plotH = h - Top - Bottom;
        var plot = new Rect(Left, Top, PlotW, plotH);
        double Y(double v) => Top + plotH - plotH * Math.Clamp((v - min) / (max - min), 0, 1);
        foreach (var tick in AxisTicks.Pick(min, max, Format, AxisTicks.Most(plotH, LineChart.AxisLabelHeight)))
        {
            var y = Top + plotH * (1 - tick.Fraction);
            if (!look.HideGrid || tick.Fraction == 0) dc.DrawLine(grid, new Point(Left, y), new Point(Left + PlotW, y));
            var label = ChartText.Make(this, tick.Label, 11, fg);
            dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }

        var lastRight = double.NegativeInfinity;
        foreach (var (t, s) in TimeAxis.Ticks(_from, _to, PlotW))
        {
            var label = ChartText.Make(this, s, 11, fg);
            var lx = Math.Clamp(X(t) - label.Width / 2, Left - 4, w - label.Width);
            if (lx < lastRight + 6) continue;
            dc.DrawText(label, new Point(lx, h - Bottom + 4));
            lastRight = lx + label.Width;
        }

        if (_times.Length == 0 || shown.All(s => s.Values.All(v => v is null or 0)))
        {
            if (EmptyText.Length > 0)
            {
                var empty = ChartText.Make(this, EmptyText, 13, fg);
                dc.DrawText(empty, new Point(Left + (PlotW - empty.Width) / 2, Top + (plotH - empty.Height) / 2));
            }
            if (_times.Length == 0) return;
        }

        dc.PushClip(new RectangleGeometry(new Rect(Left - 6, 0, PlotW + 12, h)));
        var width = ChartLook.LineWidth();
        var baseline = Y(Math.Max(min, 0));
        // Larghezza delle colonne: dalla distanza più piccola fra due prove vicine sullo schermo, fra 2 e 12 px.
        var gap = double.PositiveInfinity;
        for (var i = 1; i < _times.Length; i++)
        {
            var d = X(_times[i]) - X(_times[i - 1]);
            if (d > 0.5) gap = Math.Min(gap, d);
        }
        var barW = Math.Clamp(double.IsInfinity(gap) ? 10 : gap * 0.6, 2, 12);
        var visibleCount = Enumerable.Range(0, _times.Length).Count(InView);
        var dot = visibleCount > 150 ? 2.2 : 3.2;
        foreach (var s in shown)
        {
            var brush = ChartShapes.Solid(s.Color);
            // Tratti di prove consecutive con risposta: una prova senza risposta interrompe linea, area e fascia, e le
            // interrompe anche una pausa lunga, per non disegnare un andamento fra due gruppi di prove lontani.
            var runs = PointRuns.Split(_times, s.Values);

            // Fascia tenue fra minimo e massimo di ogni prova (si spegne in «Mostra»).
            if (ShowTrend && !look.HideRange && s.Min is not null && s.Max is not null)
            {
                var band = ChartShapes.Solid(Color.FromArgb(0x26, s.Color.R, s.Color.G, s.Color.B));
                foreach (var r in runs.Where(r => r.Count >= 2))
                {
                    var top = r.Select(i => new Point(X(_times[i]), Y(s.Max[i] ?? s.Values[i]!.Value))).ToList();
                    var bottom = r.Select(i => new Point(X(_times[i]), Y(s.Min[i] ?? s.Values[i]!.Value))).ToList();
                    dc.DrawGeometry(band, null, ChartShapes.Band(top, bottom));
                }
            }

            if (style == HistoryChartStyle.Bars)
            {
                var fill = ChartShapes.Solid(Color.FromArgb(0xC0, s.Color.R, s.Color.G, s.Color.B));
                var hot = ChartShapes.Solid(s.Color);
                for (var i = 0; i < _times.Length && i < s.Values.Length; i++)
                {
                    if (s.Values[i] is not { } v) continue;
                    var x = X(_times[i]);
                    var y = Y(v);
                    dc.DrawRectangle(i == _hover ? hot : fill, null, new Rect(x - barW / 2, Math.Min(y, baseline), barW, Math.Max(1, Math.Abs(baseline - y))));
                }
            }
            else
            {
                foreach (var r in runs)
                {
                    var pts = r.Select(i => new Point(X(_times[i]), Y(s.Values[i]!.Value))).ToList();
                    if (pts.Count < 2) continue;
                    var line = new StreamGeometry();
                    using (var ctx = line.Open())
                    {
                        ctx.BeginFigure(pts[0], false, false);
                        for (var k = 1; k < pts.Count; k++) ctx.LineTo(pts[k], true, true);
                    }
                    line.Freeze();
                    if (style == HistoryChartStyle.Area)
                    {
                        // Area dal tempo medio allo zero: la parte "piena" è la latenza, si legge a colpo d'occhio.
                        var area = new StreamGeometry();
                        using (var ctx = area.Open())
                        {
                            ctx.BeginFigure(new Point(pts[0].X, baseline), true, true);
                            foreach (var p in pts) ctx.LineTo(p, false, false);
                            ctx.LineTo(new Point(pts[^1].X, baseline), false, false);
                        }
                        area.Freeze();
                        dc.DrawGeometry(ChartShapes.Fade(s.Color, 0x80), null, area);
                    }
                    dc.DrawGeometry(null, ChartShapes.Pen(brush, Math.Max(1, width * 0.75)), line);
                }
            }

            // Vuoti lunghi fra due gruppi di prove: un tratto tratteggiato all'altezza della media "buona" del bersaglio.
            if (BridgePauses && style != HistoryChartStyle.Bars
                && LatencyScale.LowWeightedMean(s.Values.Where(v => v is not null).Select(v => v!.Value)) is { } usual)
            {
                var bridgePen = new Pen(ChartShapes.Solid(Color.FromArgb(0xB0, s.Color.R, s.Color.G, s.Color.B)), Math.Max(1, width * 0.75))
                    { DashStyle = new DashStyle([3, 3], 0) };
                bridgePen.Freeze();
                var level = Y(usual);
                var labelled = false;
                foreach (var (a, b) in PointRuns.Pauses(_times, s.Values))
                {
                    var p0 = new Point(X(_times[a]), Y(s.Values[a]!.Value));
                    var p1 = new Point(X(_times[b]), Y(s.Values[b]!.Value));
                    // Scende (o sale) alla media in un tratto breve, poi resta piatta: il vuoto non ha un andamento.
                    var ramp = Math.Min(14, (p1.X - p0.X) * 0.15);
                    var bridge = new StreamGeometry();
                    using (var ctx = bridge.Open())
                    {
                        ctx.BeginFigure(p0, false, false);
                        ctx.LineTo(new Point(p0.X + ramp, level), true, true);
                        ctx.LineTo(new Point(p1.X - ramp, level), true, true);
                        ctx.LineTo(p1, true, true);
                    }
                    bridge.Freeze();
                    dc.DrawGeometry(null, bridgePen, bridge);
                    // Una sola scritta, sul primo vuoto abbastanza largo e visibile: dice che lì non ci sono prove.
                    if (labelled) continue;
                    var note = ChartText.Make(this, L.T("time-point-chart.no-tests-usually", Format(usual)), 10, fg);
                    var from = Math.Max(p0.X + ramp, Left);
                    var to = Math.Min(p1.X - ramp, Left + PlotW);
                    if (to - from < note.Width + 12) continue;
                    dc.PushOpacity(0.8);
                    dc.DrawText(note, new Point(from + (to - from - note.Width) / 2, level - note.Height - 3 < Top ? level + 3 : level - note.Height - 3));
                    dc.Pop();
                    labelled = true;
                }
            }

            var cardPen = ChartShapes.Pen(ChartShapes.CardBrush(this), 1.2);
            for (var i = 0; i < _times.Length && i < s.Values.Length; i++)
            {
                var x = X(_times[i]);
                if (s.Values[i] is { } v)
                {
                    if (style != HistoryChartStyle.Bars)
                        dc.DrawEllipse(brush, cardPen, new Point(x, Y(v)), i == _hover ? 4.5 : dot, i == _hover ? 4.5 : dot);
                    // Fuori scala: triangolino sul bordo in alto (pieno = il tempo medio, vuoto = solo il massimo); il valore vero col mouse.
                    var peak = ShowTrend && !look.HideRange ? s.Max?[i] ?? v : v;
                    if (peak > max && max > min)
                    {
                        var tri = new StreamGeometry();
                        using (var ctx = tri.Open())
                        {
                            ctx.BeginFigure(new Point(x, Top), true, true);
                            ctx.LineTo(new Point(x - 4, Top + 6), true, false);
                            ctx.LineTo(new Point(x + 4, Top + 6), true, false);
                        }
                        tri.Freeze();
                        dc.DrawGeometry(v > max ? brush : null, ChartShapes.Pen(brush, 1.2), tri);
                    }
                }
                else // nessuna risposta: una crocetta sullo zero
                {
                    var y0 = Top + plotH;
                    var warn = ChartShapes.Pen(ChartShapes.Solid(UiParts.WarnColor), 1.5);
                    dc.DrawLine(warn, new Point(x - 3, y0 - 6), new Point(x + 3, y0));
                    dc.DrawLine(warn, new Point(x + 3, y0 - 6), new Point(x - 3, y0));
                }
            }

            // Linee della media (dei tempi medi) e del picco (il massimo vero, sul bordo se fuori scala), dal tasto destro.
            var avgInView = Enumerable.Range(0, Math.Min(_times.Length, s.Values.Length)).Where(i => InView(i) && s.Values[i] is not null)
                .Select(i => s.Values[i]!.Value).ToList();
            var maxInView = Enumerable.Range(0, Math.Min(_times.Length, s.Values.Length)).Where(i => InView(i) && s.Values[i] is not null)
                .Select(i => s.Max?[i] ?? s.Values[i]!.Value).ToList();
            var onlyAverage = look.Clone();
            onlyAverage.Peak = false;
            var onlyPeak = look.Clone();
            onlyPeak.Average = false;
            ChartGuides.Draw(this, dc, plot, onlyAverage, s.Color, avgInView, Y, Format, label: true);
            ChartGuides.Draw(this, dc, plot, onlyPeak, s.Color, maxInView, Y, Format, label: true);

            // Linea di tendenza: minimi quadrati pesati, le prove molto irregolari (tanto jitter) pesano meno.
            if (ShowTrend && !look.HideTrend)
            {
                var idx = Enumerable.Range(0, Math.Min(_times.Length, s.Values.Length)).Where(i => InView(i) && s.Values[i] is not null).ToList();
                var xs = idx.Select(i => (_times[i] - _from).TotalSeconds).ToList();
                var ys = idx.Select(i => s.Values[i]!.Value).ToList();
                var spreads = idx.Select(i => s.Max?[i] is { } hi && s.Min?[i] is { } lo ? hi - lo : (double?)null).ToList();
                if (LatencyScale.WeightedTrend(xs, ys, spreads) is { } trend && xs.Count >= 3)
                {
                    var x0 = xs.Min();
                    var x1 = xs.Max();
                    var p0 = new Point(X(_from + TimeSpan.FromSeconds(x0)), Y(trend.Intercept + trend.Slope * x0));
                    var p1 = new Point(X(_from + TimeSpan.FromSeconds(x1)), Y(trend.Intercept + trend.Slope * x1));
                    var trendPen = new Pen(fg, 1.4) { DashStyle = new DashStyle([5, 3], 0) };
                    trendPen.Freeze();
                    dc.PushOpacity(0.8);
                    dc.DrawLine(trendPen, p0, p1);
                    var perDay = trend.Slope * 86400;
                    var text = ChartText.Make(this, L.T("time-point-chart.trend-day", perDay >= 0 ? "+" : "−", Math.Abs(perDay), AxisUnit).Replace("  ", " "), 10, fg);
                    dc.DrawText(text, new Point(Math.Max(Left, p1.X - text.Width), Math.Clamp(p1.Y - text.Height - 2, Top, Top + plotH - text.Height)));
                    dc.Pop();
                }
            }
        }
        dc.Pop();

        // Tratto scelto trascinando.
        if (_dragFrom is { } d0 && _dragTo is { } d1 && Math.Abs(d1 - d0) >= 1)
        {
            var c = ThemeManager.ColorOf(Metric.Memory);
            dc.DrawRectangle(ChartShapes.Solid(Color.FromArgb(0x38, c.R, c.G, c.B)), ChartShapes.Pen(ChartShapes.Solid(c), 1),
                new Rect(Math.Min(d0, d1), Top, Math.Abs(d1 - d0), plotH));
        }
        if (Zoomed || _yZoom is not null || Fitted)
        {
            var note = ChartText.Make(this, Zoomed || _yZoom is not null ? L.T("time-point-chart.zoomed-double-click-to-go-back")
                : L.T("time-point-chart.only-part-with-tests-right-click"), 10.5, fg);
            dc.PushOpacity(0.7);
            dc.DrawText(note, new Point(Math.Max(Left, Left + PlotW - note.Width - 4), Math.Max(0, Top - note.Height - 3)));
            dc.Pop();
        }
        if (HeightKey is not null && IsMouseOver)
        {
            // Maniglia del bordo in basso (si vede solo col mouse sopra il grafico).
            dc.PushOpacity(0.5);
            dc.DrawRoundedRectangle(fg, null, new Rect(Left + PlotW / 2 - 18, h - 3.5, 36, 3), 1.5, 1.5);
            dc.Pop();
        }

        if (_hover >= 0 && _hover < _times.Length)
        {
            var lines = new List<(Color?, string)>();
            foreach (var s in shown)
            {
                if (_hover >= s.Values.Length) continue;
                var v = s.Values[_hover];
                var range = s.Min?[_hover] is { } lo && s.Max?[_hover] is { } hi ? $" (min {Format(lo)}, max {Format(hi)})" : "";
                lines.Add((s.Color, v is { } x ? $"{s.Name}  {Format(x)}{range}" : L.T("time-point-chart.no-reply", s.Name)));
            }
            ChartHover.DrawBox(this, dc, X(_times[_hover]), plot, TimeAxis.When(_times[_hover]), lines);
        }
    }
}
