using IntExt.Core.Charts;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using IntExt.Core;

namespace IntExt.App;

public sealed record ChartSeries(string Name, double[] Values, Color Color, bool Dashed = false, double[]? Min = null, double[]? Max = null)
{
    /// <summary>Serie dallo storico: con più secondi per punto porta anche minimo e picco per la fascia chiara.</summary>
    public static ChartSeries From(string name, IntExt.Core.RangeSeries range, Color color) =>
        range.HasBand ? new(name, range.Values, color, Min: range.Min, Max: range.Max) : new(name, range.Values, color);

    /// <summary>True se c'è la fascia minimo–picco da disegnare.</summary>
    public bool HasBand => !Dashed && Min is { } lo && Max is { } hi && lo.Length == Values.Length && hi.Length == Values.Length;

    /// <summary>
    /// Testo in più per il punto sotto il mouse, scritto dopo il valore (null = niente): ad esempio i dBm da cui viene la
    /// percentuale del segnale Wi-Fi. Vale per le linee; nelle colonne ogni colonna riassume più punti.
    /// </summary>
    public Func<int, string?>? Note { get; init; }
}

public sealed record BarItem(string Label, double Sent, double Received);

/// <summary>Colori dei grafici: seguono la palette scelta (vedi <see cref="ThemeManager"/>).</summary>
public static class ChartPalette
{
    public static Color Sent => ThemeManager.ColorOf(Metric.Upload);
    public static Color Received => ThemeManager.ColorOf(Metric.Download);
    public static Color[] Series => ThemeManager.Series;
}

/// <summary>Forme e pennelli condivisi dai grafici: curve morbide, riempimento sfumato, scale leggibili.</summary>
internal static class ChartShapes
{
    public static Brush Resource(FrameworkElement e, string key, Brush fallback) => (e.TryFindResource(key) as Brush) ?? fallback;

    public static Brush Primary(FrameworkElement e) => Resource(e, "TextFillColorPrimaryBrush", Brushes.Gray);
    public static Brush GridBrush(FrameworkElement e) => Resource(e, "AppGridBrush", Brushes.Gray);
    public static Brush CardBrush(FrameworkElement e) => Resource(e, "AppCardBrush", Brushes.Transparent);

    public static Pen Pen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashed) pen.DashStyle = new DashStyle([3, 3], 0);
        pen.Freeze();
        return pen;
    }

    public static Brush Solid(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Sfumatura verticale dal colore della serie a trasparente, per l'area sotto la linea.</summary>
    public static Brush Fade(Color c, byte alpha = 0x58)
    {
        var b = new LinearGradientBrush(Color.FromArgb(alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B), 90);
        b.Freeze();
        return b;
    }

    /// <summary>Rettangolo di un numero dell'asse scritto dentro il grafico, con un filo d'aria ai lati.</summary>
    public static Rect LabelBox(Point at, FormattedText label) => new(at.X - 3, at.Y + 1, label.Width + 6, Math.Max(1, label.Height - 2));

    /// <summary>
    /// Ritaglio per le linee di un grafico con i numeri dell'asse scritti dentro: tutto il grafico meno i rettangoli dei
    /// numeri. Dietro un numero la linea si interrompe, come una curva di livello sotto la sua quota, invece di passargli
    /// sopra (nella 1.3.0 «512 MB» finiva sotto la linea della memoria della GPU). Il riempimento sotto la linea resta
    /// intero. Null se non ci sono numeri: niente ritaglio.
    /// </summary>
    public static Geometry? Around(Size chart, IReadOnlyList<Rect> labels)
    {
        if (labels.Count == 0) return null;
        var all = new GeometryGroup { FillRule = FillRule.EvenOdd };
        all.Children.Add(new RectangleGeometry(new Rect(-40, -40, chart.Width + 80, chart.Height + 80)));
        foreach (var label in labels) all.Children.Add(new RectangleGeometry(label));
        all.Freeze();
        return all;
    }

    /// <summary>
    /// Linea luminosa (stile "Costellazione"): due passate larghe e trasparenti del suo colore fanno l'alone, poi la
    /// linea netta. Costa poco (niente effetti sfocati) e vale per tutti i grafici dell'app.
    /// </summary>
    public static void GlowLine(DrawingContext dc, Geometry line, Color c, double width, bool dashed = false)
    {
        if (!dashed)
        {
            dc.DrawGeometry(null, Pen(Solid(Color.FromArgb(0x16, c.R, c.G, c.B)), width + 7), line);
            dc.DrawGeometry(null, Pen(Solid(Color.FromArgb(0x30, c.R, c.G, c.B)), width + 3), line);
        }
        dc.DrawGeometry(null, Pen(Solid(c), width, dashed), line);
    }

    /// <summary>Punto del valore di adesso: bianco, con un anello e un alone del colore della serie.</summary>
    public static void NowDot(DrawingContext dc, Point p, Color c)
    {
        dc.DrawEllipse(Solid(Color.FromArgb(0x22, c.R, c.G, c.B)), null, p, 11, 11);
        dc.DrawEllipse(Solid(Color.FromArgb(0x48, c.R, c.G, c.B)), null, p, 7.5, 7.5);
        dc.DrawEllipse(Brushes.White, null, p, 4.2, 4.2);
    }

    /// <summary>Griglia a puntini, appena visibile (le linee della griglia del mockup).</summary>
    public static Pen DottedGrid(FrameworkElement e)
    {
        var brush = GridBrush(e);
        var pen = new Pen(brush, 1) { DashStyle = new DashStyle([1.5, 5], 0), DashCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    /// <summary>Fascia chiusa fra una linea alta e una bassa (stessi x): sopra da sinistra a destra, sotto al ritorno.</summary>
    public static Geometry Band(IReadOnlyList<Point> top, IReadOnlyList<Point> bottom)
    {
        var g = new StreamGeometry();
        if (top.Count >= 2 && bottom.Count == top.Count)
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(top[0], true, true);
                for (var i = 1; i < top.Count; i++) ctx.LineTo(top[i], false, false);
                for (var i = bottom.Count - 1; i >= 0; i--) ctx.LineTo(bottom[i], false, false);
            }
        g.Freeze();
        return g;
    }

    /// <summary>Linea morbida che passa per tutti i punti senza mai superarli (niente gobbe sotto lo zero).</summary>
    public static Geometry Line(IReadOnlyList<Point> p, double? baseline = null)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            if (baseline is { } y0)
            {
                ctx.BeginFigure(new Point(p[0].X, y0), true, true);
                ctx.LineTo(p[0], false, false);
            }
            else
            {
                ctx.BeginFigure(p[0], false, false);
            }
            for (var i = 0; i < p.Count - 1; i++)
            {
                var a = p[Math.Max(i - 1, 0)];
                var b = p[i];
                var c = p[i + 1];
                var d = p[Math.Min(i + 2, p.Count - 1)];
                var lo = Math.Min(b.Y, c.Y);
                var hi = Math.Max(b.Y, c.Y);
                var c1 = new Point(b.X + (c.X - a.X) / 6, Math.Clamp(b.Y + (c.Y - a.Y) / 6, lo, hi));
                var c2 = new Point(c.X - (d.X - b.X) / 6, Math.Clamp(c.Y - (d.Y - b.Y) / 6, lo, hi));
                ctx.BezierTo(c1, c2, c, baseline is null, true);
            }
            if (baseline is { } y1) ctx.LineTo(new Point(p[^1].X, y1), false, false);
        }
        g.Freeze();
        return g;
    }

    /// <summary>
    /// Arrotonda un massimo a 1, 1,5, 2, 2,5, 3, 4, 5, 6, 8 o 10 × 10^n (per °C, RPM, millisecondi, percentuali). Fino
    /// alla 1.3.0 i gradini erano solo 1, 2, 2,5, 5 e 10: una temperatura di 51 °C finiva su una scala di 100 °C, con la
    /// linea a metà altezza e mezzo grafico vuoto sopra. Ora la scala sarebbe 60 °C.
    /// </summary>
    public static double NiceDecimal(double v)
    {
        if (v <= 1) return 1;
        var exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (v <= m * exp) return m * exp;
        return 10 * exp;
    }

    /// <summary>Arrotonda un massimo in byte a 1, 2, 5, 10, 20, 50… della sua unità (B, KB, MB…).</summary>
    public static double NiceBytes(double v)
    {
        if (v <= 1) return 1;
        var unit = Math.Pow(1024, Math.Floor(Math.Log(v, 1024)));
        foreach (var m in new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500 })
            if (v <= m * unit) return m * unit;
        return 1024 * unit;
    }
}

