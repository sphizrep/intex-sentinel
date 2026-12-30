using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using IntExt.Core.Charts;

namespace IntExt.App;

/// <summary>
/// Grafico ad area del pannello Sistema: linea morbida con riempimento sfumato, griglia leggera con scala,
/// punto sul valore attuale e, passando il mouse, il valore di quell'istante (solo nel grafico sotto il mouse,
/// o in tutti insieme se è attivo <see cref="ChartHover.Sync"/>).
/// </summary>
public sealed class MetricChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(MetricChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryValuesProperty = DependencyProperty.Register(
        nameof(SecondaryValues), typeof(double[]), typeof(MetricChart),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    /// <summary>Seconda serie opzionale (es. upload), disegnata come sola linea.</summary>
    public double[] SecondaryValues { get => (double[])GetValue(SecondaryValuesProperty); set => SetValue(SecondaryValuesProperty, value); }

    /// <summary>Massimo della scala; 0 = automatico, arrotondato a un valore leggibile in byte.</summary>
    public double Maximum { get; set; }

    /// <summary>
    /// Percentuale con scala automatica (stile del mockup): la scala sale fino al valore tondo sopra il picco
    /// (almeno 10 %, al massimo 100 %), così anche un carico basso si legge; la scala è scritta in alto a sinistra.
    /// </summary>
    public bool Percent { get; set; }

    /// <summary>Numero di punti dell'intervallo pieno: con meno valori il grafico parte da destra.</summary>
    public int Capacity { get; set; } = 60;

    /// <summary>Durata dell'intervallo mostrato, per le etichette del tempo.</summary>
    public int RangeSeconds { get; set; } = 60;

    /// <summary>Secondi riassunti da ogni punto (1 = un campione al secondo); oltre 1 i punti sono medie.</summary>
    public int StepSeconds { get; set; } = 1;

    /// <summary>Minimo e picco di ogni punto (stessa lunghezza di <see cref="Values"/>): fascia chiara attorno alla linea.</summary>
    public double[]? MinValues { get; set; }
    public double[]? MaxValues { get; set; }

    /// <summary>Imposta valori, capacità, passo e fascia da una serie dello storico.</summary>
    public void Show(IntExt.Core.RangeSeries series, int rangeSeconds)
    {
        Capacity = series.Capacity;
        RangeSeconds = rangeSeconds;
        StepSeconds = series.StepSeconds;
        MinValues = series.HasBand ? series.Min : null;
        MaxValues = series.HasBand ? series.Max : null;
        Values = series.Values;
        InvalidateVisual();
    }

    private bool HasBand => StepSeconds > 1 && MinValues is { } lo && MaxValues is { } hi && lo.Length == Values.Length && hi.Length == Values.Length;

    public Color Color { get; set; } = Colors.SteelBlue;
    public Color SecondaryColor { get; set; } = Colors.Gray;

    public Func<double, string> Format { get; set; } = v => $"{v:0}%";
    public string PrimaryPrefix { get; set; } = "";
    public string SecondaryPrefix { get; set; } = "";

    private Rect _plot;

    /// <summary>Dove stanno i numeri dell'asse scritti dentro il grafico: le linee ci si interrompono dietro.</summary>
    private readonly List<Rect> _axisLabels = new();

    /// <summary>Chiave per la personalizzazione col tasto destro (il menu è quello della scheda, vedi <see cref="MetricCard"/>).</summary>
    public string? LookKey { get; set; }

    /// <summary>
    /// Assi accennati (Sistema · Componenti): valori piccoli e in trasparenza sulle righe della griglia a sinistra e tempo
    /// sotto il grafico ("5 min fa" … "adesso"), al posto della sola scala in alto. Come <see cref="LineChart.FaintAxes"/>.
    /// </summary>
    public bool FaintAxes { get; set; }

    /// <summary>Spazio sotto il grafico per le etichette del tempo con <see cref="FaintAxes"/>.</summary>
    private const double FaintAxisHeight = 13;

    /// <summary>Nome della seconda serie (es. "Upload"), per poterla nascondere.</summary>
    public string SecondaryName { get; set; } = "";

    public MetricChart()
    {
        ChartHover.Attach(this);
        ChartLooks.Track(this);
        ThemeManager.Changed += InvalidateVisual;
        Cursor = Cursors.Cross;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_plot.Width <= 0) return;
        ChartHover.Set(this, Math.Clamp((e.GetPosition(this).X - _plot.Left) / _plot.Width, 0, 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ChartHover.Set(this, null);
    }

    /// <summary>"12 s fa", "3 min fa", "2 h 10 min fa".</summary>
    public static string Ago(double seconds)
    {
        if (seconds < 1) return L.T("metric-chart.now");
        if (seconds < 90) return L.T("common.ago", $"{seconds:0} s");
        if (seconds < 5400) return L.T("common.ago", $"{seconds / 60:0} min");
        var minutes = (int)Math.Round(seconds / 60);
        return L.T("common.ago", minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min");
    }

    /// <summary>Etichetta di una durata: "60 s", "5 min", "4 h".</summary>
    public static string Span(int seconds) =>
        seconds < 120 ? $"{seconds} s" : seconds < 7200 ? $"{seconds / 60} min" : $"{seconds / 3600} h";

    /// <summary>
    /// Quante divisioni dell'asse stanno in un grafico con i numeri scritti dentro (corpo 9,5): ogni numero sta appeso
    /// sotto la sua riga, e fra due righe restano due altezze di testo, così i numeri non si toccano mai.
    /// </summary>
    internal static int FaintLines(double plotHeight) => Math.Clamp((int)(plotHeight / 27), 1, 5);

    /// <summary>
    /// Valori sulle righe della griglia e tempo in quarti sotto il grafico; le etichette si diradano quando il grafico è
    /// basso o stretto. Con la griglia nascosta restano i numeri.
    /// </summary>
    private void DrawFaintAxes(DrawingContext dc, Rect plot, IReadOnlyList<AxisTicks.Tick> ticks, Brush fg)
    {
        dc.PushOpacity(0.6);
        // Ogni numero sta appeso sotto la sua riga (con quello in cima sotto e gli altri sopra, i primi due finivano
        // attaccati); lo zero sta sopra la riga di base, e si scrive solo se fra lui e il numero sopra resta dell'aria.
        var lowest = plot.Height * ticks.Where(t => t.Fraction > 0).Select(t => t.Fraction).DefaultIfEmpty(1).Min();
        foreach (var tick in ticks)
        {
            if (tick.Fraction == 0 && (plot.Height < 60 || lowest < 36)) continue;
            var y = plot.Bottom - plot.Height * tick.Fraction;
            var label = ChartText.Make(this, tick.Label, 9.5, fg);
            var at = new Point(plot.Left + 2, tick.Fraction > 0 ? y + 1 : y - label.Height);
            dc.DrawText(label, at);
            _axisLabels.Add(ChartShapes.LabelBox(at, label));
        }
        var parts = plot.Width >= 360 ? 4 : plot.Width >= 180 ? 2 : 1;
        for (var i = 0; i <= parts; i++)
        {
            var text = i == parts ? L.T("metric-chart.now") : Ago(RangeSeconds * (1 - (double)i / parts));
            var label = ChartText.Make(this, text, 9.5, fg);
            var x = plot.Left + plot.Width * i / parts;
            var lx = i == 0 ? plot.Left : i == parts ? plot.Right - label.Width - LineChart.NowDotRoom : x - label.Width / 2;
            dc.DrawText(label, new Point(lx, plot.Bottom + 1));
        }
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 60 || h < 50) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // riceve il mouse su tutta l'area

        var secondary = ChartText.Foreground(this);
        var look = ChartLooks.Of(LookKey);
        var style = ChartLooks.Style(LookKey) ?? HistoryChartStyle.Area;
        var secondValues = SecondaryName.Length > 0 && look.IsHidden(SecondaryName) ? [] : SecondaryValues;
        var band = HasBand && style != HistoryChartStyle.Bars;
        var peak = Math.Max(Values.DefaultIfEmpty(0).Max(), secondValues.DefaultIfEmpty(0).Max());
        if (band) peak = Math.Max(peak, MaxValues!.DefaultIfEmpty(0).Max());
        var max = Percent
            ? Math.Min(100, ChartShapes.NiceDecimal(Math.Max(10, peak * 1.2)))
            : Maximum > 0 ? Maximum : ChartShapes.NiceBytes(Math.Max(1, peak * 1.1));

        // Stile "Costellazione" (mockup approvato): niente assi né etichette, solo una griglia a puntini, la scala
        // scritta piano in alto a sinistra e lo spazio a destra per il punto bianco del valore di adesso.
        // Senza i numeri sull'asse la scala è una scritta sola: sta sopra il grafico, nel suo spazio (fino alla 1.3.0 era
        // dentro, in alto a sinistra, e la linea le passava sopra).
        var top = FaintAxes ? 10 : 16;
        var plot = new Rect(0, top, Math.Max(10, w - 12), Math.Max(10, h - top - 8 - (FaintAxes ? FaintAxisHeight : 0)));
        _plot = plot;
        var dotted = ChartShapes.DottedGrid(this);
        // Con i numeri sull'asse le righe sono quelle dei numeri (mai più «33%» e «67%»); senza, restano i terzi.
        IReadOnlyList<AxisTicks.Tick> ticks = FaintAxes ? AxisTicks.Pick(0, max, Format, FaintLines(plot.Height)) : [];
        var lines = FaintAxes ? ticks.Where(t => t.Fraction > 0).Select(t => t.Fraction) : [1.0 / 3, 2.0 / 3, 1];
        if (!look.HideGrid)
            foreach (var at in lines)
            {
                var gy = Math.Round(plot.Bottom - plot.Height * at) + 0.5;
                dc.DrawLine(dotted, new Point(plot.Left, gy), new Point(plot.Right, gy));
            }
        dc.DrawLine(dotted, new Point(plot.Left, plot.Bottom - 0.5), new Point(plot.Right, plot.Bottom - 0.5));
        _axisLabels.Clear();
        if (FaintAxes) DrawFaintAxes(dc, plot, ticks, secondary);
        else
        {
            dc.PushOpacity(0.6);
            var scale = ChartText.Make(this, L.T("metric-chart.scale", Format(max)), 10.5, secondary);
            dc.DrawText(scale, new Point(plot.Left + 2, Math.Max(0, plot.Top - scale.Height - 1)));
            dc.Pop();
        }

        var step = plot.Width / Math.Max(1, Capacity - 1);
        var main = Points(Values, max, plot, step);
        var second = Points(secondValues, max, plot, step);
        var color = ChartShapes.Solid(Color);
        var width = IntExt.Core.Charts.ChartLook.LineWidth();
        if (style == HistoryChartStyle.Bars)
        {
            DrawBars(dc, plot, max, secondValues);
        }
        else if (main.Count >= 2)
        {
            // Fascia minimo–picco: con un punto ogni 15 s o 5 min la linea è la media, la fascia mostra i picchi brevi.
            if (band) dc.DrawGeometry(ChartShapes.Fade(Color, 0x30), null, ChartShapes.Band(Points(MaxValues!, max, plot, step), Points(MinValues!, max, plot, step)));
            if (style == HistoryChartStyle.Area) dc.DrawGeometry(ChartShapes.Fade(Color, 0x60), null, ChartShapes.Line(main, plot.Bottom));
            // Dietro i numeri dell'asse le linee si interrompono: il numero resta leggibile, il riempimento resta intero.
            var around = ChartShapes.Around(new Size(w, h), _axisLabels);
            if (around is not null) dc.PushClip(around);
            if (second.Count >= 2) ChartShapes.GlowLine(dc, ChartShapes.Line(second), SecondaryColor, width);
            ChartShapes.GlowLine(dc, ChartShapes.Line(main), Color, width);
            if (around is not null) dc.Pop();
        }
        double Y(double v) => plot.Bottom - Math.Clamp(v / max, 0, 1) * (plot.Height - 1) - 0.5;
        ChartGuides.Draw(this, dc, plot, look, Color, Values, Y, Format, label: secondValues.Length == 0);
        if (secondValues.Length > 0) ChartGuides.Draw(this, dc, plot, look, SecondaryColor, secondValues, Y, Format, label: false);
        var ring = ChartShapes.Pen(ChartShapes.CardBrush(this), 2);
        var hover = ChartHover.For(this);
        if (hover is null && style != HistoryChartStyle.Bars)
        {
            if (second.Count >= 1) ChartShapes.NowDot(dc, second[^1], SecondaryColor);
            if (main.Count >= 1) ChartShapes.NowDot(dc, main[^1], Color);
        }

        if (hover is not { } f || main.Count == 0) return;

        // Mouse: linea verticale, punto sul valore e riquadro con istante e valore.
        var index = (int)Math.Round(f * (Capacity - 1)) - (Capacity - Values.Length);
        var x = plot.Left + f * plot.Width;
        dc.DrawLine(ChartShapes.Pen(secondary, 1), new Point(x, plot.Top), new Point(x, plot.Bottom));
        var text = L.T("metric-chart.no-data");
        if (index >= 0 && index < Values.Length)
        {
            dc.DrawEllipse(color, ring, main[index], 4.5, 4.5);
            text = PrimaryPrefix + Format(Values[index]);
            if (band) text += L.T("metric-chart.min-peak", Format(MinValues![index]), Format(MaxValues![index]));
            var j = index - (Values.Length - secondValues.Length);
            if (j >= 0 && j < secondValues.Length)
            {
                dc.DrawEllipse(ChartShapes.Solid(SecondaryColor), ring, second[j], 4.5, 4.5);
                text += "   " + SecondaryPrefix + Format(secondValues[j]);
            }
        }
        var when = ChartText.Make(this, (StepSeconds > 1 ? L.T("metric-chart.average", IntExt.Core.SampleSteps.Label(StepSeconds)) : "") + Ago((1 - f) * RangeSeconds), 11, secondary);
        var value = ChartText.Make(this, text, 12, ChartShapes.Primary(this), bold: true);
        var boxW = when.Width + value.Width + 26;
        var boxH = Math.Max(when.Height, value.Height) + 10;
        var boxX = Math.Clamp(x - boxW / 2, 0, Math.Max(0, w - boxW));
        var box = new Rect(boxX, 0, boxW, boxH);
        dc.DrawRoundedRectangle(ChartShapes.Resource(this, "AppSelectedBrush", Brushes.Black),
            ChartShapes.Pen(ChartShapes.Resource(this, "AppCardStrokeBrush", Brushes.Gray), 1), box, 7, 7);
        dc.DrawText(when, new Point(box.Left + 9, box.Top + (boxH - when.Height) / 2));
        dc.DrawText(value, new Point(box.Left + 17 + when.Width, box.Top + (boxH - value.Height) / 2));
    }

    /// <summary>Colonne: gruppi di campioni (circa una colonna ogni 7 pixel), alte quanto la media del gruppo.</summary>
    private void DrawBars(DrawingContext dc, Rect plot, double max, double[] secondValues)
    {
        var count = Math.Clamp((int)(plot.Width / 7), 1, Math.Max(1, Capacity));
        var slot = plot.Width / count;
        var series = secondValues.Length > 0 ? new[] { (Values, Color), (secondValues, SecondaryColor) } : new[] { (Values, Color) };
        var group = slot * 0.8;
        var barW = Math.Max(1, group / series.Length - (series.Length > 1 ? 0.5 : 0));
        for (var k = 0; k < series.Length; k++)
        {
            var (values, c) = series[k];
            var brush = ChartShapes.Solid(c);
            var offset = Capacity - values.Length;
            var sum = new double[count];
            var n = new int[count];
            for (var i = 0; i < values.Length; i++)
            {
                var j = Math.Min(count - 1, (int)((long)Math.Max(0, offset + i) * count / Math.Max(1, Math.Max(Capacity, values.Length))));
                sum[j] += values[i];
                n[j]++;
            }
            for (var j = 0; j < count; j++)
            {
                if (n[j] == 0) continue;
                var bh = Math.Clamp(sum[j] / n[j] / max, 0, 1) * plot.Height;
                if (bh < 0.5) continue;
                dc.DrawRoundedRectangle(brush, null, new Rect(plot.Left + j * slot + slot * 0.1 + k * (group / series.Length), plot.Bottom - bh, barW, bh), 1.5, 1.5);
            }
        }
    }

    private static List<Point> Points(double[] values, double max, Rect plot, double step)
    {
        var x0 = plot.Right - (values.Length - 1) * step;
        return values.Select((v, i) => new Point(x0 + i * step, plot.Bottom - Math.Clamp(v / max, 0, 1) * (plot.Height - 1) - 0.5)).ToList();
    }
}

/// <summary>Anello percentuale: traccia grigia e arco colorato da 0 a 100.</summary>
public sealed class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Percentuale da 0 a 100; un valore negativo lascia solo la traccia.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public Color Color { get; set; } = Colors.SteelBlue;

    public RingGauge() => ThemeManager.Changed += InvalidateVisual;

    /// <summary>Spessore dell'anello (il mockup usa un anello grande e spesso, col valore dentro).</summary>
    public double Thickness { get; set; } = 7;

    protected override void OnRender(DrawingContext dc)
    {
        var thickness = Thickness;
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - thickness / 2 - 3;
        if (r <= 2) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var ink = ChartShapes.Primary(this) is SolidColorBrush p ? p.Color : Colors.White;
        dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x10, ink.R, ink.G, ink.B)), thickness), c, r, r);
        // Anello interno a puntini, come un quadrante.
        if (r > 24)
        {
            var dots = new Pen(ChartShapes.Solid(Color.FromArgb(0x18, ink.R, ink.G, ink.B)), 1) { DashStyle = new DashStyle([1, 4], 0) };
            dots.Freeze();
            dc.DrawEllipse(null, dots, c, r - thickness - 3, r - thickness - 3);
        }

        var fraction = Math.Clamp(Value / 100, 0, 1);
        if (Value < 0 || fraction <= 0.004) return;
        Geometry arc;
        if (fraction >= 0.999)
        {
            arc = new EllipseGeometry(c, r, r);
        }
        else
        {
            var angle = fraction * 2 * Math.PI;
            var end = new Point(c.X + r * Math.Sin(angle), c.Y - r * Math.Cos(angle));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X, c.Y - r), false, false);
                ctx.ArcTo(end, new Size(r, r), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            arc = g;
        }
        arc.Freeze();
        // Arco luminoso: alone largo e tenue, poi l'arco pieno con le estremità arrotondate.
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x26, Color.R, Color.G, Color.B)), thickness + 6), arc);
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Color), thickness), arc);
    }
}
