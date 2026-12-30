using System.Windows;
using System.Windows.Media;

namespace IntExt.App;

/// <summary>
/// Sfondo della dashboard: colore della palette, due aloni di luce nei colori del tema e una trama di punti
/// che sfuma verso il basso. Dà profondità alle schede, che sono leggermente trasparenti.
/// </summary>
public sealed class Backdrop : FrameworkElement
{
    /// <summary>
    /// Mette lo stesso sfondo (aloni e puntini) dietro a tutte le altre finestre dell'app che usano il fondo della
    /// palette (dettagli, aggiornamenti, dialoghi), così hanno l'aspetto della finestra principale.
    /// </summary>
    public static void AttachToDialogs() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
        new RoutedEventHandler((sender, _) =>
        {
            if (sender is not Window w || w is MainWindow) return;
            if (!ReferenceEquals(w.Background, Application.Current?.TryFindResource("AppPageBrush"))) return;
            Wrap(w);
        }));

    /// <summary>
    /// Avvolge il contenuto della finestra in una griglia con lo sfondo dietro. Chi ha creato la finestra non deve
    /// quindi contare sul fatto che <see cref="System.Windows.Controls.ContentControl.Content"/> resti l'elemento che aveva messo.
    /// </summary>
    public static bool Wrap(Window w)
    {
        if (w.Content is not UIElement content || content is System.Windows.Controls.Grid { Tag: "backdrop" }) return false;
        var margin = w.Padding;
        w.Content = null;
        var layers = new System.Windows.Controls.Grid { Tag = "backdrop" };
        layers.Children.Add(new Backdrop { Margin = new Thickness(-margin.Left, -margin.Top, -margin.Right, -margin.Bottom) });
        layers.Children.Add(content);
        w.Content = layers;
        return true;
    }

    public Backdrop()
    {
        IsHitTestVisible = false;
        // Solo mentre è a schermo: un'iscrizione permanente terrebbe in memoria ogni finestra di dialogo già chiusa.
        Loaded += (_, _) => { ThemeManager.Changed -= InvalidateVisual; ThemeManager.Changed += InvalidateVisual; InvalidateVisual(); };
        Unloaded += (_, _) => ThemeManager.Changed -= InvalidateVisual;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 1 || h < 1) return;
        var theme = ThemeManager.Current;
        var area = new Rect(0, 0, w, h);
        dc.DrawRectangle(ChartShapes.Solid(theme.Page), null, area);

        // Aloni: in alto a sinistra il colore principale, in basso a destra quello del download. Ogni tema dice quanto
        // sono accesi (Nebula: 0,2 = Grafite).
        var k = Math.Clamp(theme.Nebula / 0.2, 0.4, 1.5);
        int A(int alpha) => (int)Math.Clamp(alpha * k, 0, 255);
        dc.DrawRectangle(Glow(ThemeManager.ColorOf(Metric.Cpu), A(theme.Dark ? 0x52 : 0x30), new Point(0.10, -0.05), 0.75, 0.80), null, area);
        dc.DrawRectangle(Glow(ThemeManager.ColorOf(Metric.Download), A(theme.Dark ? 0x38 : 0x24), new Point(1.0, 1.08), 0.65, 0.75), null, area);
        // Terza nebbia, appena accennata, del colore della memoria in alto a destra: lo sfondo "Costellazione".
        dc.DrawRectangle(Glow(ThemeManager.ColorOf(Metric.Memory), A(theme.Dark ? 0x22 : 0x14), new Point(0.92, -0.08), 0.45, 0.55), null, area);

        // Trama di punti, più fitta di luce in alto e via via trasparente.
        var ink = theme.Dark ? Colors.White : Colors.Black;
        var dot = new GeometryDrawing(ChartShapes.Solid(Color.FromArgb((byte)(theme.Dark ? 0x30 : 0x26), ink.R, ink.G, ink.B)), null,
            new EllipseGeometry(new Point(11, 11), 1.3, 1.3));
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 22, 22))));
        tile.Children.Add(dot);
        var dots = new DrawingBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 22, 22), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        dots.Freeze();
        var mask = new LinearGradientBrush(Colors.Black, Color.FromArgb(0x30, 0, 0, 0), 90);
        mask.Freeze();
        dc.PushOpacityMask(mask);
        dc.DrawRectangle(dots, null, area);
        dc.Pop();
    }

    private static RadialGradientBrush Glow(Color c, int alpha, Point center, double rx, double ry)
    {
        var brush = new RadialGradientBrush(Color.FromArgb((byte)alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B))
        {
            Center = center, GradientOrigin = center, RadiusX = rx, RadiusY = ry,
        };
        brush.Freeze();
        return brush;
    }
}

