using IntExt.Core.Charts;
using IntExt.Core.Resources;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Grafico dello storico di sistema: una o più serie su intervalli di tempo regolari, come colonne, linee o aree
/// (stessa scelta dello Storico della rete), su un asse del tempo vero (data e ora).
/// <para>
/// Il tratto mostrato (<see cref="ChartSpan"/>) può essere più largo dei dati: il periodo prima del primo dato e il futuro
/// restano vuoti, con una riga verticale "adesso". Gli intervalli senza dati in mezzo (PC spento o in sospensione,
/// servizio fermo) sono uno "spento": un tratteggio leggero sullo zero, con la scritta se c'è spazio, e le curve (anche
/// il picco tratteggiato) scendono a zero ai suoi bordi. Un tratto di dati troppo breve per vedersi diventa un punto con
/// una colonnina. Media e picco contano solo gli intervalli con dati. Il dettaglio dell'intervallo sotto il mouse compare
/// nel grafico; trascinando si sceglie un tratto da ingrandire (<see cref="ZoomRequested"/>), doppio clic torna indietro.
/// </para>
/// </summary>
public sealed class ResourceChart : FrameworkElement
{
    public sealed record Series(string Label, Color Color, double[] Values, bool Dashed = false);

    /// <summary>
    /// Tratto di tempo mostrato, l'istante di adesso e il primo dato mai registrato (prima: vuoto, non "spento").
    /// <paramref name="SavedUntil"/> = fine dell'ultimo minuto salvato dal servizio: se è recente, il tratto da lì ad
    /// adesso tiene l'ultimo valore invece di essere "spento" (vedi <see cref="HistoryHold"/>).
    /// </summary>
    public sealed record ChartSpan(DateTimeOffset From, DateTimeOffset To, DateTimeOffset Now, DateTimeOffset? DataStart,
        DateTimeOffset? SavedUntil = null);

    /// <summary>Data = dati salvati; Hold = minuto in corso, non ancora salvato (ultimo valore); Off = spento; Blank = vuoto.</summary>
    private enum Slot { Data, Hold, Off, Blank }

    private static bool On(Slot k) => k is Slot.Data or Slot.Hold;

    private IReadOnlyList<Series> _series = [];
    private DateTimeOffset[] _starts = [];
    private bool[] _has = [];
    private int _bucketSeconds = 300;
    private ChartSpan _span = new(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now, DateTimeOffset.Now, null);
    private int _hover = -1;
    private (int From, int To)? _hold;
    private HistoryChartStyle _style = HistoryChartStyle.Line;
    private double? _dragFrom, _dragTo;

    /// <summary>Massimo fisso dell'asse (es. 100 per le percentuali); null = scala automatica.</summary>
    public double? Maximum { get; set; }

    /// <summary>Testo di un valore (asse e dettaglio).</summary>
    public Func<double, string> Format { get; set; } = v => v.ToString("0", CultureInfo.CurrentCulture);

    /// <summary>Scala automatica "a byte" (1, 2, 5, 10 KB/MB...) invece che decimale.</summary>
    public bool Bytes { get; set; }

    /// <summary>Righe in più nel dettaglio dell'intervallo i (es. letture e scritture sotto l'attività del disco).</summary>
    public Func<int, IEnumerable<string>>? Extra { get; set; }

    /// <summary>Dettaglio di un intervallo senza dati (es. "PC spento o servizio fermo").</summary>
    public string NoDataText { get; set; } = L.T("resource-chart.pc-off-asleep-or-service-stopped");

    /// <summary>Chiave per la personalizzazione col tasto destro (vedi <see cref="ChartLooks"/>); null = nessun menu.</summary>
    public string? LookKey { get; set; }

    /// <summary>Trascinando sul grafico: il tratto da ingrandire (la pagina allarga tutti i grafici insieme).</summary>
    public event Action<DateTimeOffset, DateTimeOffset>? ZoomRequested;

    /// <summary>Doppio clic sul grafico: torna alla vista normale.</summary>
    public event Action? ZoomReset;

    /// <summary>Asse verticale disegnato adesso (da zero, stretto sui dati o manuale: vedi <see cref="ChartAxis"/>).</summary>
    private (double Min, double Max) _axis = (0, 1);

