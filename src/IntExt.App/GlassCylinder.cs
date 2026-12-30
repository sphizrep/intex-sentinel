using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace IntExt.App;

/// <summary>
/// Volume disegnato come un cilindro di vetro riempito di luce fino alla percentuale usata (stile "Costellazione").
/// Il colore segue la personalizzazione col tasto destro di <see cref="LookKey"/> (la stessa chiave della vecchia ciambella),
/// tranne sopra l'80 % (arancione) e il 90 % (rosso), che restano fissi come avviso.
/// </summary>
public sealed class GlassCylinder : Canvas
{
    private const double W = 118, H = 132, Rx = 50, Ry = 14, Top = 30, Bottom = 102, Left = 9;
    private readonly Path _liquid = new();
    private readonly Ellipse _surfaceGlow = new() { Width = Rx * 2, Height = Ry * 2, Effect = new BlurEffect { Radius = 12 }, Opacity = 0.75 };
    private readonly Ellipse _surface = new() { Width = Rx * 2, Height = Ry * 2, Opacity = 0.6 };
    private readonly Ellipse _shadow = new() { Width = Rx * 2, Height = 24, Opacity = 0.12 };
    private double _fraction;
    private Color _base = Colors.SteelBlue;

    /// <summary>Chiave per la personalizzazione col tasto destro (colore di "Usato").</summary>
    public string? LookKey { get; set; }

    public GlassCylinder()
    {
        Width = W;
        Height = H;
        IsHitTestVisible = true;
        Background = Brushes.Transparent;

        SetLeft(_shadow, Left);
        SetTop(_shadow, 104);
        Children.Add(_shadow);

        var glass = new Path
        {
            Data = Body(Top, closedTop: false),
            Fill = Frozen(new LinearGradientBrush(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x03, 0xFF, 0xFF, 0xFF), 0)),
            Stroke = Frozen(new SolidColorBrush(Color.FromArgb(0x48, 0xA0, 0xBE, 0xFF))),
            StrokeThickness = 1,
        };
        Children.Add(glass);
        Children.Add(_liquid);
        Children.Add(_surfaceGlow);
        Children.Add(_surface);

        // Bocca del cilindro e un riflesso verticale sul vetro.
        var rim = new Ellipse
        {
            Width = Rx * 2, Height = Ry * 2,
            Fill = Frozen(new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF))),
            Stroke = Frozen(new SolidColorBrush(Color.FromArgb(0x73, 0xBE, 0xD2, 0xFF))),
        };
        SetLeft(rim, Left);
        SetTop(rim, Top - Ry);
        Children.Add(rim);
        var shine = new Rectangle
        {
            Width = 6, Height = Bottom - Top - 6, RadiusX = 3, RadiusY = 3,
            Fill = Frozen(new LinearGradientBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 90)),
        };
        SetLeft(shine, Left + 12);
        SetTop(shine, Top + 8);
        Children.Add(shine);

        ChartLooks.Track(this);
        ChartLooks.Changed += Redraw;
        Unloaded += (_, _) => ChartLooks.Changed -= Redraw;
        Loaded += (_, _) => { ChartLooks.Changed -= Redraw; ChartLooks.Changed += Redraw; Redraw(); };
        ChartMenu.Attach(this, () => LookKey is null ? null : new ChartMenuSpec
        {
            Key = LookKey,
            Series = [(L.T("glass-cylinder.used"), ChartLooks.ColorOf(LookKey, L.T("glass-cylinder.used"), _base))],
            Hide = false, Styles = false, AveragePeak = false, Grid = false,
        });
    }

    /// <summary>Colore del riempimento (prima di soglie e personalizzazione).</summary>
    public Color BaseColor { get => _base; set { _base = value; Redraw(); } }

    /// <summary>Quanto è pieno, da 0 a 1.</summary>
    public double Fraction { get => _fraction; set { _fraction = Math.Clamp(value, 0, 1); Redraw(); } }

    /// <summary>Colore usato adesso: rosso o arancione sopra le soglie, altrimenti quello scelto.</summary>
    public Color CurrentColor => _fraction >= 0.9 ? UiParts.AlertColor
        : _fraction >= 0.8 ? UiParts.WarnColor
        : ChartLooks.ColorOf(LookKey, L.T("glass-cylinder.used"), _base);

    private void Redraw()
    {
        var color = CurrentColor;
        var level = Bottom - (Bottom - Top) * _fraction;
        _liquid.Data = Body(level, closedTop: true);
        _liquid.Fill = Frozen(new LinearGradientBrush(Color.FromArgb(0x70, color.R, color.G, color.B), Color.FromArgb(0x30, color.R, color.G, color.B), 90));
        var solid = Frozen(new SolidColorBrush(color));
        _surface.Fill = _surfaceGlow.Fill = _shadow.Fill = solid;
        SetLeft(_surface, Left);
        SetTop(_surface, level - Ry);
        SetLeft(_surfaceGlow, Left);
        SetTop(_surfaceGlow, level - Ry);
        _surface.Visibility = _surfaceGlow.Visibility = _fraction > 0.005 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Fianchi e fondo del cilindro dall'altezza <paramref name="top"/> in giù; chiuso in alto da mezza ellisse se richiesto.</summary>
    private static StreamGeometry Body(double top, bool closedTop)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(Left, top), closedTop, closedTop);
            ctx.LineTo(new Point(Left, Bottom), true, true);
            ctx.ArcTo(new Point(Left + 2 * Rx, Bottom), new Size(Rx, Ry), 0, false, SweepDirection.Counterclockwise, true, true);
            ctx.LineTo(new Point(Left + 2 * Rx, top), true, true);
            if (closedTop) ctx.ArcTo(new Point(Left, top), new Size(Rx, Ry), 0, false, SweepDirection.Counterclockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }
}
