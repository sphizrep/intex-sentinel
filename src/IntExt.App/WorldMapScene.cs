using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using IntExt.Core;
using IntExt.Core.Geo;

namespace IntExt.App;

/// <summary>
/// Net-Ops · Mappa: planisfero (o globo) a puntini con le linee da questo PC verso i luoghi delle destinazioni.
/// Lo spessore della linea è il traffico, i tre luoghi più pesanti sono in ambra, le destinazioni in blacklist in rosso
/// con un anello che pulsa; i Paesi sono tinti in base al traffico. Rotellina = zoom, trascinamento = sposta (sul globo ruota),
/// passaggio del mouse = riquadro con i dettagli, clic = seleziona il luogo o il Paese, clic sul mare = deseleziona.
/// I puntini si disegnano in un'immagine rifatta solo quando cambiano zoom, posizione, dimensioni o colori; ogni fotogramma
/// ridisegna soltanto linee e segnaposto (poche decine di figure).
/// </summary>
public sealed class WorldMapScene : AnimatedScene
{
    private MapSummary _summary = MapSummary.Empty;
    private readonly Dictionary<string, FormattedText> _texts = new();
    private RenderTargetBitmap? _dots;
    private string? _dotsKey;
    private Vector _dotsOffset; // spostamento della vista quando l'immagine dei puntini è stata fatta (piano)
    private bool _dragging;
    private Point _dragStart, _lastMouse;
    private bool _dragMoved;
    private MapPlace? _hover;
    private Point _hoverAt;
    private Vector _offset; // angolo in alto a sinistra della mappa intera, in pixel (piano)
    private bool _offsetSet;
    private double _zoom = 1;
    private double _lat0 = 30, _lon0 = 10; // centro del globo
    private int _tintVersion;

    public const double MinZoom = 1, MaxZoom = 8;

    /// <summary>Clic su un luogo (null = clic sul mare o su un Paese senza destinazioni).</summary>
    public event Action<MapPlace?>? PlaceClicked;

    /// <summary>Clic su un Paese (codice ISO; null sul mare).</summary>
    public event Action<string?>? CountryClicked;

    public event Action<double>? ZoomChanged;