    public ResourceChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null || _series.Count == 0 ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = _series.Select(s => (s.Label, ColorOf(s))).ToList(),
            PageStyle = _style,
            PageHasStyleButtons = true,
            Axis = true,
            AxisManual = !Bytes,
            CurrentAxis = () => _axis,
        });
        ThemeManager.Changed += InvalidateVisual;
        MouseMove += (_, e) => OnMove(e.GetPosition(this).X);
        MouseLeave += (_, _) => SetHover(-1);
        MouseLeftButtonDown += OnDown;
        MouseLeftButtonUp += OnUp;
        LostMouseCapture += (_, _) => { if (_dragFrom is not null) { _dragFrom = _dragTo = null; InvalidateVisual(); } };
    }

    public HistoryChartStyle ChartStyle
    {
        get => _style;
        set
        {
            if (_style == value) return;
            _style = value;
            InvalidateVisual();
        }
    }

    private Color ColorOf(Series s) => ChartLooks.ColorOf(LookKey, s.Label, s.Color);

    /// <summary>
    /// Mostra le serie: un valore per intervallo (<paramref name="starts"/>, lunghi <paramref name="bucketSeconds"/>).
    /// <paramref name="span"/> = tratto dell'asse; null = dal primo all'ultimo intervallo.
    /// </summary>
    public void Show(DateTimeOffset[] starts, bool[] hasData, int bucketSeconds, IReadOnlyList<Series> series, ChartSpan? span = null)
    {
        _starts = starts;
        _has = hasData;
        _bucketSeconds = Math.Max(1, bucketSeconds);
        var now = DateTimeOffset.Now;
        _span = span ?? (starts.Length == 0
            ? new ChartSpan(now.AddDays(-1), now, now, null)
            : new ChartSpan(starts[0], starts[^1].AddSeconds(_bucketSeconds), now, null));
        // Il minuto in corso non è ancora salvato: tiene l'ultimo valore invece di scendere a zero.
        _hold = null;
        if (HistoryHold.Trailing(starts, hasData, _bucketSeconds, _span.Now, _span.SavedUntil) is { } hold)
        {
            _hold = (hold.From, hold.To);
            series = series.Select(s =>
            {
                var values = (double[])s.Values.Clone();
                for (var i = hold.From; i <= hold.To && i < values.Length; i++) values[i] = values[hold.Last];
                return s with { Values = values };
            }).ToList();
        }
        _series = series;
        _hover = -1;
        InvalidateVisual();
    }

    private const double Left = 64, Bottom = 22, Top = 8, Right = 6;

    private double PlotW => Math.Max(1, ActualWidth - Left - Right);
    private double SpanSeconds => Math.Max(1, (_span.To - _span.From).TotalSeconds);
    private double X(DateTimeOffset t) => Left + (t - _span.From).TotalSeconds / SpanSeconds * PlotW;
    private DateTimeOffset TimeAt(double x) => _span.From.AddSeconds(Math.Clamp((x - Left) / PlotW, 0, 1) * SpanSeconds);
    private DateTimeOffset EndOf(int i) => _starts[i].AddSeconds(_bucketSeconds);

    private Slot Kind(int i)
    {
        if (_has[i]) return Slot.Data;
        if (_hold is { } h && i >= h.From && i <= h.To) return Slot.Hold;
        if (_starts[i] >= _span.Now) return Slot.Blank;                                  // futuro
        if (_span.DataStart is { } first && EndOf(i) <= first) return Slot.Blank;          // prima del primo dato
        return Slot.Off;
    }

    /// <summary>Centro del punto i: a metà dell'intervallo, o fra il suo inizio e adesso per l'intervallo in corso.</summary>
    private double Center(int i)
    {
        var end = EndOf(i) > _span.Now && _starts[i] <= _span.Now ? _span.Now : EndOf(i);
        return (X(_starts[i]) + X(end)) / 2;
    }

    private int IndexAt(double x)
    {
        if (_starts.Length == 0 || x < Left || x > Left + PlotW) return -1;
        var t = TimeAt(x);
        var i = (int)Math.Floor((t - _starts[0]).TotalSeconds / _bucketSeconds);
        if (i < 0 || i >= _starts.Length || Kind(i) == Slot.Blank) return -1;
        return i;
    }

    private void OnMove(double x)
    {
        if (_dragFrom is not null)
        {
            _dragTo = Math.Clamp(x, Left, Left + PlotW);
            InvalidateVisual();
            return;
        }
        SetHover(IndexAt(x));
    }

    private void SetHover(int index)
    {
        if (index == _hover) return;
        _hover = index;
        InvalidateVisual();
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (ZoomRequested is null || _starts.Length == 0) return;
        var p = e.GetPosition(this);
        if (p.X < Left || p.X > Left + PlotW || p.Y > ActualHeight - Bottom) return;
        e.Handled = true; // qui trascinare è lo zoom del grafico: nient'altro deve reagire a questo clic
        if (e.ClickCount == 2)
        {
            _dragFrom = _dragTo = null;
            ZoomReset?.Invoke();
            return;
        }
        _dragFrom = _dragTo = p.X;
        CaptureMouse();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragFrom is not { } a) return;
        var b = _dragTo ?? a;
        _dragFrom = _dragTo = null;
        ReleaseMouseCapture();
        InvalidateVisual();
        if (Math.Abs(b - a) < 8) return;
        ZoomRequested?.Invoke(TimeAt(Math.Min(a, b)), TimeAt(Math.Max(a, b)));
    }

    private string When(int i)
    {
        var start = _starts[i].LocalDateTime;
        var end = start.AddSeconds(_bucketSeconds);
        var it = L.Culture;
        return _bucketSeconds >= 86400 ? start.ToString("dddd d MMMM", it)
            : start.Date == DateTime.Today ? $"{start:HH:mm}–{end:HH:mm}"
            : $"{start.ToString("ddd d MMM", it)} {start:HH:mm}–{end:HH:mm}";
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var n = _starts.Length;
        if (n == 0 || _series.Count == 0 || w <= Left + 10 || h <= Bottom + Top + 10) return;
        var look = ChartLooks.Of(LookKey);
        var style = ChartLooks.Style(LookKey) ?? _style;
        var shown = _series.Where(s => !look.IsHidden(s.Label)).Select(s => s with { Color = ColorOf(s) }).ToList();
        var text = ChartShapes.Primary(this);
        var grid = ChartShapes.DottedGrid(this);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _axis = ChartAxis.Range(look, shown.SelectMany(s => s.Values.Where((_, i) => i < _has.Length && _has[i])), Bytes ? ChartShapes.NiceBytes : ChartShapes.NiceDecimal, Maximum);
        var (min, max) = _axis;
        var plotH = h - Bottom - Top;
        var plot = new Rect(Left, Top, PlotW, plotH);
        var baseline = Top + plotH;
        foreach (var tick in AxisTicks.Pick(min, max, Format, AxisTicks.Most(plotH, LineChart.AxisLabelHeight)))
        {
            var y = Top + plotH * (1 - tick.Fraction);
            if (!look.HideGrid || tick.Fraction == 0) dc.DrawLine(grid, new Point(Left, y), new Point(Left + PlotW, y));
            var label = Label(tick.Label, text, dpi);
            dc.DrawText(label, new Point(Left - 8 - label.Width, y - label.Height / 2));
        }

        double Y(double v) => Top + plotH - plotH * Math.Clamp((v - min) / (max - min), 0, 1);
        var kinds = new Slot[n];
        for (var i = 0; i < n; i++) kinds[i] = Kind(i);

        dc.PushClip(new RectangleGeometry(new Rect(Left, 0, PlotW, h)));
        if (_hover >= 0)
        {
            var c = ThemeManager.ColorOf(Metric.Memory);
            var x0 = X(_starts[_hover]);
            dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x26, c.R, c.G, c.B)), null,
                new Rect(x0, Top, Math.Max(3, X(EndOf(_hover)) - x0), plotH), 2, 2);
        }

        DrawOff(dc, kinds, baseline, text, dpi);

        // Tratti di dati consecutivi: ognuno disegnato a sé, così scende a zero ai bordi e non attraversa lo spento.
        var runs = new List<(int From, int To)>();
        for (var i = 0; i < n; i++)
        {
            if (!On(kinds[i])) continue;
            var j = i;
            while (j + 1 < n && On(kinds[j + 1])) j++;
            runs.Add((i, j));
            i = j;
        }
        var solid = shown.Where(s => !s.Dashed).ToList();
        var width = ChartLook.LineWidth();
        foreach (var (a, b) in runs)
        {
            // Troppo breve per vedersi (pochi pixel): un punto con una colonnina, in tutti gli stili.
            if (Center(b) - Center(a) < 6 && X(EndOf(b)) - X(_starts[a]) < 8)
            {
                foreach (var s in solid) DrawShort(dc, s, a, b, Y, baseline);
                continue;
            }
            if (style == HistoryChartStyle.Bars)
            {
                var barW0 = 0.8 / Math.Max(1, solid.Count);
                for (var i = a; i <= b; i++)
                {
                    var x0 = X(_starts[i]);
                    var slot = X(EndOf(i)) - x0;
                    var barW = Math.Max(1, slot * barW0);
                    for (var k = 0; k < solid.Count; k++)
                    {
                        var v = solid[k].Values[i];
                        var bh = baseline - Y(v);
                        if (bh > 0.5)
                            dc.DrawRectangle(ChartShapes.Solid(solid[k].Color), null,
                                new Rect(x0 + slot * 0.1 + k * barW, Y(v), Math.Max(1, barW - (barW > 3 ? 1 : 0)), bh));
                    }
                }
                // Le serie tratteggiate (picchi) restano linee anche con le colonne.
                foreach (var s in shown.Where(s => s.Dashed)) DrawRun(dc, s, a, b, kinds, Y, baseline, area: false, width);
            }
            else
            {
                foreach (var s in shown) DrawRun(dc, s, a, b, kinds, Y, baseline, area: style == HistoryChartStyle.Area && !s.Dashed, width);
            }
        }

        // Adesso: una riga verticale, oltre la quale il grafico resta vuoto.
        if (_span.Now > _span.From && _span.Now < _span.To)
        {
            var x = X(_span.Now);
            var accent = ChartShapes.Resource(this, "AppAccentBrush", ChartShapes.Solid(ThemeManager.ColorOf(Metric.Memory)));
            dc.PushOpacity(0.8);
            dc.DrawLine(ChartShapes.Pen(accent, 1, dashed: true), new Point(x, Top), new Point(x, baseline));
            // La scritta sta a destra della riga, dove il grafico è vuoto: a sinistra finiva sopra gli ultimi dati.
            // Solo se a destra non c'è posto (la riga è a ridosso del bordo) passa a sinistra.
            var now = Label(L.T("resource-chart.now"), accent, dpi);
            dc.DrawText(now, new Point(x + 4 + now.Width <= Left + PlotW ? x + 4 : x - now.Width - 4, Top));
            dc.Pop();
        }

        // Tratto scelto trascinando.
        if (_dragFrom is { } d0 && _dragTo is { } d1 && Math.Abs(d1 - d0) >= 1)
        {
            var c = ThemeManager.ColorOf(Metric.Memory);
            dc.DrawRectangle(ChartShapes.Solid(Color.FromArgb(0x38, c.R, c.G, c.B)), ChartShapes.Pen(ChartShapes.Solid(c), 1),
                new Rect(Math.Min(d0, d1), Top, Math.Abs(d1 - d0), plotH));
        }
        dc.Pop();

        var guides = solid;
        foreach (var s in guides)
            ChartGuides.Draw(this, dc, plot, look, s.Color, s.Values.Where((_, i) => i < _has.Length && _has[i]), Y, Format, label: guides.Count == 1);

        // Asse del tempo: tacche su orari tondi, con la data dove serve.
        var lastRight = double.NegativeInfinity;
        foreach (var (t, s) in TimeAxis.Ticks(_span.From, _span.To, PlotW))
        {
            var label = Label(s, text, dpi);
            var lx = Math.Clamp(X(t) - label.Width / 2, Left - 4, w - label.Width);
            if (lx < lastRight + 6) continue;
            dc.DrawText(label, new Point(lx, h - Bottom + 4));
            lastRight = lx + label.Width;
        }

        if (_hover >= 0 && _hover < n && _dragFrom is null)
        {
            var lines2 = new List<(Color?, string)>();
            if (kinds[_hover] == Slot.Off) lines2.Add((null, L.T("resource-chart.off-no-data", NoDataText)));
            else if (kinds[_hover] == Slot.Hold)
            {
                lines2.Add((null, L.T("resource-chart.in-progress-last-value-saved-service")));
                foreach (var s in shown) lines2.Add((s.Color, $"{s.Label}  {Format(s.Values[_hover])}"));
            }
            else
            {
                foreach (var s in shown) lines2.Add((s.Color, $"{s.Label}  {Format(s.Values[_hover])}"));
                if (Extra is not null) foreach (var e in Extra(_hover)) lines2.Add((null, e));
            }
            ChartHover.DrawBox(this, dc, Center(_hover), plot, When(_hover), lines2);
        }
    }

    /// <summary>Spento: niente sfondo, solo un tratteggio leggero sullo zero e la scritta "spento" se il tratto è abbastanza largo.</summary>
    private void DrawOff(DrawingContext dc, Slot[] kinds, double baseline, Brush text, double dpi)
    {
        var dashed = new Pen(text, 1.6) { DashStyle = new DashStyle([1, 3.5], 0), DashCap = PenLineCap.Round };
        dashed.Freeze();
        for (var i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] != Slot.Off) continue;
            var j = i;
            while (j + 1 < kinds.Length && kinds[j + 1] == Slot.Off) j++;
            var x0 = X(_starts[i]);
            var end = EndOf(j) > _span.Now ? _span.Now : EndOf(j);
            var x1 = X(end);
            dc.PushOpacity(0.5);
            dc.DrawLine(dashed, new Point(x0, baseline - 1), new Point(x1, baseline - 1));
            dc.Pop();
            if (x1 - x0 > 70)
            {
                var label = Label(L.T("resource-chart.off"), text, dpi);
                dc.PushOpacity(0.55);
                dc.DrawText(label, new Point((x0 + x1 - label.Width) / 2, baseline - label.Height - 3));
                dc.Pop();
            }
            i = j;
        }
    }

    /// <summary>
    /// Un tratto di dati da a a b come linea (o area): se prima o dopo c'è uno spento o il vuoto, la curva scende a zero
    /// sul bordo dell'intervallo; il tratto in corso finisce su adesso senza scendere.
    /// </summary>
    private void DrawRun(DrawingContext dc, Series s, int a, int b, Slot[] kinds, Func<double, double> y, double baseline, bool area, double width)
    {
        var run = new List<Point>();
        if (a > 0 && !On(kinds[a - 1])) run.Add(new Point(X(_starts[a]), baseline));
        for (var k = a; k <= b; k++) run.Add(new Point(Center(k), y(s.Values[k])));
        var live = EndOf(b) > _span.Now && _starts[b] <= _span.Now;
        if (!live && b + 1 < kinds.Length && !On(kinds[b + 1])) run.Add(new Point(X(EndOf(b)), baseline));
        if (run.Count == 1) run.Add(run[0]);
        if (area) dc.DrawGeometry(ChartShapes.Fade(s.Color, 0x60), null, ChartShapes.Line(run, baseline));
        if (s.Dashed)
        {
            var pen = ChartShapes.Pen(ChartShapes.Solid(s.Color), Math.Max(1, width * 0.6), dashed: true);
            dc.DrawGeometry(null, pen, ChartShapes.Line(run));
        }
        else ChartShapes.GlowLine(dc, ChartShapes.Line(run), s.Color, width);
    }

    /// <summary>Tratto brevissimo: colonnina fino al valore più alto e un punto in cima, centrati sul tratto.</summary>
    private void DrawShort(DrawingContext dc, Series s, int a, int b, Func<double, double> y, double baseline)
    {
        var v = Enumerable.Range(a, b - a + 1).Max(i => s.Values[i]);
        var x = (Center(a) + Center(b)) / 2;
        var top = y(v);
        dc.PushOpacity(0.55);
        dc.DrawRoundedRectangle(ChartShapes.Solid(s.Color), null, new Rect(x - 2.5, top, 5, Math.Max(1, baseline - top)), 2, 2);
        dc.Pop();
        dc.DrawEllipse(ChartShapes.Solid(s.Color), ChartShapes.Pen(ChartShapes.CardBrush(this), 1.5), new Point(x, top), 4, 4);
    }

    private static FormattedText Label(string s, Brush brush, double dpi) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text"), 11, brush, dpi);
}