internal static class ChartText
{
    public static FormattedText Make(Visual v, string text, double size, Brush brush, bool bold = false) =>
        new(text, L.Culture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal,
                bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(v).PixelsPerDip);

    /// <summary>Colore del testo coerente con il tema della finestra.</summary>
    public static Brush Foreground(FrameworkElement e) =>
        (e.TryFindResource("TextFillColorSecondaryBrush") as Brush) ?? Brushes.Gray;
}

/// <summary>
/// Grafico a linee con più serie, assi, griglia e legenda. Valori in byte/s. Passando il mouse mostra l'istante e il
/// valore di ogni serie (solo in questo grafico, o in tutti insieme se è attivo <see cref="ChartHover.Sync"/>).
/// </summary>
public sealed class LineChart : FrameworkElement
{
    public LineChart()
    {
        ChartHover.Attach(this);
        ChartLooks.Track(this);
        ChartMenu.Attach(this, MenuSpec);
    }

    /// <summary>Voci del menu del tasto destro (null senza <see cref="LookKey"/>); usato anche dalla scheda che ospita il grafico.</summary>
    public ChartMenuSpec? MenuSpec() => LookKey is null ? null : new ChartMenuSpec
    {
        Key = LookKey,
        Series = Series.Select(s => (s.Name, ColorOf(s))).ToList(),
        ColorScope = ColorScope,
        ColorSource = ColorSource,
        Hide = AllowHide,
        PageStyle = ChartStyle ?? (Series.Count <= 2 ? HistoryChartStyle.Area : HistoryChartStyle.Line),
        PageHasStyleButtons = ChartStyle is not null,
        Legend = true,
        Axis = true,
        AxisManual = !ByteScale,
        CurrentAxis = () => (_axisMin, _axisMax),
    };

    /// <summary>Asse verticale disegnato adesso (da zero, stretto sui dati o manuale: vedi <see cref="ChartAxis"/>).</summary>
    private double _axisMin, _axisMax = 1;

    /// <summary>Posizione di un valore sull'asse, da 0 (in basso) a 1 (in alto).</summary>
    private double Frac(double v) => Math.Clamp((v - _axisMin) / Math.Max(1e-9, _axisMax - _axisMin), 0, 1);