/// <summary>Motivi geometrici disegnati nell'angolo dei riquadri di riepilogo.</summary>
public enum MotifKind { Rings, Hexagons, Zigzag, Grid, Waves, Triangles }

/// <summary>Decorazione geometrica di un riquadro: cerchi concentrici, esagoni, linee spezzate… nel colore indicato.</summary>
public sealed class Motif : FrameworkElement
{
    public MotifKind Kind { get; set; }

    /// <summary>Colore del motivo; null = il colore principale del tema.</summary>
    public Color? Color { get; set; }

    /// <summary>Raggio degli angoli della scheda che contiene il motivo (il disegno viene ritagliato).</summary>
    public double Corner { get; set; } = 13;

    public Motif()
    {
        IsHitTestVisible = false;
        // Iscrizione solo mentre il motivo è a schermo: quelli creati dai modelli delle liste vengono ricreati spesso.
        Loaded += (_, _) => ThemeManager.Changed += InvalidateVisual;
        Unloaded += (_, _) => ThemeManager.Changed -= InvalidateVisual;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 60 || h < 40) return;
        var c = Color ?? ThemeManager.ColorOf(Metric.Cpu);
        Pen P(byte alpha, double thickness = 1.6) => ChartShapes.Pen(ChartShapes.Solid(System.Windows.Media.Color.FromArgb(alpha, c.R, c.G, c.B)), thickness);

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), Corner, Corner));
        var cx = w - 34;
        const double cy = 30;
        switch (Kind)
        {
            case MotifKind.Rings:
                dc.DrawEllipse(null, P(0x8C), new Point(cx, cy), 16, 16);
                dc.DrawEllipse(null, P(0x48), new Point(cx, cy), 30, 30);
                dc.DrawEllipse(null, P(0x24), new Point(cx, cy), 44, 44);
                dc.DrawEllipse(null, P(0x12), new Point(cx, cy), 58, 58);
                break;
            case MotifKind.Hexagons:
                dc.DrawGeometry(null, P(0x80), Polygon(cx, cy, 20, 6, 30));
                dc.DrawGeometry(null, P(0x40), Polygon(cx, cy, 36, 6, 30));
                dc.DrawGeometry(null, P(0x1E), Polygon(cx, cy, 52, 6, 30));
                break;
            case MotifKind.Triangles:
                dc.DrawGeometry(null, P(0x80), Polygon(cx, cy + 4, 20, 3, -90));
                dc.DrawGeometry(null, P(0x40), Polygon(cx, cy + 4, 38, 3, -90));
                dc.DrawGeometry(null, P(0x1E), Polygon(cx, cy + 4, 56, 3, -90));
                break;
            case MotifKind.Zigzag:
                for (var i = 0; i < 3; i++)
                {
                    var y = 44.0 + i * 16;
                    var line = new StreamGeometry();
                    using (var g = line.Open())
                    {
                        g.BeginFigure(new Point(w - 96, y), false, false);
                        g.PolyLineTo([new Point(w - 72, y - 30), new Point(w - 50, y - 12), new Point(w - 22, y - 46), new Point(w + 4, y - 26)], true, true);
                    }
                    line.Freeze();
                    dc.DrawGeometry(null, P((byte)(0x80 >> i), 1.8), line);
                }
                break;
            case MotifKind.Waves:
                for (var i = 0; i < 3; i++)
                {
                    var y = 22.0 + i * 13;
                    var wave = new StreamGeometry();
                    using (var g = wave.Open())
                    {
                        g.BeginFigure(new Point(w - 104, y), false, false);
                        for (var x = w - 104; x < w + 8; x += 26)
                            g.BezierTo(new Point(x + 8, y - 12), new Point(x + 18, y + 12), new Point(x + 26, y), true, true);
                    }
                    wave.Freeze();
                    dc.DrawGeometry(null, P((byte)(0x78 >> i), 1.8), wave);
                }
                break;
            default: // griglia di punti che si dirada
                for (var row = 0; row < 5; row++)
                    for (var col = 0; col < 7; col++)
                    {
                        var alpha = (byte)Math.Max(0, 0x90 - row * 0x1C - (6 - col) * 0x14);
                        if (alpha == 0) continue;
                        dc.DrawEllipse(ChartShapes.Solid(System.Windows.Media.Color.FromArgb(alpha, c.R, c.G, c.B)), null,
                            new Point(w - 14 - (6 - col) * 13, 14 + row * 13), 2, 2);
                    }
                break;
        }
        dc.Pop();
    }

    private static StreamGeometry Polygon(double cx, double cy, double radius, int sides, double startDegrees)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            for (var i = 0; i < sides; i++)
            {
                var a = (startDegrees + i * 360.0 / sides) * Math.PI / 180;
                var p = new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a));
                if (i == 0) ctx.BeginFigure(p, false, true);
                else ctx.LineTo(p, true, true);
            }
        }
        g.Freeze();
        return g;
    }
}

