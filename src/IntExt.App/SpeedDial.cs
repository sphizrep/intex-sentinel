using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using IntExt.Core.Charts;
using IntExt.Core.NetOps.Iperf;

namespace IntExt.App;

/// <summary>
/// Il contachilometri di Strumenti › Throughput › Internet: arco grande per il download, arco sottile dentro per l'upload.
/// Durante la prova la lancetta e il numero al centro seguono il verso in corso; a prova finita la lancetta sparisce e al
/// centro restano le due medie. Si ridisegna solo mentre la lancetta si muove; con le animazioni ridotte va subito al valore.
/// </summary>
internal sealed class SpeedDial : FrameworkElement
{
    private const double From = -125, Sweep = 250; // gradi, 0 = in alto
    private const double BoxWidth = 380, BoxHeight = 300; // il disegno è pensato in questa misura, poi si adatta

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _last;
    private bool _moving;
    private InternetSpeedPhase? _phase; // null = prova finita
    private double? _down, _up;         // dove deve arrivare
    private double _shownDown, _shownUp; // dov'è adesso

    public SpeedDial()
    {
        ThemeManager.Changed += InvalidateVisual;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Settle(); };
        Unloaded += (_, _) => Settle();
    }

    /// <summary>Una prova che comincia: lancetta e archi a zero.</summary>
    public void Reset()
    {
        (_phase, _down, _up) = (InternetSpeedPhase.Download, null, null);
        _shownDown = _shownUp = 0;
        Settle();
    }

    /// <summary>La prova in corso: la velocità di adesso nel verso <paramref name="phase"/>.</summary>
    public void Follow(InternetSpeedPhase phase, double? down, double? up) => Go(phase, down, up);

    /// <summary>La prova finita: le due medie. <paramref name="up"/> null = upload non misurato.</summary>
    public void Finish(double down, double? up) => Go(null, down, up);

    private void Go(InternetSpeedPhase? phase, double? down, double? up)
    {
        (_phase, _down, _up) = (phase, down, up);
        if (Accessibility.ReducedMotion || !IsVisible) { Settle(); return; }
        InvalidateVisual();
        if (_moving) return;
        _moving = true;
        _last = _clock.Elapsed;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        var pull = 1 - Math.Exp(-(now - _last).TotalSeconds * 6); // arriva in circa mezzo secondo, a qualunque frequenza
        _last = now;
        _shownDown += ((_down ?? 0) - _shownDown) * pull;
        _shownUp += ((_up ?? 0) - _shownUp) * pull;
        if (Near(_shownDown, _down) && Near(_shownUp, _up)) Settle();
        else InvalidateVisual();
    }

    private static bool Near(double shown, double? goal) => Math.Abs(shown - (goal ?? 0)) <= Math.Max(0.02, (goal ?? 0) * 0.001);

    /// <summary>Al valore giusto, e fermo.</summary>
    private void Settle()
    {
        if (_moving) CompositionTarget.Rendering -= OnRendering;
        _moving = false;
        (_shownDown, _shownUp) = (_down ?? 0, _up ?? 0);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = Math.Min(double.IsInfinity(available.Width) ? BoxWidth : available.Width, BoxWidth);
        if (!double.IsInfinity(available.Height)) width = Math.Min(width, available.Height * BoxWidth / BoxHeight);
        return new Size(width, width * BoxHeight / BoxWidth);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var scale = Math.Min(ActualWidth / BoxWidth, ActualHeight / BoxHeight);
        if (scale <= 0.05) return;
        dc.PushTransform(new TranslateTransform((ActualWidth - BoxWidth * scale) / 2, (ActualHeight - BoxHeight * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var ink = ChartShapes.Primary(this);
        var muted = ChartText.Foreground(this);
        var (down, up) = (ThemeManager.ColorOf(Metric.Download), ThemeManager.ColorOf(Metric.Upload));
        var tone = ink is SolidColorBrush p ? p.Color : Colors.White;

        Track(dc, 150, 14, tone);
        Track(dc, 133, 7, tone);
        Value(dc, 150, 14, down, _shownDown);
        Value(dc, 133, 7, up, _shownUp);
        foreach (var (mbps, label) in SpeedScale.Stops)
        {
            var text = ChartText.Make(this, label.Replace(",", L.Culture.NumberFormat.NumberDecimalSeparator), 13, muted);
            var at = At(174, SpeedScale.Fraction(mbps));
            dc.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
        }

        if (_phase is { } phase)
        {
            var (color, shown, known) = phase == InternetSpeedPhase.Upload ? (up, _shownUp, _up) : (down, _shownDown, _down);
            var (a, b) = (At(86, SpeedScale.Fraction(shown)), At(140, SpeedScale.Fraction(shown)));
            dc.DrawLine(ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x50, color.R, color.G, color.B)), 11), a, b);
            dc.DrawLine(ChartShapes.Pen(ink, 3.5), a, b);
            Center(dc, phase == InternetSpeedPhase.Upload ? "Upload" : "Download", 16, ChartShapes.Solid(color), 130);
            Number(dc, known is null ? null : shown, 46, 16, ink, muted, 150);
        }
        else
        {
            Center(dc, "Download", 15, ChartShapes.Solid(down), 98);
            Number(dc, _shownDown, 42, 15, ink, muted, 114);
            Center(dc, "Upload", 15, ChartShapes.Solid(up), 200);
            if (_up is null) Center(dc, L.T("speed-dial.not-measured"), 15, muted, 222);
            else Number(dc, _shownUp, 28, 14, ink, muted, 217);
        }
        dc.Pop();
        dc.Pop();
    }

    private static Point At(double radius, double fraction)
    {
        var angle = (From + Sweep * fraction) * Math.PI / 180;
        return new Point(BoxWidth / 2 + radius * Math.Sin(angle), 180 - radius * Math.Cos(angle));
    }

    private static Geometry Arc(double radius, double fraction)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(radius, 0), false, false);
            ctx.ArcTo(At(radius, fraction), new Size(radius, radius), 0, fraction * Sweep > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    private static void Track(DrawingContext dc, double radius, double thickness, Color tone) =>
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x18, tone.R, tone.G, tone.B)), thickness), Arc(radius, 1));

    /// <summary>Arco luminoso, come gli altri anelli dell'app: alone largo e tenue, poi l'arco pieno.</summary>
    private static void Value(DrawingContext dc, double radius, double thickness, Color color, double mbps)
    {
        var fraction = SpeedScale.Fraction(mbps);
        if (fraction <= 0.002) return;
        var arc = Arc(radius, fraction);
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Color.FromArgb(0x30, color.R, color.G, color.B)), thickness + 8), arc);
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(color), thickness), arc);
    }

    /// <summary>Numero grande e, sotto, la sua unità: gli stessi arrotondamenti del resto della pagina.</summary>
    private void Number(DrawingContext dc, double? mbps, double size, double unitSize, Brush ink, Brush muted, double top)
    {
        var parts = mbps is { } v ? IperfWire.FormatMbps(v).Split(' ', 2) : ["—", "Mbit/s"];
        var height = Center(dc, parts[0], size, ink, top, bold: true);
        Center(dc, parts[1], unitSize, muted, top + height * 0.93);
    }

    private double Center(DrawingContext dc, string text, double size, Brush brush, double top, bool bold = false)
    {
        var t = ChartText.Make(this, text, size, brush, bold);
        dc.DrawText(t, new Point((BoxWidth - t.Width) / 2, top));
        return t.Height;
    }

    // ---------------- Lettura dello schermo ----------------

    private string Spoken => _phase switch
    {
        null => $"Download {IperfWire.FormatMbps(_down ?? 0)}, upload {(_up is { } u ? IperfWire.FormatMbps(u) : L.T("speed-dial.not-measured"))}",
        InternetSpeedPhase.Upload => L.T("speed-dial.uploading", _up is { } u ? IperfWire.FormatMbps(u) : L.T("speed-dial.starting")),
        _ => L.T("speed-dial.downloading", _down is { } d ? IperfWire.FormatMbps(d) : L.T("speed-dial.starting")),
    };

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(SpeedDial dial) : FrameworkElementAutomationPeer(dial)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(SpeedDial);
        protected override string GetNameCore() => dial.Spoken;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
