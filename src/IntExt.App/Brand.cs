using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IntExt.App;

/// <summary>
/// Logo di InteX Sentinel (variante B "Occhio che veglia"): Assets/logo.png, 512 px su sfondo trasparente,
/// generato da scripts/branding/make_icons.py insieme ad app.ico.
/// </summary>
public static class Brand
{
    private static readonly Dictionary<int, ImageSource?> Cache = [];

    /// <summary>Il logo decodificato alla larghezza data (in pixel), congelato; null se la risorsa non si apre.</summary>
    public static ImageSource? Logo(int pixels = 512)
    {
        if (Cache.TryGetValue(pixels, out var cached)) return cached;
        ImageSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri("pack://application:,,,/Assets/logo.png");
            bitmap.DecodePixelWidth = pixels;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception ex) when (ex is System.IO.IOException or NotSupportedException or InvalidOperationException or UriFormatException)
        {
            CrashLog.Write("logo dell'app", ex);
        }
        Cache[pixels] = image;
        return image;
    }
}

/// <summary>
/// Filigrana del logo (variante "C · Costellazione", scelta dall'utente il 13/12 per la 0.22.3): disegnata a vettori alla
/// misura vera, con linee sottili di 1–1,2 pixel a qualunque grandezza, invece del PNG ingrandito che aveva tratti spessi.
/// Occhio tratteggiato, anello schiacciato quanto basta per toccare il bordo dell'occhio solo in alto e in basso,
/// 60 puntini (dorati ogni 5), lancetta, pupilla. Coordinate del disegno su 64 unità, come logo.svg.
/// </summary>
public sealed class BrandWatermarkMark : FrameworkElement
{
    private static readonly Color Violet = Color.FromRgb(0xB2, 0x8C, 0xFF), Amber = Color.FromRgb(0xFF, 0xC8, 0x57);

    /// <summary>Schiacciamento verticale dell'anello: il suo punto più alto tocca l'apice dell'occhio (calcolato sul disegno).</summary>
    private const double Squash = 0.846;

    protected override void OnRender(DrawingContext dc)
    {
        var side = Math.Min(ActualWidth, ActualHeight);
        if (side < 32) return;
        var k = side / 64;
        var ox = (ActualWidth - side) / 2;
        var oy = (ActualHeight - side) / 2;
        Point P(double x, double y) => new(ox + x * k, oy + y * k);
        Point Ring(double r, double degrees) =>
            P(32 + r * Math.Cos(degrees * Math.PI / 180), 32 + r * Squash * Math.Sin(degrees * Math.PI / 180));
        static Pen Make(Color c, double alpha, double width, DoubleCollection? dash = null)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B)), width)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (dash is not null) pen.DashStyle = new DashStyle(dash, 0);
            pen.Freeze();
            return pen;
        }

        // Occhio: due archi (quadratiche) da un angolo all'altro, tratteggiati.
        var eye = new StreamGeometry();
        using (var g = eye.Open())
        {
            g.BeginFigure(P(2.5, 32), false, true);
            g.QuadraticBezierTo(P(32, 4), P(61.5, 32), true, true);
            g.QuadraticBezierTo(P(32, 60), P(2.5, 32), true, true);
        }
        eye.Freeze();
        dc.DrawGeometry(null, Make(Violet, 0.8, 1, new DoubleCollection { 2, 5 }), eye);

        // Anello e puntini.
        dc.DrawEllipse(null, Make(Amber, 0.6, 1), P(32, 32), 16.6 * k, 16.6 * Squash * k);
        var gold = new SolidColorBrush(Amber);
        var violet = new SolidColorBrush(Violet);
        gold.Freeze();
        violet.Freeze();
        for (var i = 0; i < 60; i++)
        {
            var major = i % 5 == 0;
            var r = Math.Max(major ? 1.6 : 0.9, (major ? 0.55 : 0.28) * k);
            dc.DrawEllipse(major ? gold : violet, null, Ring(14.6, i * 6), r, r * (0.5 + Squash / 2));
        }

        // Lancetta e pupilla.
        dc.DrawLine(Make(Amber, 1, 1), P(32, 32), Ring(13.55, -35));
        dc.DrawEllipse(null, Make(Colors.White, 1, 1.2), P(32, 32), 4.4 * k, 4.4 * k);
        dc.DrawEllipse(Brushes.White, null, P(32, 32), Math.Max(2, 1.1 * k), Math.Max(2, 1.1 * k));
    }
}