/// <summary>Una fetta dell'anello.</summary>
/// <param name="Fixed">True = colore che porta un significato (es. disco quasi pieno): il colore scelto a mano non lo sostituisce.</param>
public sealed record DonutSlice(string Name, double Value, Color Color, bool Fixed = false);

/// <summary>Anello a fette con un valore e una didascalia al centro.</summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty SlicesProperty = DependencyProperty.Register(
        nameof(Slices), typeof(IReadOnlyList<DonutSlice>), typeof(DonutChart),
        new FrameworkPropertyMetadata(Array.Empty<DonutSlice>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<DonutSlice> Slices { get => (IReadOnlyList<DonutSlice>)GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }

    public string Center { get; set; } = "";
    public string Caption { get; set; } = "";

    /// <summary>Chiave per la personalizzazione col tasto destro (colore delle fette).</summary>
    public string? LookKey { get; set; }

    /// <summary>Nomi delle fette offerte nel menu anche quando ora non ci sono (es. "Usato" di un disco).</summary>
    public IReadOnlyList<(string Name, Color Color)>? MenuSlices { get; set; }

    private Color ColorOf(DonutSlice s) => s.Fixed ? s.Color : ChartLooks.ColorOf(LookKey, s.Name, s.Color);

    public DonutChart()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = MenuSlices?.Select(m => (m.Name, ChartLooks.ColorOf(LookKey, m.Name, m.Color))).ToList()
                     ?? Slices.Select(s => (s.Name, ColorOf(s))).ToList(),
            Hide = false, Styles = false, AveragePeak = false, Grid = false,
        });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 60) return;
        const double thickness = 13;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - thickness / 2 - 2;
        dc.DrawEllipse(null, new Pen(ChartShapes.GridBrush(this), thickness), center, radius, radius);

        var total = Slices.Sum(s => Math.Max(0, s.Value));
        if (total > 0)
        {
            // Un piccolo spazio fra le fette; una fetta minuscola resta comunque visibile.
            var gap = Slices.Count(s => s.Value > 0) > 1 ? 5.0 : 0;
            var start = -90.0;
            foreach (var slice in Slices.Where(s => s.Value > 0))
            {
                var sweep = 360.0 * slice.Value / total;
                var shown = Math.Max(2, sweep - gap);
                var pen = new Pen(ChartShapes.Solid(ColorOf(slice)), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                if (shown >= 359.5)
                    dc.DrawEllipse(null, pen, center, radius, radius);
                else
                    dc.DrawGeometry(null, pen, Arc(center, radius, start + (sweep - shown) / 2, shown));
                start += sweep;
            }
        }

        var primary = ChartShapes.Primary(this);
        var value = ChartText.Make(this, Center, size >= 120 ? 22 : 17, primary, bold: true);
        value.MaxTextWidth = Math.Max(20, radius * 2 - thickness - 8);
        value.TextAlignment = TextAlignment.Center;
        value.MaxLineCount = 1;
        value.Trimming = TextTrimming.CharacterEllipsis;
        var caption = ChartText.Make(this, Caption, 11, ChartText.Foreground(this));
        dc.DrawText(value, new Point(center.X - value.MaxTextWidth / 2, center.Y - value.Height / 2 - (Caption.Length > 0 ? 7 : 0)));
        if (Caption.Length > 0)
            dc.DrawText(caption, new Point(center.X - caption.Width / 2, center.Y + value.Height / 2 - 6));
    }

    private static StreamGeometry Arc(Point c, double r, double startDegrees, double sweepDegrees)
    {
        Point At(double degrees) => new(c.X + r * Math.Cos(degrees * Math.PI / 180), c.Y + r * Math.Sin(degrees * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(startDegrees), false, false);
            ctx.ArcTo(At(startDegrees + sweepDegrees), new Size(r, r), 0, sweepDegrees > 180, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }
}

/// <summary>
/// Striscia di caselle, una per ora (la più recente a destra): più una casella è intensa, più alto è il valore.
/// Passando il mouse su una casella si legge il numero.
/// </summary>
public sealed class HeatStrip : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(HeatStrip),
        new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public double[] Values { get => (double[])GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }

    public Color Color { get; set; } = Color.FromRgb(0xE0, 0x3E, 0x3E);

    /// <summary>Testo del suggerimento: valore e quante ore fa (0 = l'ora in corso).</summary>
    public Func<double, int, string> Describe { get; set; } = (v, hoursAgo) => L.T("infographics.hours-ago", v, hoursAgo);

    /// <summary>Chiave per la personalizzazione col tasto destro (colore).</summary>
    public string? LookKey { get; set; }

    /// <summary>Nome della misura nel menu del colore.</summary>
    public string SeriesName { get; set; } = L.T("infographics.blocked-attempts");

    private Color Effective => ChartLooks.ColorOf(LookKey, SeriesName, Color);

    public HeatStrip()
    {
        ChartLooks.Track(this);
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = [(SeriesName, Effective)],
            Hide = false, Styles = false, AveragePeak = false, Grid = false,
        });
        Height = 22;
        ToolTip = "";
        ToolTipOpening += (_, e) => { if (ToolTip is not string { Length: > 0 }) e.Handled = true; };
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var n = Values.Length;
        if (n == 0 || ActualWidth <= 0) return;
        var i = Math.Clamp((int)(e.GetPosition(this).X / (ActualWidth / n)), 0, n - 1);
        ToolTip = Describe(Values[i], n - 1 - i);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var n = Values.Length;
        if (n == 0 || ActualWidth < 40) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // riceve il mouse anche fra le caselle
        var max = Math.Max(1, Values.Max());
        var slot = ActualWidth / n;
        var empty = ChartShapes.GridBrush(this);
        var color = Effective;
        for (var i = 0; i < n; i++)
        {
            var v = Values[i];
            var brush = v <= 0
                ? empty
                : ChartShapes.Solid(Color.FromArgb((byte)(0x44 + 0xBB * Math.Min(1, v / max)), color.R, color.G, color.B));
            dc.DrawRoundedRectangle(brush, null, new Rect(i * slot + 2, 0, Math.Max(2, slot - 4), ActualHeight), 5, 5);
        }
    }
}