    /// <summary>Chiave per la personalizzazione col tasto destro (vedi <see cref="ChartLooks"/>); null = nessun menu.</summary>
    public string? LookKey { get; set; }

    /// <summary>Gruppo dei colori scelti a mano (null = <see cref="LookKey"/>).</summary>
    public string? ColorScope { get; set; }

    /// <summary>Colori gestiti dalla pagina (es. Sensori): se c'è, il grafico usa i colori delle serie così come arrivano.</summary>
    public Func<string, (Color Current, bool Custom, Action<Color?> Set, string ResetLabel)?>? ColorSource { get; set; }

    /// <summary>False se la pagina sceglie già lei le serie da mostrare (es. Sensori).</summary>
    public bool AllowHide { get; set; } = true;

    /// <summary>
    /// Versione essenziale (schede di Sistema · Risorse, come nel mockup): niente etichette sugli assi, solo la scala
    /// scritta piano in alto a sinistra; il dettaglio resta passando il mouse.
    /// </summary>
    public bool Compact { get; set; }

    /// <summary>
    /// Con <see cref="Compact"/>: assi accennati per i riquadri piccoli (La mia pagina). Valori sull'asse verticale e tempo
    /// su quello orizzontale scritti piccoli e in trasparenza, griglia leggera anche in verticale, al posto della sola scala.
    /// </summary>
    public bool FaintAxes { get; set; }

    /// <summary>False per non disegnare la legenda (riquadri con una sola linea, già col nome nel titolo).</summary>
    public bool ShowLegend { get; set; } = true;

    /// <summary>Etichetta del bordo destro dell'asse del tempo (con <see cref="FaintAxes"/>).</summary>
    public string NowLabel { get; set; } = L.T("charts.now");

    /// <summary>Colore effettivo di una serie: quello scelto col tasto destro, altrimenti quello della pagina.</summary>
    private Color ColorOf(ChartSeries s) =>
        LookKey is null || ColorSource is not null ? s.Color : ChartLooks.ColorOf(ColorScope ?? LookKey, s.Name, s.Color);

    /// <summary>Serie disegnate (senza quelle nascoste, con i colori scelti); calcolate a ogni disegno.</summary>
    private List<ChartSeries> _shown = new();

    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(IReadOnlyList<ChartSeries>), typeof(LineChart),
        new FrameworkPropertyMetadata(Array.Empty<ChartSeries>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<ChartSeries> Series { get => (IReadOnlyList<ChartSeries>)GetValue(SeriesProperty); set => SetValue(SeriesProperty, value); }

    /// <summary>Numero di punti dell'asse orizzontale (es. 150 campioni da 2 s = 5 minuti).</summary>
    public int Capacity { get; set; } = 150;

    public string TimeSpanLabel { get; set; } = L.T("common.ago", "5 min");

    /// <summary>
    /// Serie allineate a sinistra invece che sull'istante attuale: ogni serie parte dal suo primo campione (secondo 1),
    /// per sovrapporre misure fatte in momenti diversi (es. il confronto dei test di throughput). Niente «adesso» a destra.
    /// </summary>
    public bool AlignStart { get; set; }

    /// <summary>Etichetta del bordo destro dell'asse del tempo (assi classici); con <see cref="AlignStart"/> di solito la durata.</summary>
    public string EndLabel { get; set; } = L.T("charts.now");

    /// <summary>Durata dell'asse in secondi, per scrivere "12 s fa" nel dettaglio; 0 = non indicata.</summary>
    public int RangeSeconds { get; set; }

    /// <summary>Secondi riassunti da ogni punto (dallo storico, <see cref="IntExt.Core.RangeSeries.StepSeconds"/>); oltre 1 i punti sono medie.</summary>
    public int StepSeconds { get; set; } = 1;

    public Func<double, string> Format { get; set; } = v => ByteFormat.Format((long)v) + "/s";

    /// <summary>False per valori che non sono byte (°C, RPM, %): la scala si arrotonda a 1, 2, 5 × 10^n.</summary>
    public bool ByteScale { get; set; } = true;

    /// <summary>Massimo fisso della scala (es. 100 per le percentuali); 0 = si adatta ai valori.</summary>
    public double Maximum { get; set; }

    /// <summary>Testo mostrato quando non c'è nulla da disegnare.</summary>
    public string EmptyText { get; set; } = L.T("charts.no-traffic-in-this-period");

    /// <summary>
    /// Linee, aree o colonne (come in Storico). Null = comportamento classico: linee, con l'area sfumata solo
    /// quando le serie sono al massimo due.
    /// </summary>
    public HistoryChartStyle? ChartStyle { get; set; }

    /// <summary>Clic su una voce della legenda (nome della serie). Se qualcuno ascolta, la legenda diventa cliccabile.</summary>
    public event Action<string>? LegendClicked;

    /// <summary>Tasto destro su una voce della legenda (nome della serie), ad esempio per cambiarne il colore.</summary>
    public event Action<string>? LegendRightClicked;

    private readonly List<(Rect Area, string Name)> _legend = new();

    /// <summary>Dove stanno i numeri dell'asse scritti dentro il grafico: le linee ci si interrompono dietro.</summary>
    private readonly List<Rect> _axisLabels = new();
    private Rect _plot;

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var onLegend = _legend.Any(l => l.Area.Contains(p));
        Cursor = (LegendClicked is not null || LegendRightClicked is not null || CanToggleFromLegend) && onLegend ? System.Windows.Input.Cursors.Hand : null;
        var inside = _plot.Width > 0 && !onLegend && p.X >= _plot.Left - 4 && p.X <= _plot.Right + 4 && p.Y >= _plot.Top - 4 && p.Y <= _plot.Bottom + 4;
        ChartHover.Set(this, inside ? Math.Clamp((p.X - _plot.Left) / _plot.Width, 0, 1) : null);
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ChartHover.Set(this, null);
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var p = e.GetPosition(this);
        foreach (var (area, name) in _legend)
            if (area.Contains(p))
            {
                if (LegendClicked is not null) LegendClicked(name);
                else if (CanToggleFromLegend)
                {
                    var names = Series.Select(x => x.Name).ToList();
                    ChartLooks.Change(LookKey!, l => l.SetHidden(name, !l.IsHidden(name), names));
                }
                return;
            }
    }