    public WorldMapScene()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => { ClampOffset(); InvalidateVisual(); };
    }

    public MapSummary Summary
    {
        get => _summary;
        set
        {
            _summary = value ?? MapSummary.Empty;
            if (_hover is not null) _hover = _summary.Places.FirstOrDefault(p => p.Key == _hover.Key);
            _tintVersion++;
            InvalidateVisual();
        }
    }

    /// <summary>Posizione di questo PC (centro del Paese impostato in Windows).</summary>
    public (double Lat, double Lon) Home { get; set; } = (42.5, 12.5);

    public string HomeLabel { get; set; } = L.T("world-map-scene.this-pc");

    private int _homeLocal;

    /// <summary>Connessioni verso la rete di casa: un anello verde sul punto di questo PC con il loro numero.</summary>
    public int HomeLocalCount
    {
        get => _homeLocal;
        set
        {
            if (_homeLocal == value) return;
            _homeLocal = value;
            InvalidateVisual();
        }
    }

    private static readonly Color LocalColor = Color.FromRgb(0x10, 0xB9, 0x81);

    public bool Globe
    {
        get => _globe;
        set
        {
            if (_globe == value) return;
            _globe = value;
            _zoom = 1;
            if (value) (_lat0, _lon0) = (Math.Clamp(Home.Lat, -60, 60), Home.Lon);
            _offsetSet = false;
            ZoomChanged?.Invoke(_zoom);
            InvalidateVisual();
        }
    }
    private bool _globe;

    /// <summary>Paese evidenziato (in ambra): quello scelto nella colonna a destra o con un clic.</summary>
    public string? SelectedCountry
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; _tintVersion++; InvalidateVisual(); }
    }
    private string? _selected;

    /// <summary>Linee tratteggiate in movimento (spunta della pagina); spente = linee piene ferme.</summary>
    public bool Animate
    {
        get => _animate;
        set { _animate = value; Paused = !value; }
    }
    private bool _animate = true;

    public double Zoom
    {
        get => _zoom;
        set => SetZoom(value, new Point(ActualWidth / 2, ActualHeight / 2));
    }

    private double MinZ => Globe ? 0.6 : MinZoom;
    private double MaxZ => Globe ? 3 : MaxZoom;

    private void SetZoom(double value, Point around)
    {
        value = Math.Clamp(value, MinZ, MaxZ);
        if (Math.Abs(value - _zoom) < 1e-6) return;
        if (!Globe)
        {
            // Il punto sotto il mouse resta fermo.
            var before = MapWidth;
            var mx = (around.X - _offset.X) / before;
            var my = (around.Y - _offset.Y) / before;
            _zoom = value;
            var after = MapWidth;
            _offset = new Vector(around.X - mx * after, around.Y - my * after);
            ClampOffset();
        }
        else _zoom = value;
        ZoomChanged?.Invoke(_zoom);
        InvalidateVisual();
    }

    /// <summary>Porta un punto al centro della vista e ingrandisce (da «Mostra sulla mappa»).</summary>
    public void Focus(double lat, double lon, double zoom = 3)
    {
        if (Globe)
        {
            (_lat0, _lon0) = (Math.Clamp(lat, -70, 70), lon);
            _zoom = Math.Clamp(Math.Max(_zoom, 1.4), MinZ, MaxZ);
        }
        else
        {
            _zoom = Math.Clamp(zoom, MinZ, MaxZ);
            var (x, y) = MapProjection.Flat(lat, lon, MapWidth);
            _offset = new Vector(ActualWidth / 2 - x, ActualHeight / 2 - y);
            _offsetSet = true;
            ClampOffset();
        }
        ZoomChanged?.Invoke(_zoom);
        InvalidateVisual();
    }

    // ================= Geometria =================

    /// <summary>Larghezza della mappa intera (da -180° a 180°) allo zoom attuale.</summary>
    private double MapWidth
    {
        get
        {
            var w = Math.Max(1, ActualWidth);
            var h = Math.Max(1, ActualHeight);
            // A zoom 1 la mappa entra tutta, un po' più larga della vista per tagliare il Pacifico vuoto.
            var fit = Math.Min(w * 1.12, h * 360 / (MapProjection.TopLat - MapProjection.BottomLat));
            return Math.Max(fit, 200) * _zoom;
        }
    }

    private double MapHeight => MapWidth * (MapProjection.TopLat - MapProjection.BottomLat) / 360;

    private void ClampOffset()
    {
        if (Globe || ActualWidth <= 0) return;
        var w = MapWidth;
        var h = MapHeight;
        if (!_offsetSet)
        {
            // Prima apertura: questo PC un po' a sinistra del centro, così le Americhe e l'Asia restano in vista.
            var (hx, _) = MapProjection.Flat(Home.Lat, Home.Lon, w);
            _offset = new Vector(ActualWidth * 0.5 - hx, (ActualHeight - h) / 2);
            _offsetSet = true;
        }
        double ox = _offset.X, oy = _offset.Y;
        ox = w <= ActualWidth ? (ActualWidth - w) / 2 : Math.Clamp(ox, ActualWidth - w, 0);
        oy = h <= ActualHeight ? (ActualHeight - h) / 2 : Math.Clamp(oy, ActualHeight - h, 0);
        _offset = new Vector(ox, oy);
    }

    private double GlobeRadius => Math.Min(ActualWidth, ActualHeight) * 0.46 * _zoom;
    private Point GlobeCenter => new(ActualWidth / 2, ActualHeight / 2);

    /// <summary>Punto sullo schermo; <c>Front</c> falso se dietro il globo.</summary>
    private (Point P, bool Front) Project(double lat, double lon)
    {
        if (Globe)
        {
            var (x, y, front) = MapProjection.Globe(lat, lon, _lat0, _lon0);
            var r = GlobeRadius;
            return (new Point(GlobeCenter.X + x * r, GlobeCenter.Y + y * r), front);
        }
        var (fx, fy) = MapProjection.Flat(lat, lon, MapWidth);
        return (new Point(fx + _offset.X, fy + _offset.Y), true);
    }

    private (double Lat, double Lon)? Unproject(Point p)
    {
        if (Globe)
        {
            var r = GlobeRadius;
            return MapProjection.Unglobe((p.X - GlobeCenter.X) / r, (p.Y - GlobeCenter.Y) / r, _lat0, _lon0);
        }
        var (lat, lon) = MapProjection.Unflat(p.X - _offset.X, p.Y - _offset.Y, MapWidth);
        return lat > MapProjection.TopLat || lat < MapProjection.BottomLat ? null : (lat, lon);
    }

    // ================= Colori =================

    private static Color Ink => ThemeManager.Current.Dark ? Colors.White : Colors.Black;
    private static Color LandColor => Alpha(Mix(Ink, MapColors.WireColor, 0.35), ThemeManager.Current.Dark ? 0.26 : 0.30);
    private static Color TrafficColor => MapColors.WireColor;
    private static Color TopColor => MapColors.HeavyColor;
    private static Color AlertColor => MapColors.AlertColor;
    private static readonly Color HomeColor = Color.FromRgb(0xB2, 0x8C, 0xFF); // viola del logo
    private string? HomeCountry { get; set; }

    /// <summary>Codice del Paese di questo PC (puntini in viola).</summary>
    public string? HomeCountryCode
    {
        get => HomeCountry;
        set { HomeCountry = value; _tintVersion++; InvalidateVisual(); }
    }

    private Color DotColor(string country)
    {
        if (country == _selected) return Alpha(TopColor, 0.95);
        var total = _summary.Countries.FirstOrDefault(c => c.Country == country);
        if (total is { Blacklisted: true }) return Alpha(AlertColor, 0.62);
        if (total is not null) return Alpha(Mix(LandColor, TrafficColor, 1), 0.35 + 0.6 * _summary.Intensity(country));
        if (country == HomeCountry) return Alpha(HomeColor, 0.8);
        return LandColor;
    }

    // ================= Disegno =================

    protected override void RenderScene(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 40 || h < 40) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // tutta l'area riceve il mouse
        if (!Globe) ClampOffset();
        if (Globe) DrawGlobeBack(dc);
        DrawDots(dc, w, h);
        DrawFlows(dc);
        DrawHome(dc);
        DrawHover(dc);
    }

    private void DrawGlobeBack(DrawingContext dc)
    {
        var r = GlobeRadius;
        var c = GlobeCenter;
        var page = ThemeManager.Current.Page;
        var halo = Radial(Alpha(TrafficColor, 0.22), Alpha(TrafficColor, 0), new Point(0.5, 0.5));
        dc.DrawEllipse(halo, null, c, r * 1.18, r * 1.18);
        var body = new RadialGradientBrush(Mix(page, TrafficColor, ThemeManager.Current.Dark ? 0.14 : 0.08), Mix(page, Colors.Black, ThemeManager.Current.Dark ? 0.25 : 0.04))
        {
            GradientOrigin = new Point(0.35, 0.3), Center = new Point(0.45, 0.4), RadiusX = 0.7, RadiusY = 0.7,
        };
        body.Freeze();
        dc.DrawEllipse(body, ChartShapes.Pen(ChartShapes.Solid(Alpha(TrafficColor, 0.35)), 1), c, r, r);
    }

    private void DrawDots(DrawingContext dc, double w, double h)
    {
        var key = Globe
            ? $"g|{w:0}|{h:0}|{_zoom:0.###}|{_lat0:0.##}|{_lon0:0.##}|{_tintVersion}|{ThemeManager.Current.Page}"
            : $"f|{w:0}|{h:0}|{_zoom:0.###}|{_tintVersion}|{ThemeManager.Current.Page}";
        var offsetKey = Globe ? "" : $"|{_offset.X:0}|{_offset.Y:0}";
        // Durante il trascinamento del piano si sposta l'immagine già pronta; si rifà quando il mouse si ferma.
        if (_dots is null || _dotsKey != key + offsetKey && !(_dragging && !Globe && _dotsKey?.StartsWith(key, StringComparison.Ordinal) == true))
        {
            _dots = RenderDots(w, h);
            _dotsKey = key + offsetKey;
            _dotsOffset = _offset;
        }
        var shift = Globe ? new Vector() : _offset - _dotsOffset;
        dc.DrawImage(_dots, new Rect(shift.X, shift.Y, _dots.Width, _dots.Height));
    }

    private RenderTargetBitmap RenderDots(double w, double h)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            double spacing;
            int stride;
            if (Globe)
            {
                // Distanza tra due celle da 0,5° all'equatore, sullo schermo.
                var cell = GlobeRadius * Math.PI / 360;
                stride = Math.Max(1, (int)Math.Ceiling(5.0 / cell));
                spacing = cell * stride;
            }
            else
            {
                var cell = MapWidth / 720;
                stride = Math.Max(1, (int)Math.Ceiling(6.0 / cell));
                spacing = cell * stride;
            }
            // Zoom alto: una cella da 0,5° diventa larga molti pixel e i puntini si diradavano fino a non far più leggere i
            // Paesi (1.1.3). Ogni cella di terra si riempie allora con n × n puntini, solo per le celle nella vista.
            var split = stride == 1 ? Math.Clamp((int)Math.Floor(spacing / 6.0), 1, 4) : 1;
            var cellPixels = spacing;
            spacing /= split;
            var radius = Math.Clamp(spacing * 0.3, 0.9, 3.2);
            var brushes = new Dictionary<string, Brush>();
            Brush BrushOf(string cc)
            {
                if (brushes.TryGetValue(cc, out var b)) return b;
                b = new SolidColorBrush(DotColor(cc));
                b.Freeze();
                return brushes[cc] = b;
            }
            var view = new Rect(-4, -4, w + 8, h + 8);
            var near = split > 1 ? new Rect(-cellPixels, -cellPixels, w + 2 * cellPixels, h + 2 * cellPixels) : view;
            foreach (var cell in Sample(stride))
            {
                var (center, centerFront) = Project(cell.Lat, cell.Lon);
                if (!centerFront || !near.Contains(center)) continue;
                for (var i = 0; i < split * split; i++)
                {
                var d = cell;
                var (p, front) = (center, centerFront);
                if (split > 1)
                {
                    // Sotto-punti equidistanti dentro la cella (0,5° di lato, centrata sul campione).
                    var dLat = ((i / split + 0.5) / split - 0.5) * 0.5;
                    var dLon = ((i % split + 0.5) / split - 0.5) * 0.5;
                    (p, front) = Project(cell.Lat + dLat, cell.Lon + dLon);
                }
                if (!front || !view.Contains(p)) continue;
                var r = radius;
                if (Globe)
                {
                    // Verso il bordo del globo i puntini si rimpiccioliscono (effetto sfera).
                    var dist = (p - GlobeCenter).Length / GlobeRadius;
                    r = radius * Math.Max(0.35, Math.Sqrt(Math.Max(0, 1 - dist * dist)));
                }
                dc.DrawEllipse(BrushOf(d.Country), null, p, r, r);
                }
            }
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static readonly Dictionary<int, List<WorldDot>> Samples = new();

    private static List<WorldDot> Sample(int stride)
    {
        stride = Math.Min(stride, 16);
        if (!Samples.TryGetValue(stride, out var list)) Samples[stride] = list = WorldDots.Sample(stride);
        return list;
    }

    private void DrawFlows(DrawingContext dc)
    {
        var (home, _) = Project(Home.Lat, Home.Lon);
        var maxTotal = _summary.Places.Count == 0 ? 1 : Math.Max(1, _summary.Places.Max(p => p.Total));
        var labels = new List<(MapPlace Place, Point Target, FormattedText Text)>();
        // Prima le linee normali, poi le più pesanti e le blacklist sopra.
        foreach (var place in _summary.Places.OrderBy(p => p.Blacklisted ? 2 : p.Rank > 0 ? 1 : 0).ThenBy(p => p.Total))
        {
            var color = place.Blacklisted ? AlertColor : place.Rank > 0 ? TopColor : TrafficColor;
            var mb = place.Total / 1024.0 / 1024.0;
            var width = place.Blacklisted ? 1.8 : Math.Clamp(0.9 + Math.Log10(mb * 10 + 1) * 1.15, 1, 4.2);
            var opacity = place.Blacklisted || place.Rank > 0 ? 0.95 : 0.7;
            var dimmed = _selected is not null && place.Country != _selected;
            if (dimmed) opacity *= 0.3;
            var pen = new Pen(new SolidColorBrush(Alpha(color, opacity)), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (Animate)
            {
                pen.DashStyle = place.Blacklisted ? new DashStyle([1.6, 2.6], -Time * 9) : new DashStyle([5 / width + 1, 6 / width + 1], -Time * 4);
                pen.DashCap = PenLineCap.Round;
            }
            var (target, front) = Project(place.Lat, place.Lon);
            var geometry = Arc(home, place, out var visible);
            if (geometry is not null) dc.DrawGeometry(null, pen, geometry);
            if (!front && Globe) continue;
            var r = place.Rank > 0 || place.Blacklisted ? 3.6 : 2.7;
            if ((target - home).Length < 10 && !Globe)
                dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.6 * (dimmed ? 0.4 : 1))), 1), target, 9, 9);
            dc.DrawEllipse(ChartShapes.Solid(Alpha(color, 0.22 * (dimmed ? 0.4 : 1))), null, target, r + 3.5, r + 3.5);
            dc.DrawEllipse(ChartShapes.Solid(Alpha(color, dimmed ? 0.45 : 1)), null, target, r, r);
            if (place.Blacklisted)
            {
                var phase = Animate ? Time * 0.7 % 1 : 0.4;
                dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(AlertColor, 1 - phase)), 1.4), target, 6 + phase * 10, 6 + phase * 10);
            }
            var label = place.Rank > 0 || place.Blacklisted || (_selected is not null && place.Country == _selected) || _zoom >= 3 && place.Total > 0;
            if (label && visible)
            {
                var text = Text(place.City ?? GeoCountries.Name(place.Country), 11,
                    ChartShapes.Solid(place.Blacklisted ? Mix(AlertColor, Ink, 0.25) : Alpha(Ink, 0.85)), place.Rank > 0 || place.Blacklisted);
                labels.Add((place, target, text));
            }
        }

        // Etichette senza sovrapposizioni (1.1.3: Amsterdam, Francoforte, Milano… finivano una sull'altra): prima le più
        // importanti, ognuna nel primo posto libero attorno al suo punto; chi non trova posto resta senza (c'è il passaggio del mouse).
        var taken = new List<Rect>();
        var homeText = Text(HomeLabel, 11, Brushes.Black, true);
        taken.Add(new Rect(home.X - 8, home.Y - 8, homeText.Width + 34, homeText.Height * 2 + 30));
        foreach (var (place, target, text) in labels.OrderByDescending(l => l.Place.Blacklisted).ThenByDescending(l => l.Place.Rank > 0)
                     .ThenByDescending(l => _selected is not null && l.Place.Country == _selected).ThenByDescending(l => l.Place.Total))
        {
            // 1.2.1: ogni nome sta su una targhetta, staccata dal puntino e unita a lui da un trattino; se attorno al
            // punto è tutto occupato (città vicine: Ashburn, Dulles, Washington) si provano posti un po' più lontani.
            var leftFirst = target.X < home.X - 4;
            var w = text.Width;
            var h = text.Height;
            var spots = new List<Point>();
            foreach (var gap in new[] { 13.0, 26.0, 40.0 })
            {
                var right = new Point(target.X + gap, target.Y - h - gap / 3);
                var left = new Point(target.X - gap - w, target.Y - h - gap / 3);
                spots.Add(leftFirst ? left : right);
                spots.Add(leftFirst ? right : left);
                spots.Add(new Point(target.X + gap, target.Y + gap / 3));
                spots.Add(new Point(target.X - gap - w, target.Y + gap / 3));
                spots.Add(new Point(target.X - w / 2, target.Y - h - gap));
                spots.Add(new Point(target.X - w / 2, target.Y + gap));
            }
            foreach (var spot in spots)
            {
                var box = Plate(text, spot);
                var guard = Rect.Inflate(box, 2, 2);
                if (taken.Any(t => t.IntersectsWith(guard))) continue;
                taken.Add(guard);
                // Trattino dal puntino al bordo più vicino della targhetta.
                var edge = new Point(Math.Clamp(target.X, box.Left, box.Right), Math.Clamp(target.Y, box.Top, box.Bottom));
                var tone = place.Blacklisted ? AlertColor : Ink;
                dc.DrawLine(ChartShapes.Pen(ChartShapes.Solid(Alpha(tone, 0.55)), 1), target, edge);
                DrawLabel(dc, text, spot, place.Blacklisted ? AlertColor : null);
                break;
            }
        }
    }

    /// <summary>Linea da questo PC al luogo: curva sul piano, arco di cerchio massimo sollevato sul globo.</summary>
    private StreamGeometry? Arc(Point home, MapPlace place, out bool visible)
    {
        visible = true;
        if (!Globe)
        {
            var (target, _) = Project(place.Lat, place.Lon);
            var d = (target - home).Length;
            if (d < 10) return null;
            var mid = new Point((home.X + target.X) / 2, (home.Y + target.Y) / 2 - Math.Min(110 * Math.Sqrt(_zoom), d * 0.3));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(home, false, false);
                ctx.QuadraticBezierTo(mid, target, true, false);
            }
            g.Freeze();
            return g;
        }
        var km = MapProjection.DistanceKm(Home.Lat, Home.Lon, place.Lat, place.Lon);
        if (km < 60) return null;
        var segments = Math.Clamp((int)(km / 250), 8, 64);
        var lift = Math.Min(0.22, km / 20000 * 0.5);
        var stream = new StreamGeometry();
        var started = false;
        var i = 0;
        var lastFront = false;
        using (var ctx = stream.Open())
        {
            foreach (var (lat, lon) in MapProjection.GreatCircle(Home.Lat, Home.Lon, place.Lat, place.Lon, segments))
            {
                var t = (double)i++ / segments;
                var (x, y, front) = MapProjection.Globe(lat, lon, _lat0, _lon0);
                var k = 1 + lift * Math.Sin(Math.PI * t);
                // Sollevato, un punto appena dietro il bordo resta visibile: conta come davanti se sporge dal disco.
                var visibleNow = front || (x * x + y * y) * k * k > 1;
                var p = new Point(GlobeCenter.X + x * k * GlobeRadius, GlobeCenter.Y + y * k * GlobeRadius);
                if (visibleNow && (!started || !lastFront)) { ctx.BeginFigure(p, false, false); started = true; }
                else if (visibleNow) ctx.LineTo(p, true, false);
                lastFront = visibleNow;
            }
        }
        visible = lastFront;
        stream.Freeze();
        return started ? stream : null;
    }

    private void DrawHome(DrawingContext dc)
    {
        var (p, front) = Project(Home.Lat, Home.Lon);
        if (!front) return;
        dc.DrawEllipse(ChartShapes.Solid(Alpha(HomeColor, 0.20)), null, p, 15, 15);
        dc.DrawEllipse(Brushes.White, ChartShapes.Pen(ChartShapes.Solid(HomeColor), 2.5), p, 5, 5);
        var text = Text(HomeLabel, 11, ChartShapes.Solid(Mix(HomeColor, Ink, 0.35)), true);
        DrawLabel(dc, text, new Point(p.X + 14, p.Y + 6), HomeColor);
        if (_homeLocal <= 0) return;
        dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(LocalColor, 0.85)), 1.6), p, 10, 10);
        var local = Text(L.T("world-map-scene.at-home", _homeLocal), 10.5, ChartShapes.Solid(Mix(LocalColor, Ink, 0.3)), true);
        DrawLabel(dc, local, new Point(p.X + 14, p.Y + 6 + text.Height + PlatePadY * 2 + 3), LocalColor);
    }

    private void DrawHover(DrawingContext dc)
    {
        if (_hover is not { } place || _dragging) return;
        var (p, front) = Project(place.Lat, place.Lon);
        if (!front) return;
        var lines = new List<(string Text, double Size, Color Color, bool Bold)>
        {
            (place.Label, 13, place.Blacklisted ? Mix(AlertColor, Ink, 0.2) : place.Rank > 0 ? Mix(TopColor, Ink, 0.2) : Ink, true),
            ($"{L.N("world-map-scene.connection", place.Connections)} · {L.N("world-map-scene.address", place.Flows.Select(f => f.Address).Distinct().Count())}", 11.5, Alpha(Ink, 0.7), false),
            ($"↓ {ByteFormat.Format(place.Received)}   ↑ {ByteFormat.Format(place.Sent)}", 11.5, Ink, false),
        };
        if (place.TopPrograms() is { Count: > 0 } programs) lines.Add((string.Join(", ", programs), 11.5, Alpha(Ink, 0.7), false));
        var lists = place.Flows.SelectMany(f => f.Lists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (lists.Count > 0) lines.Add((L.T("world-map-scene.blacklisted-by", string.Join(", ", lists)), 11.5, Mix(AlertColor, Ink, 0.2), true));
        lines.Add((L.T("world-map-scene.click-list-countrys-connections"), 10.5, Alpha(Ink, 0.5), false));
        var texts = lines.Select(l => Text(l.Text, l.Size, ChartShapes.Solid(l.Color), l.Bold)).ToList();
        var bw = texts.Max(t => t.Width) + 24;
        var bh = texts.Sum(t => t.Height + 2) + 16;
        var x = p.X + 16;
        var y = p.Y - bh / 2;
        if (x + bw > ActualWidth - 4) x = p.X - 16 - bw;
        y = Math.Clamp(y, 4, Math.Max(4, ActualHeight - bh - 4));
        var edge = place.Blacklisted ? AlertColor : place.Rank > 0 ? TopColor : TrafficColor;
        dc.DrawRoundedRectangle(ChartShapes.Solid(Alpha(ThemeManager.Current.Page, 0.92)), ChartShapes.Pen(ChartShapes.Solid(Alpha(edge, 0.6)), 1),
            new Rect(x, y, bw, bh), 10, 10);
        var ty = y + 8;
        foreach (var t in texts)
        {
            dc.DrawText(t, new Point(x + 12, ty));
            ty += t.Height + 2;
        }
    }

    private const double PlatePadX = 6, PlatePadY = 2.5;

    /// <summary>Il rettangolo della targhetta di una scritta messa in <paramref name="at"/>.</summary>
    private static Rect Plate(FormattedText text, Point at) =>
        new(at.X - PlatePadX, at.Y - PlatePadY, text.Width + PlatePadX * 2, text.Height + PlatePadY * 2);

    /// <summary>
    /// Scritta sulla mappa su una targhetta piena del colore dello sfondo, con un bordo sottile (1.2.1): con il solo alone
    /// attorno alle lettere (1.1.4) i nomi sopra i puntini e le linee si leggevano ancora male. Il carattere resta della stessa misura.
    /// </summary>
    private void DrawLabel(DrawingContext dc, FormattedText text, Point at, Color? edge = null)
    {
        var dark = ThemeManager.Current.Dark;
        if (_plateFill is null || _plateDark != dark)
        {
            _plateDark = dark;
            _plateFill = new SolidColorBrush(Alpha(dark ? Color.FromRgb(6, 10, 22) : Colors.White, 0.94));
            _plateFill.Freeze();
            _platePen = new Pen(new SolidColorBrush(Alpha(dark ? Colors.White : Colors.Black, 0.28)), 1);
            _platePen.Freeze();
        }
        var pen = edge is { } c ? ChartShapes.Pen(ChartShapes.Solid(Alpha(c, 0.8)), 1) : _platePen;
        dc.DrawRoundedRectangle(_plateFill, pen, Plate(text, at), 5, 5);
        dc.DrawText(text, at);
    }

    private Brush? _plateFill;
    private Pen? _platePen;
    private bool _plateDark;

    private FormattedText Text(string text, double size, Brush brush, bool bold)
    {
        var key = $"{size}|{bold}|{((SolidColorBrush)brush).Color}|{text}";
        if (_texts.TryGetValue(key, out var cached)) return cached;
        if (_texts.Count > 200) { _texts.Clear(); }
        return _texts[key] = ChartText.Make(this, text, size, brush, bold);
    }

    protected override void ThemeChanged()
    {
        _texts.Clear();
        _tintVersion++;
    }

    // ================= Mouse =================

    private MapPlace? HitPlace(Point at)
    {
        MapPlace? best = null;
        var bestDistance = 12.0;
        foreach (var place in _summary.Places)
        {
            var (p, front) = Project(place.Lat, place.Lon);
            if (!front) continue;
            var d = (p - at).Length;
            if (d < bestDistance) { bestDistance = d; best = place; }
        }
        return best;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        SetZoom(_zoom * (e.Delta > 0 ? 1.25 : 0.8), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        _dragging = true;
        _dragMoved = false;
        _dragStart = _lastMouse = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_dragging)
        {
            var delta = at - _lastMouse;
            _lastMouse = at;
            if ((at - _dragStart).Length > 4) _dragMoved = true;
            if (!_dragMoved) return;
            Cursor = Cursors.SizeAll;
            if (Globe)
            {
                var degPerPx = 180 / (Math.PI * GlobeRadius);
                _lon0 = ((_lon0 - delta.X * degPerPx + 540) % 360) - 180;
                _lat0 = Math.Clamp(_lat0 + delta.Y * degPerPx, -75, 75);
            }
            else
            {
                _offset += delta;
                ClampOffset();
            }
            InvalidateVisual();
            return;
        }
        var hit = HitPlace(at);
        if (hit != _hover || hit is not null && (at - _hoverAt).Length > 2)
        {
            _hover = hit;
            _hoverAt = at;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Hand;
        if (_dragMoved)
        {
            InvalidateVisual(); // rifà i puntini nella posizione nuova
            return;
        }
        var at = e.GetPosition(this);
        if (HitPlace(at) is { } place)
        {
            PlaceClicked?.Invoke(place);
            return;
        }
        var country = Unproject(at) is { } ll ? WorldDots.CountryAt(ll.Lat, ll.Lon) : null;
        CountryClicked?.Invoke(country);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover is null) return;
        _hover = null;
        InvalidateVisual();
    }
}