/// <summary>Tessera colorata con l'iniziale di un programma: il colore dipende dal nome, quindi resta sempre lo stesso.</summary>
public sealed class Monogram : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Monogram),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    private static readonly Color[] Palette =
    [
        Color.FromRgb(0x39, 0x87, 0xE5), Color.FromRgb(0x14, 0xA3, 0x94), Color.FromRgb(0x8B, 0x7C, 0xF6), Color.FromRgb(0xD9, 0x8A, 0x12),
        Color.FromRgb(0xD6, 0x4F, 0x8C), Color.FromRgb(0x4F, 0x9D, 0x3A), Color.FromRgb(0x5B, 0x6B, 0x8C), Color.FromRgb(0xC8, 0x5A, 0x3C),
    ];

    public Monogram()
    {
        Width = Height = 22;
        VerticalAlignment = VerticalAlignment.Center;
    }

    private static readonly Dictionary<Color, (Brush Halo, Brush Sphere)> Orbs = [];

    /// <summary>Pennelli (congelati e riusati) della sfera di un colore: alone e sfera con il riflesso.</summary>
    private static (Brush Halo, Brush Sphere) Orb(Color c)
    {
        if (Orbs.TryGetValue(c, out var orb)) return orb;
        static Color Lift(Color c, double t) => Color.FromRgb((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
        static Color Dim(Color c, double t) => Color.FromRgb((byte)(c.R * (1 - t)), (byte)(c.G * (1 - t)), (byte)(c.B * (1 - t)));
        var halo = new RadialGradientBrush(Color.FromArgb(0x55, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
        halo.Freeze();
        var sphere = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.4, 0.35), RadiusX = 0.7, RadiusY = 0.7,
            GradientStops = { new GradientStop(Lift(c, 0.45), 0), new GradientStop(c, 0.55), new GradientStop(Dim(c, 0.35), 1) },
        };
        sphere.Freeze();
        return Orbs[c] = (halo, sphere);
    }

    /// <summary>Colore stabile per un nome (stesso nome, stesso colore, a ogni avvio).</summary>
    public static Color ColorFor(string name)
    {
        var hash = 17;
        foreach (var ch in name.ToLowerInvariant()) hash = unchecked(hash * 31 + ch);
        return Palette[(int)((uint)hash % (uint)Palette.Length)];
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 8 || h < 8) return;
        var text = Text ?? "";
        var c = ColorFor(text);
        // Sfera luminosa (stile "Costellazione"): alone tenue attorno, luce in alto a sinistra, ombra in basso a destra.
        var (halo, sphere) = Orb(c);
        var center = new Point(w / 2, h / 2);
        var r = Math.Min(w, h) / 2;
        dc.DrawEllipse(halo, null, center, r + 4, r + 4);
        dc.DrawEllipse(sphere, null, center, r, r);
        var letter = text.FirstOrDefault(char.IsLetterOrDigit);
        if (letter == default) return;
        var t = ChartText.Make(this, char.ToUpperInvariant(letter).ToString(), Math.Max(9, h * 0.5), Brushes.White, bold: true);
        dc.DrawText(t, new Point((w - t.Width) / 2, (h - t.Height) / 2));
    }
}