    /// <summary>Senza altri usi della legenda, un clic su una voce mostra o nasconde quella serie.</summary>
    private bool CanToggleFromLegend => LookKey is not null && AllowHide && Series.Count > 1;

    protected override void OnMouseRightButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (LegendRightClicked is null) return;
        var p = e.GetPosition(this);
        foreach (var (area, name) in _legend)
            if (area.Contains(p)) { LegendRightClicked(name); e.Handled = true; return; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        _legend.Clear();
        _axisLabels.Clear();
        var faint = Compact && FaintAxes;
        if (w < 80 || h < (faint ? 36 : 60)) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // riceve il mouse su tutta l'area
        var fg = ChartText.Foreground(this);
        var look = ChartLooks.Of(LookKey);
        var gridPen = ChartShapes.DottedGrid(this);
        var style = ChartLooks.Style(LookKey) ?? ChartStyle;
        var all = Series.Select(s => s with { Color = ColorOf(s) }).ToList();
        _shown = all.Where(s => !AllowHide || !look.IsHidden(s.Name)).ToList();

        // Legenda in alto (le serie nascoste restano, più chiare).
        double lx = 0;
        var noLegend = look.HideLegend || !ShowLegend;
        var legendH = noLegend ? 0.0 : 22;
        if (!noLegend)
            foreach (var s in all)
            {
                var hidden = AllowHide && look.IsHidden(s.Name);
                var t = ChartText.Make(this, s.Name, 12, fg);
                if (lx + t.Width + 24 > w) break;
                _legend.Add((new Rect(lx, 0, t.Width + 20, legendH), s.Name));
                dc.PushOpacity(hidden ? 0.4 : 1);
                dc.DrawRoundedRectangle(ChartShapes.Solid(s.Color), null, new Rect(lx, 9, 12, 4), 2, 2);
                dc.DrawText(t, new Point(lx + 16, 3));
                dc.Pop();
                lx += t.Width + 32;
            }

        var banded = _shown.SelectMany(s => style != HistoryChartStyle.Bars && s.HasBand ? s.Max!.Concat(look.Axis is null ? [] : s.Min!) : s.Values);
        (_axisMin, _axisMax) = ChartAxis.Range(look, banded, ByteScale ? ChartShapes.NiceBytes : ChartShapes.NiceDecimal, Maximum > 0 ? Maximum : null);
        var max = _axisMax;
        // Righe dell'asse: solo quelle che l'etichetta sa dire per intero, e non più di quante ne stanno nell'altezza.
        // Senza nemmeno un campione niente numeri sull'asse: la scala sarebbe inventata («1 °C» e «0 °C» accanto a
        // «Nessuna temperatura del processore»). Resta la riga di base.
        var measured = _shown.Any(s => s.Values.Length > 0);
        var ticks = Compact || !measured ? [] : AxisTicks.Pick(_axisMin, max, Format, AxisTicks.Most(Math.Max(10, h - legendH - 22), AxisLabelHeight));
        var tickLabels = ticks.Select(t => ChartText.Make(this, t.Label, 11, fg)).ToList();
        var yLabelW = Compact ? 0 : Math.Max(tickLabels.Select(l => l.Width).DefaultIfEmpty(0).Max(), 40) + 6;
        // Nei grafici piccoli senza assi la scala è una scritta sola («scala 100 °C»). Sta fuori dal grafico: sulla riga
        // della legenda se c'è posto, altrimenti in uno spazio suo sopra il grafico. Fino alla 1.3.0 era scritta dentro, in
        // alto a sinistra, e le linee le passavano sopra.
        var scale = Compact && !faint
            ? ChartText.Make(this, _axisMin > 0 ? L.T("charts.scale", Format(_axisMin), Format(max)) : L.T("charts.scale-2", Format(max)), 10.5, fg)
            : null;
        var scaleOnLegend = scale is not null && !noLegend && lx + scale.Width + 4 <= w;
        var scaleRoom = scale is null || scaleOnLegend ? 0 : ScaleRoom;
        var plot = faint
            ? new Rect(0, legendH + 4, Math.Max(10, w - 8), Math.Max(10, h - legendH - 4 - FaintAxisHeight))
            : Compact
            ? new Rect(0, legendH + 6 + scaleRoom, Math.Max(10, w - 10), Math.Max(10, h - legendH - 12 - scaleRoom))
            : new Rect(yLabelW, legendH + 4, Math.Max(10, w - yLabelW - 4), Math.Max(10, h - legendH - 22));
        _plot = plot;

        if (faint) DrawFaintAxes(dc, plot, max, fg, look.HideGrid);
        else
        {
            if (Compact)
                for (var i = 0; i <= 4; i++)
                {
                    var y = plot.Bottom - plot.Height * i / 4;
                    if (!look.HideGrid || i == 0) dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                }
            for (var i = 0; i < ticks.Count; i++)
            {
                var y = plot.Bottom - plot.Height * ticks[i].Fraction;
                if (!look.HideGrid || i == 0) dc.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                dc.DrawText(tickLabels[i], new Point(plot.Left - tickLabels[i].Width - 6, y - tickLabels[i].Height / 2));
            }
            if (!Compact && ticks.Count == 0) dc.DrawLine(gridPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
            if (scale is not null)
            {
                dc.PushOpacity(0.6);
                dc.DrawText(scale, scaleOnLegend ? new Point(w - scale.Width - 2, 4) : new Point(plot.Left + 2, plot.Top - scale.Height - 1));
                dc.Pop();
            }
            else
            {
                var left = ChartText.Make(this, TimeSpanLabel, 11, fg);
                dc.DrawText(left, new Point(plot.Left, plot.Bottom + 4));
                var right = ChartText.Make(this, EndLabel, 11, fg);
                dc.DrawText(right, new Point(plot.Right - right.Width, plot.Bottom + 4));
            }
        }

        var step = plot.Width / Math.Max(1, Capacity - 1);
        var hover = ChartHover.For(this);
        if (style == HistoryChartStyle.Bars)
        {
            DrawBars(dc, plot, max, hover);
        }
        else
        {
            // Aree: ogni serie ha la sua sfumatura, più leggera quando le serie sono tante, per non coprirsi a vicenda.
            var fill = style switch
            {
                HistoryChartStyle.Area => true,
                HistoryChartStyle.Line => false,
                _ => _shown.Count <= 2,
            };
            var alpha = (byte)(style == HistoryChartStyle.Area ? (_shown.Count <= 2 ? 0x60 : 0x38) : 0x40);
            var width = ChartLook.LineWidth();
            var around = ChartShapes.Around(new Size(w, h), _axisLabels);
            foreach (var s in _shown)
            {
                if (s.Values.Length < 2) continue;
                var x0 = StartX(plot, step, s.Values.Length);
                var pts = s.Values.Select((v, i) => new Point(x0 + i * step, plot.Bottom - Frac(v) * plot.Height)).ToList();
                if (s.HasBand && _shown.Count <= 4)
                {
                    // Fascia minimo–picco: la linea è la media del gruppo, la fascia tiene visibili i picchi brevi.
                    List<Point> Pts(double[] values) => values.Select((v, i) => new Point(x0 + i * step, plot.Bottom - Frac(v) * plot.Height)).ToList();
                    dc.DrawGeometry(ChartShapes.Fade(s.Color, 0x2C), null, ChartShapes.Band(Pts(s.Max!), Pts(s.Min!)));
                }
                if (fill && !s.Dashed)
                    dc.DrawGeometry(ChartShapes.Fade(s.Color, alpha), null, ChartShapes.Line(pts, plot.Bottom));
                if (around is not null) dc.PushClip(around);
                ChartShapes.GlowLine(dc, ChartShapes.Line(pts), s.Color, width, s.Dashed);
                if (around is not null) dc.Pop();
            }
        }

        foreach (var s in _shown.Where(s => !s.Dashed))
            ChartGuides.Draw(this, dc, plot, look, s.Color, s.Values, v => plot.Bottom - Frac(v) * plot.Height, Format,
                label: _shown.Count <= 2);

        if (hover is null && style != HistoryChartStyle.Bars && !AlignStart)
            foreach (var s in _shown.Where(s => !s.Dashed && s.Values.Length >= 2 && double.IsFinite(s.Values[^1])).Take(4))
                ChartShapes.NowDot(dc, new Point(plot.Right, plot.Bottom - Frac(s.Values[^1]) * plot.Height), s.Color);

        if (!_shown.Any(s => s.Values.Any(v => v > 0)))
        {
            var empty = ChartText.Make(this, EmptyText, 13, fg);
            dc.DrawText(empty, new Point(plot.Left + (plot.Width - empty.Width) / 2, plot.Top + (plot.Height - empty.Height) / 2));
        }

        if (hover is { } f)
        {
            if (style == HistoryChartStyle.Bars) DrawBarsHover(dc, plot, f);
            else DrawHover(dc, plot, step, max, f);
        }
    }

    /// <summary>Ascissa del primo campione di una serie: a destra (finisce adesso) o, con <see cref="AlignStart"/>, a sinistra.</summary>
    private double StartX(Rect plot, double step, int length) => AlignStart ? plot.Left : plot.Right - (length - 1) * step;

    /// <summary>Spazio sotto il grafico per le etichette del tempo con <see cref="FaintAxes"/>.</summary>
    private const double FaintAxisHeight = 13;

    /// <summary>Spazio sopra un grafico piccolo per la scritta della scala, quando non sta sulla riga della legenda.</summary>
    private const double ScaleRoom = 10;

    /// <summary>Posto che un'etichetta dell'asse (corpo 11) chiede in altezza per non toccare quella accanto.</summary>
    internal const double AxisLabelHeight = 16;

    /// <summary>
    /// Assi accennati (stile "Costellazione"): griglia a puntini orizzontale (una riga per numero) e verticale (quarti di
    /// tempo), valori piccoli in trasparenza appoggiati sulle righe a sinistra, tempo sotto. Righe e numeri si diradano
    /// nei riquadri bassi, le etichette del tempo in quelli stretti.
    /// </summary>
    private void DrawFaintAxes(DrawingContext dc, Rect plot, double max, Brush fg, bool hideGrid)
    {
        var grid = ChartShapes.DottedGrid(this);
        dc.DrawLine(grid, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
        dc.PushOpacity(0.55);
        // Le righe sono quelle dei numeri, come nei grafici delle risorse: quante ne stanno nell'altezza, e solo le
        // divisioni che l'etichetta sa dire per intero (con un massimo di 1 °C usciva due volte «1 °C»). Fino alla 1.3.0
        // i numeri erano al più due, metà e cima, anche nei riquadri alti, che restavano con righe senza numero.
        // Ogni numero sta appeso sotto la sua riga: con quello in cima sotto e gli altri sopra, i primi due finivano
        // attaccati («100 MB/s» e «75 MB/s» come due righe di testo) e gli altri larghi.
        // Senza nemmeno un campione la scala è inventata (un «1 °C» da solo sopra «Nessun sensore della scheda video»):
        // niente numeri, restano i tempi.
        IEnumerable<AxisTicks.Tick> ticks = _shown.Any(s => s.Values.Length > 0)
            ? AxisTicks.Pick(_axisMin, max, Format, MetricChart.FaintLines(plot.Height)).Skip(1)
            : [];
        foreach (var tick in ticks)
        {
            var y = Math.Round(plot.Bottom - plot.Height * tick.Fraction) + 0.5;
            if (!hideGrid) dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var label = ChartText.Make(this, tick.Label, 9.5, fg);
            var at = new Point(plot.Left + 2, y + 1);
            dc.DrawText(label, at);
            _axisLabels.Add(ChartShapes.LabelBox(at, label));
        }
        dc.Pop();

        // Tempo: quarti dell'intervallo, solo estremi e metà quando lo spazio è poco.
        var span = RangeSeconds > 0 ? RangeSeconds : 0;
        var parts = plot.Width >= 360 ? 4 : plot.Width >= 180 ? 2 : 1;
        dc.PushOpacity(0.5);
        for (var i = 0; i <= parts; i++)
        {
            var x = Math.Round(plot.Left + plot.Width * i / parts) + 0.5;
            if (!hideGrid && i > 0 && i < parts) dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
            var text = i == parts ? NowLabel
                : i == 0 ? (span > 0 ? MetricChart.Ago(span) : TimeSpanLabel)
                : span > 0 ? MetricChart.Ago(span * (1 - (double)i / parts)) : null;
            if (text is null) continue;
            var label = ChartText.Make(this, text, 9.5, fg);
            // L'ultima scritta («adesso») si ferma prima del punto bianco dell'ultimo valore, che a zero le finiva sopra.
            var lx = i == 0 ? plot.Left : i == parts ? plot.Right - label.Width - NowDotRoom : x - label.Width / 2;
            dc.DrawText(label, new Point(lx, plot.Bottom + 1));
        }
        dc.Pop();
    }

    /// <summary>Spazio lasciato al punto bianco dell'ultimo valore accanto alla scritta «adesso».</summary>
    internal const double NowDotRoom = 7;

    /// <summary>
    /// Colonne: i campioni sono raccolti in gruppi (uno ogni pochi secondi o minuti, secondo la larghezza) e per
    /// ogni gruppo c'è una colonna per serie, affiancate, alta quanto la media del gruppo.
    /// </summary>
    private void DrawBars(DrawingContext dc, Rect plot, double max, double? hover)
    {
        var count = BarCount(plot);
        var slot = plot.Width / count;
        if (hover is { } f)
        {
            var c = ChartShapes.Resource(this, "AppSelectedBrush", Brushes.Transparent);
            var j = Math.Min(count - 1, (int)(f * count));
            dc.DrawRoundedRectangle(c, null, new Rect(plot.Left + j * slot, plot.Top, slot, plot.Height), 3, 3);
        }
        var shown = _shown.Where(s => s.Values.Length > 0).ToList();
        if (shown.Count == 0) return;
        var group = slot * 0.8;
        var barW = Math.Max(1, group / shown.Count - (shown.Count > 1 && group / shown.Count > 4 ? 1 : 0));
        for (var k = 0; k < shown.Count; k++)
        {
            var brush = ChartShapes.Solid(shown[k].Color);
            var averages = Buckets(shown[k].Values, count);
            for (var j = 0; j < count; j++)
            {
                if (averages[j] is not { } v || v <= 0) continue;
                var bh = Frac(v) * plot.Height;
                var x = plot.Left + j * slot + slot * 0.1 + k * (group / shown.Count);
                dc.DrawRoundedRectangle(brush, null, new Rect(x, plot.Bottom - bh, barW, bh), Math.Min(2, barW / 2), Math.Min(2, barW / 2));
            }
        }
    }

    private void DrawBarsHover(DrawingContext dc, Rect plot, double f)
    {
        var count = BarCount(plot);
        var slot = plot.Width / count;
        var j = Math.Min(count - 1, (int)(f * count));
        var found = new List<(Color Color, string Text, double Value)>();
        foreach (var s in _shown)
            if (s.Values.Length > 0 && Buckets(s.Values, count)[j] is { } v)
                found.Add((s.Color, $"{s.Name}  {Format(v)}", v));
        const int most = 8;
        var lines = (found.Count > most ? found.OrderByDescending(l => l.Value).Take(most) : found)
            .Select(l => ((Color?)l.Color, l.Text)).ToList();
        if (found.Count > most) lines.Add((null, L.T("charts.and-more", found.Count - most)));
        if (lines.Count == 0) lines.Add((null, L.T("charts.no-data")));
        // Ogni colonna è una media: l'intestazione dice di quanto tempo.
        var header = "";
        if (AlignStart)
        {
            var capacity = Math.Max(1, Math.Max(Capacity, _shown.Select(s => s.Values.Length).DefaultIfEmpty(0).Max()));
            var from = (int)Math.Ceiling((double)j * capacity / count) + 1;
            var to = Math.Max(from, (int)Math.Ceiling((double)(j + 1) * capacity / count));
            header = from == to ? L.T("charts.second", from) : L.T("charts.average-seconds", from, to);
        }
        else if (RangeSeconds > 0)
        {
            var from = (1 - (double)j / count) * RangeSeconds;
            var to = (1 - (double)(j + 1) / count) * RangeSeconds;
            header = L.T("charts.average-from-to", MetricChart.Ago(from), MetricChart.Ago(to));
        }
        ChartHover.DrawBox(this, dc, plot.Left + (j + 0.5) * slot, plot, header, lines);
    }

    /// <summary>Quanti gruppi di colonne: abbastanza larghi per tutte le serie, al massimo uno per campione.</summary>
    private int BarCount(Rect plot)
    {
        var series = Math.Max(1, _shown.Count(s => s.Values.Length > 0));
        var count = (int)(plot.Width / (series * 5 + 6));
        return Math.Clamp(count, 1, Math.Clamp(Math.Max(1, Capacity), 1, 60));
    }

    /// <summary>Media dei valori di ogni gruppo; i valori sono allineati a destra sull'asse di <see cref="Capacity"/> punti.</summary>
    private double?[] Buckets(double[] values, int count)
    {
        var capacity = Math.Max(Capacity, values.Length);
        if (AlignStart) capacity = Math.Max(capacity, _shown.Select(s => s.Values.Length).DefaultIfEmpty(0).Max());
        var offset = AlignStart ? 0 : capacity - values.Length;
        var sum = new double[count];
        var n = new int[count];
        for (var i = 0; i < values.Length; i++)
        {
            var j = Math.Min(count - 1, (int)((long)(offset + i) * count / capacity));
            sum[j] += values[i];
            n[j]++;
        }
        var result = new double?[count];
        for (var j = 0; j < count; j++) result[j] = n[j] > 0 ? sum[j] / n[j] : null;
        return result;
    }

    /// <summary>Linea verticale sull'istante sotto il mouse, un punto su ogni serie e il riquadro con i valori.</summary>
    private void DrawHover(DrawingContext dc, Rect plot, double step, double max, double f)
    {
        var x = plot.Left + f * plot.Width;
        var fg = ChartText.Foreground(this);
        dc.DrawLine(ChartShapes.Pen(fg, 1), new Point(x, plot.Top), new Point(x, plot.Bottom));
        var ring = ChartShapes.Pen(ChartShapes.CardBrush(this), 2);
        var found = new List<(Color Color, string Text, double Value)>();
        foreach (var s in _shown)
        {
            if (s.Values.Length == 0) continue;
            var x0 = StartX(plot, step, s.Values.Length);
            var i = (int)Math.Round((x - x0) / step);
            if (i < 0 || i >= s.Values.Length) continue;
            var v = s.Values[i];
            dc.DrawEllipse(ChartShapes.Solid(s.Color), ring,
                new Point(x0 + i * step, plot.Bottom - Frac(v) * plot.Height), 4, 4);
            var note = s.Note?.Invoke(i);
            found.Add((s.Color, (s.HasBand ? L.T("charts.peak", s.Name, Format(v), Format(s.Max![i])) : $"{s.Name}  {Format(v)}") + (note is null ? "" : "  " + note), v));
        }
        // Con molte serie (es. dieci programmi) si mostrano le più alte, per non coprire tutto il grafico.
        const int most = 8;
        var lines = (found.Count > most ? found.OrderByDescending(l => l.Value).Take(most) : found)
            .Select(l => ((Color?)l.Color, l.Text)).ToList();
        if (found.Count > most) lines.Add((null, L.T("charts.and-more", found.Count - most)));
        if (lines.Count == 0) lines.Add((null, L.T("charts.no-data")));
        var header = AlignStart ? L.T("charts.second", (int)Math.Round(f * Math.Max(1, Capacity - 1)) + 1)
            : RangeSeconds > 0 ? MetricChart.Ago((1 - f) * RangeSeconds) : "";
        if (StepSeconds > 1 && header.Length > 0) header = L.T("charts.average", IntExt.Core.SampleSteps.Label(StepSeconds), header);
        ChartHover.DrawBox(this, dc, x, plot, header, lines);
    }
}

/// <summary>Barre orizzontali inviati/ricevuti per programma.</summary>
public sealed class BarChart : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(
        nameof(Items), typeof(IReadOnlyList<BarItem>), typeof(BarChart),
        new FrameworkPropertyMetadata(Array.Empty<BarItem>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<BarItem> Items { get => (IReadOnlyList<BarItem>)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }

    /// <summary>Clic su una riga (etichetta dell'elemento). Se qualcuno ascolta, le righe diventano cliccabili.</summary>
    public event Action<string>? ItemClicked;

    private readonly List<(Rect Area, string Label)> _rows = new();
    private int _hover = -1;

    /// <summary>Chiave per la personalizzazione col tasto destro (colori, inviati/ricevuti, legenda, valori).</summary>
    public string? LookKey { get; set; }

    private static string SentName => L.T("charts.sent");

    private static string ReceivedName => L.T("charts.received");

    private Color SentColor => ChartLooks.ColorOf(LookKey, SentName, ChartPalette.Sent);
    private Color ReceivedColor => ChartLooks.ColorOf(LookKey, ReceivedName, ChartPalette.Received);

    public BarChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = [(SentName, SentColor), (ReceivedName, ReceivedColor)],
            Styles = false, AveragePeak = false, Grid = false, Legend = true, Values = true,
        });
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        var row = _rows.FindIndex(r => r.Area.Contains(p));
        Cursor = ItemClicked is not null && row >= 0 ? System.Windows.Input.Cursors.Hand : null;
        if (row == _hover) return;
        _hover = row;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover < 0) return;
        _hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var p = e.GetPosition(this);
        foreach (var (area, label) in _rows)
            if (area.Contains(p)) { ItemClicked?.Invoke(label); return; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        _rows.Clear();
        if (w < 120 || h < 40) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // riceve il mouse su tutta l'area
        var fg = ChartText.Foreground(this);
        var look = ChartLooks.Of(LookKey);
        var sentColor = SentColor;
        var receivedColor = ReceivedColor;
        var showSent = !look.IsHidden(SentName);
        var showReceived = !look.IsHidden(ReceivedName);
        double Sent(BarItem i) => showSent ? i.Sent : 0;
        double Received(BarItem i) => showReceived ? i.Received : 0;

        // Legenda
        if (!look.HideLegend)
        {
            double lx = 0;
            foreach (var (name, color, shown) in new[] { (SentName, sentColor, showSent), (ReceivedName, receivedColor, showReceived) })
            {
                if (!shown) continue;
                dc.DrawRoundedRectangle(ChartShapes.Solid(color), null, new Rect(lx, 5, 12, 12), 3, 3);
                var t = ChartText.Make(this, name, 12, fg);
                dc.DrawText(t, new Point(lx + 16, 3));
                lx += t.Width + 32;
            }
        }

        if (Items.Count == 0)
        {
            var empty = ChartText.Make(this, L.T("charts.no-traffic-recorded"), 13, fg);
            dc.DrawText(empty, new Point((w - empty.Width) / 2, h / 2 - empty.Height / 2));
            return;
        }

        var top = look.HideLegend ? 2.0 : 28;
        var rowH = Math.Min(30, (h - top) / Items.Count);
        var labelW = Math.Min(w * 0.35, Items.Max(i => ChartText.Make(this, i.Label, 12, fg).Width) + 10);
        var valueW = 70.0;
        var barW = Math.Max(10, w - labelW - valueW);
        var max = Math.Max(1, Items.Max(i => Sent(i) + Received(i)));

        for (var i = 0; i < Items.Count; i++)
        {
            var it = Items[i];
            var y = top + i * rowH;
            _rows.Add((new Rect(0, y, w, rowH), it.Label));
            if (i == _hover)
                dc.DrawRoundedRectangle(ChartShapes.Resource(this, "AppSelectedBrush", Brushes.Transparent), null, new Rect(0, y, w, rowH), 4, 4);
            var label = ChartText.Make(this, it.Label, 12, fg);
            label.MaxTextWidth = labelW - 8;
            label.MaxLineCount = 1;
            label.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(label, new Point(0, y + (rowH - label.Height) / 2));

            var bh = Math.Max(6, rowH * 0.6);
            var by = y + (rowH - bh) / 2;
            var sw = barW * Sent(it) / max;
            var rw = barW * Received(it) / max;
            // Due segmenti affiancati con 2 px di stacco, estremità arrotondate.
            var gap = sw > 0 && rw > 0 ? 2 : 0;
            dc.DrawRoundedRectangle(ChartShapes.Solid(sentColor), null, new Rect(labelW, by, Math.Max(0, sw), bh), 4, 4);
            dc.DrawRoundedRectangle(ChartShapes.Solid(receivedColor), null, new Rect(labelW + sw + gap, by, Math.Max(0, rw - gap), bh), 4, 4);
            if (look.HideValues) continue;
            var value = ChartText.Make(this, ByteFormat.Format((long)(Sent(it) + Received(it))), 11, fg);
            dc.DrawText(value, new Point(labelW + sw + rw + 6, y + (rowH - value.Height) / 2));
        }

        if (_hover >= 0 && _hover < Items.Count)
        {
            // Dettaglio della riga sotto il mouse, sotto la riga (o sopra, se è in fondo).
            var it = Items[_hover];
            var y = top + (_hover + 1) * rowH + 2;
            var area = new Rect(labelW, y, Math.Max(10, w - labelW), Math.Max(10, h - y));
            if (h - y < 70) area = new Rect(labelW, Math.Max(0, top + _hover * rowH - 72), Math.Max(10, w - labelW), 70);
            ChartHover.DrawBox(this, dc, labelW + 20, area, it.Label,
            [
                (sentColor, L.T("charts.sent-2", ByteFormat.Format((long)it.Sent))),
                (receivedColor, L.T("charts.received-2", ByteFormat.Format((long)it.Received))),
                (null, L.T("charts.total", ByteFormat.Format((long)(it.Sent + it.Received)))),
            ]);
        }
    }
}