/// <summary>Barretta orizzontale dentro una cella: quanto è grande il valore rispetto a un massimo.</summary>
public sealed class MiniBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(MiniBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(MiniBar), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LogProperty = DependencyProperty.Register(
        nameof(Log), typeof(bool), typeof(MiniBar), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(MiniBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>True = scala logaritmica: utile per i byte, che vanno da pochi KB a molti GB.</summary>
    public bool Log { get => (bool)GetValue(LogProperty); set => SetValue(LogProperty, value); }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public MiniBar()
    {
        Height = 5;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Frazione della barra da riempire (0-1).</summary>
    public static double Fraction(double value, double maximum, bool log)
    {
        if (!(value > 0) || !(maximum > 0)) return 0;
        var f = log ? Math.Log10(value + 1) / Math.Log10(maximum + 1) : value / maximum;
        return Math.Clamp(f, 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 6 || h < 2) return;
        dc.DrawRoundedRectangle(ChartShapes.GridBrush(this), null, new Rect(0, 0, w, h), h / 2, h / 2);
        var f = Fraction(Value, Maximum, Log);
        if (f <= 0) return;
        var fill = Fill ?? ChartShapes.Solid(ThemeManager.ColorOf(Metric.Cpu));
        var bar = new Rect(0, 0, Math.Max(h, w * f), h);
        // Barra luminosa: un alone del suo colore appena più largo, poi la barra piena.
        if (fill is SolidColorBrush solid)
        {
            var c = solid.Color;
            dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x38, c.R, c.G, c.B)), null,
                new Rect(bar.X - 2, bar.Y - 2, bar.Width + 4, bar.Height + 4), h / 2 + 2, h / 2 + 2);
        }
        dc.DrawRoundedRectangle(fill, null, bar, h / 2, h / 2);
    }
}

/// <summary>Etichetta arrotondata e colorata (es. TCP, UDP) dentro una cella.</summary>
public sealed class Pill : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Pill),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Colore fisso (per esempio rosso per le blacklist); trasparente = scelto dal testo.</summary>
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Color), typeof(Pill), new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    public Color Tone { get => (Color)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Pillola piena e luminosa (testo bianco): per ciò che deve saltare all'occhio, come una blacklist.</summary>
    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(
        nameof(Filled), typeof(bool), typeof(Pill), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    /// <summary>Cosa scrivere, in grigio e senza pillola, quando il testo è vuoto (es. "—").</summary>
    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(Pill),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public string EmptyText { get => (string)GetValue(EmptyTextProperty); set => SetValue(EmptyTextProperty, value); }

    public Pill()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
    }

    private Color Tint => Tone.A > 0 ? Tone : (Text ?? "").ToUpperInvariant() switch
    {
        "TCP" => ThemeManager.ColorOf(Metric.Cpu),
        "UDP" => ThemeManager.ColorOf(Metric.Memory),
        // Stati delle decisioni: stessi colori in tutta l'app.
        "BLOCCATA" or "BLOCCATO" or "BLOCCATI" or "BLOCCATA AUTO" or "PREVENTIVA"
            or "BLOCKED" or "AUTO-BLOCKED" or "PREVENTIVE" => UiParts.AlertColor,
        "CONSENTITA" or "CONSENTITO" or "ATTIVA" or "ATTIVO" or "OK"
            or "ALLOWED" or "ACTIVE" => UiParts.GoodColor,
        "IN ATTESA" or "DA DECIDERE" or "SBLOCCATA" or "ATTENZIONE" or "DALLO STORICO"
            or "WAITING" or "TO DECIDE" or "UNBLOCKED" or "WARNING" or "FROM HISTORY" => UiParts.WarnColor,
        var other => Monogram.ColorFor(other),
    };

    /// <summary>Testo della pillola: del suo colore, schiarito (bianco se la pillola è piena).</summary>
    private FormattedText Label()
    {
        var c = Tint;
        var ink = Filled ? Brushes.White : ChartShapes.Solid(Color.FromRgb(
            (byte)(c.R + (255 - c.R) * 0.45), (byte)(c.G + (255 - c.G) * 0.45), (byte)(c.B + (255 - c.B) * 0.45)));
        return ChartText.Make(this, Accessibility.ShapeFor(c) + (Text ?? ""), 11, ink, bold: true);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (string.IsNullOrEmpty(Text))
            return string.IsNullOrEmpty(EmptyText) ? new Size(0, 0)
                : new Size(ChartText.Make(this, EmptyText, 12, ChartText.Foreground(this)).Width + 4, 18);
        var t = Label();
        return new Size(Math.Min(t.Width + 16, double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width), t.Height + 4);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Text))
        {
            if (string.IsNullOrEmpty(EmptyText)) return;
            dc.PushOpacity(0.5);
            var e = ChartText.Make(this, EmptyText, 12, ChartText.Foreground(this));
            dc.DrawText(e, new Point(2, (ActualHeight - e.Height) / 2));
            dc.Pop();
            return;
        }
        var c = Tint;
        var box = new Rect(0.5, 0.5, Math.Max(1, ActualWidth - 1), Math.Max(1, ActualHeight - 1));
        dc.PushClip(new RectangleGeometry(new Rect(-6, -6, ActualWidth + 12, ActualHeight + 12)));
        if (Filled)
        {
            // Pillola piena: alone del suo colore tutto intorno, fondo pieno, riflesso in alto.
            dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x30, c.R, c.G, c.B)), null,
                new Rect(box.X - 3, box.Y - 3, box.Width + 6, box.Height + 6), 12, 12);
            var fill = new LinearGradientBrush(
                Color.FromRgb((byte)Math.Min(255, c.R + 30), (byte)Math.Min(255, c.G + 20), (byte)Math.Min(255, c.B + 20)),
                Color.FromRgb((byte)(c.R * 0.8), (byte)(c.G * 0.8), (byte)(c.B * 0.8)), 90);
            fill.Freeze();
            dc.DrawRoundedRectangle(fill, null, box, 9, 9);
        }
        else
        {
            // Pillola di luce: fondo appena tinto, contorno acceso e un alone sottile tutto intorno.
            dc.DrawRoundedRectangle(null, ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x22, c.R, c.G, c.B)), 3), box, 9, 9);
            dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x24, c.R, c.G, c.B)),
                ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x70, c.R, c.G, c.B)), 1), box, 9, 9);
        }
        dc.Pop();
        var t = Label();
        t.MaxTextWidth = Math.Max(1, ActualWidth - 12);
        t.MaxLineCount = 1;
        t.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(t, new Point(Math.Max(6, (ActualWidth - t.Width) / 2), (ActualHeight - t.Height) / 2));
    }
}

/// <summary>
/// Stato con un pallino luminoso del suo colore e il testo in grigio chiaro (es. "● Stabilita"), come nel mockup.
/// </summary>
public sealed class StateDot : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StateDot),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Color), typeof(StateDot), new FrameworkPropertyMetadata(Colors.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Color Tone { get => (Color)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    public StateDot()
    {
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var t = ChartText.Make(this, Text ?? "", 12.5, ChartText.Foreground(this));
        return new Size(Math.Min(t.Width + 16, double.IsInfinity(availableSize.Width) ? t.Width + 16 : availableSize.Width), Math.Max(16, t.Height));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var c = Tone;
        var cy = ActualHeight / 2;
        dc.DrawEllipse(ChartShapes.Solid(Color.FromArgb(0x40, c.R, c.G, c.B)), null, new Point(4, cy), 5.5, 5.5);
        dc.DrawEllipse(ChartShapes.Solid(c), null, new Point(4, cy), 3, 3);
        var t = ChartText.Make(this, Text ?? "", 12.5, ChartText.Foreground(this));
        t.MaxTextWidth = Math.Max(1, ActualWidth - 14);
        t.MaxLineCount = 1;
        t.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(t, new Point(14, (ActualHeight - t.Height) / 2));
    }
}

/// <summary>
/// Traffico in una cella (stile del mockup): due barrette luminose sovrapposte, ↑ inviati nel colore dell'upload e
/// ↓ ricevuti in quello del download, ognuna con il suo valore a destra in caratteri a larghezza fissa.
/// La lunghezza è in scala logaritmica (da pochi KB a molti GB), come le vecchie barre.
/// </summary>
public sealed class TrafficCell : FrameworkElement
{
    public static readonly DependencyProperty SentProperty = DependencyProperty.Register(
        nameof(Sent), typeof(double), typeof(TrafficCell), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReceivedProperty = DependencyProperty.Register(
        nameof(Received), typeof(double), typeof(TrafficCell), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SentTextProperty = DependencyProperty.Register(
        nameof(SentText), typeof(string), typeof(TrafficCell), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ReceivedTextProperty = DependencyProperty.Register(
        nameof(ReceivedText), typeof(string), typeof(TrafficCell), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public double Sent { get => (double)GetValue(SentProperty); set => SetValue(SentProperty, value); }
    public double Received { get => (double)GetValue(ReceivedProperty); set => SetValue(ReceivedProperty, value); }
    public string SentText { get => (string)GetValue(SentTextProperty); set => SetValue(SentTextProperty, value); }
    public string ReceivedText { get => (string)GetValue(ReceivedTextProperty); set => SetValue(ReceivedTextProperty, value); }

    /// <summary>Massimo della scala (byte): 10 GB come le vecchie barre.</summary>
    public double Maximum { get; set; } = 10_000_000_000;

    private static readonly Typeface Mono = new(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public TrafficCell()
    {
        Height = 28;
        VerticalAlignment = VerticalAlignment.Center;
        ToolTip = L.T("infographics.sent-received-bar-shows-order-magnitude");
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        if (w < 40) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, ActualHeight));
        const double textW = 70;
        var barW = Math.Max(10, w - textW - 8);
        Row(dc, 3, Sent, "↑ " + SentText, ThemeManager.ColorOf(Metric.Upload), barW);
        Row(dc, 16, Received, "↓ " + ReceivedText, ThemeManager.ColorOf(Metric.Download), barW);
    }

    private void Row(DrawingContext dc, double y, double value, string text, Color c, double barW)
    {
        const double h = 3;
        var track = ChartShapes.Primary(this) is SolidColorBrush p ? Color.FromArgb(0x10, p.Color.R, p.Color.G, p.Color.B) : Color.FromArgb(0x10, 255, 255, 255);
        var barY = y + 4;
        dc.DrawRoundedRectangle(ChartShapes.Solid(track), null, new Rect(0, barY, barW, h), 1.5, 1.5);
        var f = MiniBar.Fraction(value, Maximum, log: true);
        if (f > 0)
        {
            var len = Math.Max(h, barW * f);
            dc.DrawRoundedRectangle(ChartShapes.Solid(Color.FromArgb(0x38, c.R, c.G, c.B)), null, new Rect(-2, barY - 2, len + 4, h + 4), 3.5, 3.5);
            dc.DrawRoundedRectangle(ChartShapes.Solid(c), null, new Rect(0, barY, len, h), 1.5, 1.5);
        }
        var ink = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.4), (byte)(c.G + (255 - c.G) * 0.4), (byte)(c.B + (255 - c.B) * 0.4));
        var t = new FormattedText(text, L.Culture, FlowDirection.LeftToRight, Mono, 11,
            ChartShapes.Solid(ink), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(t, new Point(barW + 8, y + 5.5 - t.Height / 2));
    }
}
