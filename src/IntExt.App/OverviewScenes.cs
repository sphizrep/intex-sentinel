using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Sensors;

namespace IntExt.App;

/// <summary>
/// Base delle scene animate della Panoramica. Per consumare poco: ridisegna 25 volte al secondo solo mentre la
/// scena è a schermo, 8 volte se la finestra non è in primo piano, e si ferma del tutto quando la pagina è
/// nascosta, la finestra è ridotta a icona o l'utente ha messo in pausa.
/// </summary>
public abstract class AnimatedScene : FrameworkElement
{
    private readonly DispatcherTimer _timer = UiScope.Track(new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) });
    private readonly Stopwatch _clock = new();
    private bool _paused;
    private int _tick;

    /// <summary>Secondi di animazione trascorsi (fermi durante la pausa).</summary>
    protected double Time { get; private set; }

    /// <summary>Secondi passati dall'ultimo fotogramma disegnato.</summary>
    protected double Delta { get; private set; }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; Sync(); InvalidateVisual(); }
    }

    protected AnimatedScene()
    {
        _timer.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Sync();
        Unloaded += (_, _) => { _timer.Stop(); AlarmVignette.Report(this, false); PowerState.Changed -= OnPower; Accessibility.Changed -= OnPower; };
        Loaded += (_, _) =>
        {
            PowerState.Changed -= OnPower; PowerState.Changed += OnPower;
            Accessibility.Changed -= OnPower; Accessibility.Changed += OnPower;
            Sync();
        };
        ThemeManager.Changed += () => { ThemeChanged(); InvalidateVisual(); };
    }

    protected virtual void ThemeChanged() { }

    private void OnPower() => Dispatcher.BeginInvoke(() => { Sync(); InvalidateVisual(); });

    /// <summary>
    /// Ferma solo perché il PC va a batteria (1.1.0): con Animazioni «Complete» la scena continua anche a batteria,
    /// con «Segui Windows» si ferma e lo dice con una piccola nota.
    /// </summary>
    protected bool BatteryHeld => !_paused && PowerState.OnBattery && Accessibility.PausesOnBattery;

    protected sealed override void OnRender(DrawingContext dc)
    {
        RenderScene(dc);
        if (BatteryHeld && ActualWidth >= 160 && ActualHeight >= 60) DrawBatteryNote(dc);
    }

    /// <summary>Disegno della scena (al posto di OnRender, che aggiunge sopra la nota della batteria).</summary>
    protected abstract void RenderScene(DrawingContext dc);

    private void DrawBatteryNote(DrawingContext dc)
    {
        var theme = ThemeManager.Current;
        var text = ChartText.Make(this, L.T("overview-scenes.paused-on-battery-to-keep-it"),
            11, ChartText.Foreground(this));
        text.MaxTextWidth = Math.Max(80, ActualWidth - 36);
        var w = text.Width + 20;
        var h = text.Height + 10;
        var rect = new Rect(8, Math.Max(2, ActualHeight - h - 8), w, h);
        dc.DrawRoundedRectangle(ChartShapes.Solid(Alpha(theme.Page, 0.88)), ChartShapes.Pen(ChartShapes.Solid(theme.Stroke), 1), rect, 8, 8);
        dc.DrawText(text, new Point(rect.X + 10, rect.Y + 5));
    }

    /// <summary>
    /// Allarme in corso. Mentre la scena è a schermo accende la sfumatura rossa su tutta la finestra
    /// (<see cref="AlarmVignette"/>); la scena colora di rosso solo i propri elementi.
    /// </summary>
    public bool Alarm
    {
        get => _alarm;
        set { if (_alarm == value) return; _alarm = value; Sync(); InvalidateVisual(); }
    }
    private bool _alarm;

    private void Sync()
    {
        AlarmVignette.Report(this, _alarm && IsVisible && IsLoaded);
        // A batteria l'animazione si ferma da sola (portatili, 0.23.0), salvo Animazioni «Complete» (1.1.0);
        // la scena resta disegnata, solo ferma, con la nota della batteria.
        var run = IsVisible && IsLoaded && !_paused && !BatteryHeld;
        if (run == _timer.IsEnabled) return;
        if (run) { _clock.Restart(); _timer.Start(); }
        else _timer.Stop();
    }

    private void Step()
    {
        var window = Window.GetWindow(this);
        if (window is null || window.WindowState == WindowState.Minimized) { _clock.Restart(); return; }
        if (!window.IsActive && ++_tick % 3 != 0) return;
        Delta = Math.Min(0.5, _clock.Elapsed.TotalSeconds);
        _clock.Restart();
        Time += Delta;
        InvalidateVisual();
    }

    protected static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    protected static Color Alpha(Color c, double alpha) => Color.FromArgb((byte)(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    protected static Brush Radial(Color inner, Color outer, Point origin)
    {
        var b = new RadialGradientBrush(inner, outer) { Center = origin, GradientOrigin = origin, RadiusX = 0.75, RadiusY = 0.75 };
        b.Freeze();
        return b;
    }

    /// <summary>Etichetta su fondo scuro arrotondato, centrata su <paramref name="x"/> e tenuta dentro la scena.</summary>
    protected void Pill(DrawingContext dc, FormattedText text, double x, double y, Brush back, Pen edge)
    {
        var w = text.Width + 20;
        var h = text.Height + 10;
        var left = Math.Clamp(x - w / 2, 2, Math.Max(2, ActualWidth - w - 2));
        var top = Math.Clamp(y, 2, Math.Max(2, ActualHeight - h - 2));
        dc.DrawRoundedRectangle(back, edge, new Rect(left, top, w, h), 8, 8);
        dc.DrawText(text, new Point(left + 10, top + 5));
    }
}

/// <summary>
/// Colori della Mappa delle connessioni (prima erano del globo con le orbite della vecchia Rete · Panoramica, ritirato nella 0.23.0).
/// </summary>
internal static class MapColors
{
    public static Color HeavyColor => ThemeManager.ColorOf(Metric.Cpu);
    public static Color AlertColor => UiParts.AlertColor;
    public static Color WireColor => Color.FromRgb(0x4A, 0x9E, 0xFF);
}

/// <summary>Componenti della scheda madre disegnata in Sistema · Panoramica.</summary>
public enum BoardPart { Cpu, Memory, Disk }

/// <summary>
/// Sistema · Panoramica: il PC in vista esplosa e isometrica, nello stesso stile del pianeta della Rete. I pezzi sono
/// vetro luminoso semitrasparente che fluttua a strati sopra un disco di puntini: scheda madre, processore con il
/// dissipatore sollevato, banchi di RAM sopra gli slot, scheda video sfilata in avanti, SSD e alimentatore di lato.
/// I flussi sulla scheda corrono verso il processore più veloci con il carico, la ventola gira con i giri letti, la RAM
/// si riempie con l'uso e il componente più impegnato si accende di ambra. Di rosso si accende solo il pezzo che ha un
/// allarme dei sensori in corso (<see cref="Alarms"/>): un disco caldo colora il disco, non la RAM che lavora di più.
/// Per consumare poco, ogni pezzo è un disegno congelato fatto una volta (e rifatto solo al cambio di tema o di
/// evidenza); a ogni fotogramma si spostano i pezzi e si ridisegnano solo flussi, pale, riempimento della RAM e scritte.
/// </summary>
public sealed class BoardScene : AnimatedScene
{
    private const double W = 900, H = 720, OX = 470, OY = 290;
    private static readonly double Cs = Math.Cos(Math.PI / 6), Sn = Math.Sin(Math.PI / 6);

    /// <summary>Punto isometrico: x verso destra-giù, y verso sinistra-giù, z in alto.</summary>
    private static Point P(double x, double y, double z) => new(OX + (x - y) * Cs, OY + (x + y) * Sn - z);

    private static readonly Point[][] Flows =
    [
        [P(330, 120, 75), P(250, 120, 75), P(250, 105, 75), P(145, 105, 75)],
        [P(60, 220, 75), P(60, 140, 75), P(110, 140, 75), P(145, 105, 75)],
        [P(300, 240, 75), P(180, 240, 75), P(180, 140, 75)],
    ];
    private static readonly Geometry[] FlowShapes = Flows.Select(Polyline).ToArray();
    private static readonly (double X, double Y, double Z, double R, double Phase)[] Particles = BuildParticles();

    private enum Part { Floor, Psu, Ssd, Board, Gpu, Chip, Cooler, Ram }
    private static readonly double[] Phases = [0, 1.1, 2.3, 0.4, 3.0, 1.7, 2.6, 0.9];
    private readonly Dictionary<Part, Drawing> _parts = [];
    private readonly Dictionary<string, FormattedText> _texts = [];
    private string _look = "";
    private double _fan, _gpuFan, _psuFan, _flow;
    private Color _cool, _amber, _blue, _grey, _red;

    /// <summary>Carichi da 0 a 100: CPU, memoria, disco (attività).</summary>
    public double Cpu { get; set; }
    public double Memory { get; set; }
    public double Disk { get; set; }

    /// <summary>Utilizzo della scheda video più usata (0-100), null se Windows non la espone: fa girare le sue ventole.</summary>
    public double? Gpu { get; set; }

    public bool HasData { get; set; }

    public string CpuDetail { get; set; } = "";
    public string MemoryDetail { get; set; } = "";
    public string DiskTitle { get; set; } = L.T("overview-scenes.disk");
    public string DiskDetail { get; set; } = "";
    public string NetDetail { get; set; } = "";
    public string GpuTitle { get; set; } = "GPU";
    public string GpuDetail { get; set; } = "";
    public string FanText { get; set; } = L.T("overview-scenes.fan");

    /// <summary>Giri al minuto della ventola più veloce, se i sensori la leggono.</summary>
    public double? FanRpm { get; set; }

    /// <summary>Consumo stimato in watt (vedi SystemView.PowerNote); null se i sensori non lo leggono.</summary>
    public double? PowerWatts { get; set; }

    /// <summary>Seconda riga dell'etichetta dell'alimentatore (es. media del periodo).</summary>
    public string PowerDetail { get; set; } = "";

    /// <summary>Portatile (1.1.1): al posto dell'alimentatore si disegna la batteria, piena quanto la carica.</summary>
    public bool BatteryMode { get; set; }

    /// <summary>Carica della batteria (0-100), null se non letta.</summary>
    public double? BatteryPercent { get; set; }

    /// <summary>Alimentatore collegato: la batteria pulsa come se si riempisse.</summary>
    public bool BatteryCharging { get; set; }

    /// <summary>Seconda riga dell'etichetta della batteria (stato, tempo rimasto, salute).</summary>
    public string BatteryDetail { get; set; } = "";

    /// <summary>Il componente con il carico più alto in questo momento.</summary>
    public BoardPart Busiest => Memory >= Cpu && Memory >= Disk ? BoardPart.Memory : Cpu >= Disk ? BoardPart.Cpu : BoardPart.Disk;

    /// <summary>Pezzi con un allarme dei sensori in corso: solo questi diventano rossi, e lo restano finché l'allarme dura.</summary>
    public AlarmParts Alarms
    {
        get => _alarms;
        set { if (_alarms == value) return; _alarms = value; InvalidateVisual(); }
    }
    private AlarmParts _alarms;

    private bool InAlarm(AlarmParts parts) => (_alarms & parts) != 0;

    /// <summary>Rosso se il pezzo ha un allarme in corso, ambra se è il più impegnato, altrimenti il suo colore.</summary>
    private Color Tone(AlarmParts part, bool busiest, Color normal) => InAlarm(part) ? _red : busiest ? _amber : normal;

    /// <summary>Tutto ciò da cui dipende l'aspetto dei pezzi fermi: finché non cambia, i disegni congelati restano quelli.</summary>
    private string LookOf(BoardPart? hot) => $"{ThemeManager.Current.Page}|{hot}|{_alarms}|{PowerWatts is not null}|{BatteryMode}";

    public void Refresh() => InvalidateVisual();

    protected override void ThemeChanged()
    {
        _look = "";
        _texts.Clear();
    }

    protected override void RenderScene(DrawingContext dc)
    {
        if (ActualWidth < 40 || ActualHeight < 40) return;
        var busiest = Busiest;
        var hot = HasData ? busiest : (BoardPart?)null;
        if (LookOf(hot) != _look) BuildParts(hot);

        var k = Math.Min(ActualWidth / W, ActualHeight / H);
        dc.PushTransform(new TranslateTransform((ActualWidth - W * k) / 2, (ActualHeight - H * k) / 2));
        dc.PushTransform(new ScaleTransform(k, k));

        double Bob(Part part) => Paused ? 0 : 3 * Math.Sin(Time * 0.8 + Phases[(int)part]);
        void Draw(Part part)
        {
            var y = Bob(part);
            if (y != 0) dc.PushTransform(new TranslateTransform(0, y));
            dc.DrawDrawing(_parts[part]);
            if (y != 0) dc.Pop();
        }

        Draw(Part.Floor);
        Draw(Part.Psu);
        if (BatteryMode)
        {
            dc.PushTransform(new TranslateTransform(0, Bob(Part.Psu)));
            BatteryLevel(dc);
            dc.Pop();
        }
        // Ventola dell'alimentatore: gira più veloce quando il PC consuma di più.
        else if (PowerWatts is { } watts)
        {
            _psuFan += Delta * (0.8 + Math.Clamp(watts / 80, 0, 8));
            dc.PushTransform(new TranslateTransform(0, Bob(Part.Psu)));
            Blades(dc, 480, 240, 65.5, 24, _psuFan, _cool, 0.5);
            dc.Pop();
        }
        Draw(Part.Ssd);
        Draw(Part.Board);

        // Flussi sulla scheda madre: impulsi che corrono verso il processore, più veloci con più carico.
        var boardBob = Bob(Part.Board);
        dc.PushTransform(new TranslateTransform(0, boardBob));
        _flow = (_flow + Delta * (6 + 40 * Math.Clamp(Cpu / 100, 0, 1))) % 9;
        Color[] flowColors = [_amber, _cool, Tone(AlarmParts.Disk, hot == BoardPart.Disk, _cool)];
        for (var i = 0; i < FlowShapes.Length; i++)
        {
            var glowPen = new Pen(ChartShapes.Solid(Alpha(flowColors[i], 0.15)), 5);
            dc.DrawGeometry(null, glowPen, FlowShapes[i]);
            if (!HasData) continue;
            var pen = new Pen(ChartShapes.Solid(flowColors[i]), 1.8) { DashStyle = new DashStyle([1.2, 4], -_flow / 1.8), DashCap = PenLineCap.Round };
            dc.DrawGeometry(null, pen, FlowShapes[i]);
        }
        // Spia del disco: lampeggia con l'attività.
        if (Disk >= 1 && Math.Sin(Time * (6 + Disk / 4)) > 0)
            dc.DrawEllipse(ChartShapes.Solid(UiParts.GoodColor), null, P(-15, 345, 38), 3, 3);
        dc.Pop();

        Draw(Part.Gpu);
        // Ventole della scheda video.
        _gpuFan += Delta * (Gpu is { } g ? 0.8 + g / 100 * 6 : 2.4);
        dc.PushTransform(new TranslateTransform(0, Bob(Part.Gpu)));
        var gpuColor = InAlarm(AlarmParts.Gpu) ? _red : _blue;
        Blades(dc, 100, 322, 98, 12, _gpuFan, gpuColor, 0.45);
        Blades(dc, 150, 322, 98, 12, _gpuFan + 0.5, gpuColor, 0.45);
        dc.Pop();

        Draw(Part.Chip);
        ChipLogo(dc, Bob(Part.Chip));
        Draw(Part.Ram);
        // Riempimento della RAM: quattro banchi che salgono con l'uso.
        dc.PushTransform(new TranslateTransform(0, Bob(Part.Ram)));
        if (HasData)
        {
            double[] shift = [6, 2, -2, -6];
            for (var i = 0; i < 4; i++)
            {
                var level = Math.Clamp((Memory + shift[i]) / 100, 0.04, 1);
                var breath = 0.45 + 0.15 * Math.Sin(Time * 2 - i * 0.6);
                Glass(dc, 221 + i * 16, 61, 160, 5, 128, 34 * level, _amber, breath, 0.9);
            }
        }
        dc.Pop();

        Draw(Part.Cooler);
        // Ventola del processore: gira con i giri letti dai sensori, o con il carico se non ci sono.
        _fan += Delta * (FanRpm is { } rpm ? Math.Clamp(rpm / 240, 0, 12) : 1 + Cpu / 20);
        dc.PushTransform(new TranslateTransform(0, Bob(Part.Cooler)));
        var coolerColor = Tone(AlarmParts.Cpu | AlarmParts.Fans, hot == BoardPart.Cpu, _cool);
        Blades(dc, 145, 105, 263, 26, _fan, coolerColor, 0.6);
        dc.Pop();

        // Particelle che galleggiano intorno ai pezzi.
        foreach (var (x, y, z, r, phase) in Particles)
        {
            var at = P(x, y, z + 8 * Math.Sin(Time * 0.5 + phase));
            var alpha = 0.15 + 0.25 * (0.5 + 0.5 * Math.Sin(Time * 0.9 + phase * 2));
            dc.DrawEllipse(ChartShapes.Solid(Alpha(phase > 3 ? _blue : _cool, alpha)), null, at, r, r);
        }

        // Etichette a pillola, come sul pianeta.
        if (HasData)
        {
            // Il pezzo in allarme dice anche perché è rosso; «più impegnato» resta al componente che lavora di più.
            var Hot = L.T("overview-scenes.high-temperature");
            var cpuTitle = $"CPU {Cpu:0}%" + (InAlarm(AlarmParts.Cpu) ? Hot
                : InAlarm(AlarmParts.Fans) ? L.T("overview-scenes.fan-alarm")
                : hot == BoardPart.Cpu ? L.T("overview-scenes.busiest") : "");
            var cpuSub = string.Join(" · ", new[] { CpuDetail, FanRpm is null ? "" : FanText }.Where(t => t.Length > 0));
            Pill(dc, P(175, 105, 268), Bob(Part.Cooler), 60, -50, cpuTitle, cpuSub, coolerColor);
            Pill(dc, P(268, 60, 196), Bob(Part.Ram), 70, -40, $"RAM {Memory:0}%" + (hot == BoardPart.Memory ? L.T("overview-scenes.busiest-2") : ""), MemoryDetail, _amber);
            // Il fumetto della scheda video sta a sinistra, sul pavimento libero davanti alla scheda: a destra, con un nome
            // lungo, finiva sopra la batteria (o l'alimentatore).
            Pill(dc, P(310, 330, 86), Bob(Part.Gpu), -30, 50, GpuTitle + (InAlarm(AlarmParts.Gpu) ? Hot : ""), GpuDetail, gpuColor);
            Pill(dc, P(-30, 340, 38), Bob(Part.Ssd), 10, 70,
                DiskTitle + (InAlarm(AlarmParts.Disk) ? Hot : hot == BoardPart.Disk ? L.T("overview-scenes.busiest") : ""), DiskDetail,
                Tone(AlarmParts.Disk, hot == BoardPart.Disk, _cool));
            Pill(dc, P(360, 140, 75), boardBob, 50, -20, L.T("overview-scenes.network"), NetDetail, _cool);
            if (BatteryMode)
                Pill(dc, P(500, 270, 34), Bob(Part.Psu), 40, 40, BatteryPercent is { } pct ? L.T("overview-scenes.battery", pct) : L.T("overview-scenes.battery-2"), BatteryDetail, BatteryColor());
            else if (PowerWatts is { } w)
                Pill(dc, P(510, 270, 40), Bob(Part.Psu), 40, 40, L.T("overview-scenes.power-supply-w", w), PowerDetail, _cool);
        }

        dc.Pop();
        dc.Pop();
    }

    /// <summary>Colore della batteria: verde, ambra sotto il 30%, rossa sotto il 15% (solo a batteria).</summary>
    private Color BatteryColor() => BatteryPercent is not { } p ? _grey
        : !BatteryCharging && p <= 15 ? _red : !BatteryCharging && p <= 30 ? _amber : UiParts.GoodColor;

    /// <summary>Livello della batteria: un blocco di vetro pieno quanto la carica; in carica una luce scorre verso il polo.</summary>
    private void BatteryLevel(DrawingContext dc)
    {
        if (BatteryPercent is not { } pct) return;
        var level = Math.Clamp(pct / 100, 0.03, 1);
        var c = BatteryColor();
        var breath = BatteryCharging ? 0.35 + 0.15 * Math.Sin(Time * 2.4) : 0.4;
        Glass(dc, 424, 211, 13, 112 * level, 58, 18, c, breath, 0.9);
        if (!BatteryCharging || Paused) return;
        var x = 424 + (Time * 40 % 112);
        dc.DrawEllipse(ChartShapes.Solid(Alpha(c, 0.8)), null, P(x, 240, 32), 2.5, 2.5);
    }

    /// <summary>Disegna una volta i pezzi fermi (vetro, puntini, contorni): ognuno diventa un disegno congelato.</summary>
    private void BuildParts(BoardPart? hot)
    {
        var theme = ThemeManager.Current;
        _cool = ThemeManager.ColorOf(Metric.Cpu);
        _amber = UiParts.WarnColor;
        _red = UiParts.AlertColor;
        _blue = Color.FromRgb(0x4A, 0x9E, 0xFF);
        _grey = Mix(theme.Dark ? Colors.White : Colors.Black, theme.Page, 0.45);
        var random = new Random(3);

        Drawing Make(Action<DrawingContext> paint)
        {
            var group = new DrawingGroup();
            using (var dc = group.Open()) paint(dc);
            group.Freeze();
            return group;
        }

        _parts[Part.Floor] = Make(dc =>
        {
            var center = P(200, 150, 0);
            var halo = new RadialGradientBrush(Alpha(_cool, theme.Dark ? 0.16 : 0.10), Alpha(_cool, 0));
            halo.Freeze();
            dc.DrawEllipse(halo, null, center, 400, 220);
            var dot = theme.Dark ? Colors.White : Colors.Black;
            var levels = Enumerable.Range(1, 4).Select(i => ChartShapes.Solid(Alpha(Mix(dot, _cool, 0.4), 0.06 * i))).ToArray();
            for (var i = 0; i < 30; i++)
                for (var j = 0; j < 24; j++)
                {
                    double x = -40 + i * 17, y = -40 + j * 17;
                    if (Math.Pow((x - 200) / 290, 2) + Math.Pow((y - 150) / 230, 2) >= 1) continue;
                    dc.DrawEllipse(levels[random.Next(4)], null, P(x, y, 0), 0.9, 0.9);
                }
        });
        _parts[Part.Psu] = Make(dc =>
        {
            if (BatteryMode)
            {
                // Batteria del portatile (1.1.1): pacco piatto di vetro con il polo sul lato; il livello si disegna a ogni fotogramma.
                Glow(dc, P(480, 240, 10), 95, 44, _cool, false);
                Glass(dc, 420, 205, 10, 120, 70, 24, _cool, 0.10);
                Glass(dc, 540, 228, 16, 10, 24, 12, _cool, 0.18);
                for (var i = 1; i < 4; i++)
                    dc.DrawLine(ChartShapes.Pen(ChartShapes.Solid(Alpha(_cool, 0.35)), 0.8), P(420 + i * 30, 205, 34), P(420 + i * 30, 275, 34));
                return;
            }
            // Alimentatore: grigio se il consumo non si legge, altrimenti acceso come gli altri pezzi, con la griglia della ventola.
            if (PowerWatts is null)
            {
                Glass(dc, 430, 200, 10, 100, 80, 55, _grey, 0.10);
                return;
            }
            Glow(dc, P(480, 240, 10), 90, 46, _cool, false);
            Glass(dc, 430, 200, 10, 100, 80, 55, _cool, 0.12);
            Dots(dc, 430, 200, 65, 100, 80, 10, _cool, 0.35, random);
            Ring(dc, 480, 240, 65.5, 30, ChartShapes.Pen(ChartShapes.Solid(Alpha(_cool, 0.6)), 1.2), ChartShapes.Solid(Alpha(theme.Page, 0.35)));
            Ring(dc, 480, 240, 65.5, 6, ChartShapes.Pen(ChartShapes.Solid(Alpha(_cool, 0.7)), 1), null);
        });
        _parts[Part.Ssd] = Make(dc =>
        {
            var c = Tone(AlarmParts.Disk, hot == BoardPart.Disk, _cool);
            Glow(dc, P(-15, 328, 34), 70, 34, c, hot == BoardPart.Disk || InAlarm(AlarmParts.Disk));
            Glass(dc, -60, 300, 30, 90, 56, 8, c, 0.14);
            Dots(dc, -60, 300, 38, 90, 56, 9, c, 0.6, random);
        });
        _parts[Part.Board] = Make(dc =>
        {
            var c = InAlarm(AlarmParts.Board) ? _red : _cool;
            Glass(dc, 40, 30, 70, 320, 220, 5, c, 0.10);
            Dots(dc, 40, 30, 75, 320, 220, 16, c, 0.45, random);
            Ring(dc, 145, 105, 75, 34, ChartShapes.Pen(ChartShapes.Solid(Alpha(c, 0.5)), 1.2), null);
            var slot = ChartShapes.Pen(ChartShapes.Solid(Alpha(_amber, 0.5)), 1);
            for (var i = 0; i < 4; i++)
                dc.DrawGeometry(null, slot, Polygon([P(220 + i * 16, 60, 75), P(227 + i * 16, 60, 75), P(227 + i * 16, 190, 75), P(220 + i * 16, 190, 75)]));
            // Linee guida verso i pezzi staccati.
            Guide(dc, P(145, 105, 80), P(145, 105, 178), _cool);
            Guide(dc, P(145, 105, 190), P(145, 105, 224), _cool);
            for (var i = 0; i < 4; i++) Guide(dc, P(224 + i * 16, 125, 76), P(224 + i * 16, 125, 158), _amber);
            Guide(dc, P(180, 216, 75), P(180, 300, 75), _blue);
        });
        _parts[Part.Gpu] = Make(dc =>
        {
            var c = InAlarm(AlarmParts.Gpu) ? _red : _blue;
            Glass(dc, 40, 300, 74, 270, 44, 24, c, 0.14);
            var edge = ChartShapes.Pen(ChartShapes.Solid(Alpha(c, 0.9)), 1.2);
            Ring(dc, 100, 322, 98, 15, edge, null);
            Ring(dc, 150, 322, 98, 15, edge, null);
        });
        _parts[Part.Chip] = Make(dc =>
        {
            var c = Tone(AlarmParts.Cpu, hot == BoardPart.Cpu, _cool);
            Glow(dc, P(145, 105, 184), 80, 44, c, true);
            Glass(dc, 115, 75, 180, 60, 60, 8, c, 0.25);
            Dots(dc, 118, 78, 188, 56, 56, 8, theme.Dark ? Colors.White : c, 0.7, random);
        });
        _parts[Part.Ram] = Make(dc =>
        {
            Glow(dc, P(250, 125, 178), 110, 60, _amber, hot == BoardPart.Memory);
            for (var i = 0; i < 4; i++) Glass(dc, 220 + i * 16, 60, 160, 7, 130, 34, _amber, 0.12);
        });
        _parts[Part.Cooler] = Make(dc =>
        {
            var c = Tone(AlarmParts.Cpu | AlarmParts.Fans, hot == BoardPart.Cpu, _cool);
            Glass(dc, 110, 70, 225, 70, 70, 38, c, 0.08);
            Ring(dc, 145, 105, 263, 30, ChartShapes.Pen(ChartShapes.Solid(Alpha(c, 0.9)), 1.2), ChartShapes.Solid(Alpha(c, 0.2)));
        });
        // La stessa chiave che RenderScene confronta: con una chiave diversa (mancava la batteria) i pezzi "fatti una
        // volta" venivano rifatti a ogni fotogramma.
        _look = LookOf(hot);
    }

    /// <summary>
    /// Logo di InteX Sentinel, piccolo e luminoso, steso sulla faccia del processore (piano isometrico z = 188):
    /// un alone che respira piano e il logo sopra. Lato 24 su 60 del chip: si vede, ma non copre i puntini.
    /// </summary>
    private void ChipLogo(DrawingContext dc, double bob)
    {
        if (Brand.Logo(128) is not { } logo) return;
        const double Side = 24;
        var center = P(145, 105, 188);
        var breath = Paused ? 0.75 : 0.65 + 0.2 * Math.Sin(Time * 1.6);
        dc.PushTransform(new TranslateTransform(0, bob));
        // Alone viola-ambra del logo (non segue il colore del tema: è il marchio dell'app).
        var halo = new RadialGradientBrush(Color.FromArgb((byte)(110 * breath), 0xB2, 0x8C, 0xFF), Color.FromArgb(0, 0xB2, 0x8C, 0xFF));
        halo.Freeze();
        dc.DrawEllipse(halo, null, center, Side * 0.95, Side * 0.55);
        // Asse x del piano → (cos 30°, sin 30°), asse y → (−cos 30°, sin 30°): il logo sembra disegnato sul chip.
        dc.PushTransform(new MatrixTransform(Cs, Sn, -Cs, Sn, center.X, center.Y));
        dc.PushOpacity(0.55 + 0.45 * breath);
        dc.DrawImage(logo, new Rect(-Side / 2, -Side / 2, Side, Side));
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    /// <summary>Un pezzo di vetro: due fianchi tenui e la faccia sopra più accesa, con i bordi luminosi.</summary>
    private static void Glass(DrawingContext dc, double x, double y, double z, double w, double d, double h, Color c, double opacity, double edge = 0.55)
    {
        var top = Polygon([P(x, y, z + h), P(x + w, y, z + h), P(x + w, y + d, z + h), P(x, y + d, z + h)]);
        var left = Polygon([P(x, y + d, z), P(x + w, y + d, z), P(x + w, y + d, z + h), P(x, y + d, z + h)]);
        var right = Polygon([P(x + w, y, z), P(x + w, y + d, z), P(x + w, y + d, z + h), P(x + w, y, z + h)]);
        var line = ChartShapes.Pen(ChartShapes.Solid(Alpha(c, edge)), 1);
        dc.DrawGeometry(ChartShapes.Solid(Alpha(c, opacity * 0.6)), line, left);
        dc.DrawGeometry(ChartShapes.Solid(Alpha(c, opacity * 0.4)), line, right);
        dc.DrawGeometry(ChartShapes.Solid(Alpha(c, opacity)), ChartShapes.Pen(ChartShapes.Solid(Alpha(c, Math.Min(1, edge + 0.35))), 1.2), top);
    }

    private static void Dots(DrawingContext dc, double x, double y, double z, double w, double d, double step, Color c, double opacity, Random random)
    {
        var levels = Enumerable.Range(1, 4).Select(i => ChartShapes.Solid(Alpha(c, opacity * (0.35 + 0.65 * i / 4)))).ToArray();
        for (var i = 0; i <= w / step; i++)
            for (var j = 0; j <= d / step; j++)
                dc.DrawEllipse(levels[random.Next(4)], null, P(x + i * step, y + j * step, z), 1.1, 1.1);
    }

    /// <summary>Alone morbido sotto un pezzo: più forte se è il più impegnato.</summary>
    private static void Glow(DrawingContext dc, Point at, double rx, double ry, Color c, bool strong)
    {
        var brush = new RadialGradientBrush(Alpha(c, strong ? 0.35 : 0.12), Alpha(c, 0));
        brush.Freeze();
        dc.DrawEllipse(brush, null, at, rx, ry);
    }

    private static void Guide(DrawingContext dc, Point a, Point b, Color c)
    {
        var pen = new Pen(ChartShapes.Solid(Alpha(c, 0.55)), 1) { DashStyle = new DashStyle([2, 5], 0), DashCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawLine(pen, a, b);
    }

    /// <summary>Cerchio orizzontale (in prospettiva isometrica diventa un'ellisse).</summary>
    private static void Ring(DrawingContext dc, double cx, double cy, double z, double r, Pen pen, Brush? fill) =>
        dc.DrawGeometry(fill, pen, Polygon(Enumerable.Range(0, 48).Select(t => P(cx + r * Math.Cos(t * Math.Tau / 48), cy + r * Math.Sin(t * Math.Tau / 48), z)).ToArray()));

    /// <summary>Pale di una ventola orizzontale che gira di <paramref name="angle"/> radianti.</summary>
    private static void Blades(DrawingContext dc, double cx, double cy, double z, double r, double angle, Color c, double opacity)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
            for (var i = 0; i < 4; i++)
            {
                var a = angle + i * Math.PI / 2;
                ctx.BeginFigure(P(cx, cy, z), true, true);
                ctx.LineTo(P(cx + r * Math.Cos(a), cy + r * Math.Sin(a), z), true, false);
                ctx.LineTo(P(cx + r * 0.75 * Math.Cos(a + 0.6), cy + r * 0.75 * Math.Sin(a + 0.6), z), true, false);
            }
        g.Freeze();
        dc.DrawGeometry(ChartShapes.Solid(Alpha(c, opacity)), null, g);
    }

    private void Pill(DrawingContext dc, Point anchor, double bob, double dx, double dy, string title, string sub, Color c)
    {
        anchor.Y += bob;
        var t = Text(title, 13, ChartShapes.Primary(this), true);
        var st = sub.Length > 0 ? Text(sub, 11.5, ChartText.Foreground(this), false) : null;
        var w = Math.Max(t.Width, st?.Width ?? 0) + 24;
        var h = st is null ? t.Height + 14 : t.Height + st.Height + 16;
        var x = Math.Clamp(dx > 0 ? anchor.X + dx : anchor.X + dx - w, 2, W - w - 2);
        var y = Math.Clamp(anchor.Y + dy, 2, H - h - 2);
        var edge = ChartShapes.Pen(ChartShapes.Solid(Alpha(c, 0.6)), 1);
        dc.DrawLine(edge, anchor, new Point(dx > 0 ? x : x + w, y + h / 2));
        dc.DrawEllipse(ChartShapes.Solid(c), null, anchor, 3.5, 3.5);
        dc.DrawRoundedRectangle(ChartShapes.Solid(Alpha(ThemeManager.Current.Page, 0.88)), ChartShapes.Pen(ChartShapes.Solid(ThemeManager.Current.Stroke), 1), new Rect(x, y, w, h), 10, 10);
        dc.DrawText(t, new Point(x + 12, y + 7));
        if (st is not null) dc.DrawText(st, new Point(x + 12, y + 9 + t.Height));
    }

    /// <summary>Scritte già misurate, riusate finché non cambiano (al massimo un centinaio).</summary>
    private FormattedText Text(string text, double size, Brush brush, bool bold)
    {
        var key = $"{size}|{bold}|{text}";
        if (_texts.TryGetValue(key, out var cached)) return cached;
        if (_texts.Count > 120) _texts.Clear();
        return _texts[key] = ChartText.Make(this, text, size, brush, bold);
    }

    private static StreamGeometry Polygon(Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            ctx.PolyLineTo(points.Skip(1).ToArray(), true, false);
        }
        g.Freeze();
        return g;
    }

    private static Geometry Polyline(Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            ctx.PolyLineTo(points.Skip(1).ToArray(), true, false);
        }
        g.Freeze();
        return g;
    }

    private static (double, double, double, double, double)[] BuildParticles()
    {
        var random = new Random(7);
        return Enumerable.Range(0, 30).Select(_ => (random.NextDouble() * 460 - 40, random.NextDouble() * 340 - 20,
            20 + random.NextDouble() * 280, 0.8 + random.NextDouble(), random.NextDouble() * Math.Tau)).ToArray();
    }
}

/// <summary>
/// Scelta condivisa dalle due Panoramiche: vista dinamica (scena animata) o classica (riquadri), e pausa
/// dell'animazione. La scelta è salvata nelle preferenze e vale per Rete e Sistema insieme.
/// </summary>
internal static class OverviewMode
{
    private static readonly ScopedEvent<Action> ChangedEvent = new();
    public static event Action? Changed { add => ChangedEvent.Add(value); remove => ChangedEvent.Remove(value); }

    public static FrameworkElement Bar(UiSettings settings, string group)
    {
        var segments = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var buttons = new List<(bool Dynamic, System.Windows.Controls.RadioButton Button)>();
        foreach (var dynamic in new[] { true, false })
        {
            var button = new System.Windows.Controls.RadioButton
            {
                Content = dynamic ? L.T("overview-scenes.dynamic") : L.T("overview-scenes.classic"), GroupName = group, IsChecked = settings.OverviewDynamic == dynamic,
                ToolTip = dynamic ? L.T("overview-scenes.animated-scene") : L.T("overview-scenes.cards-with-numbers-lists-and-summaries"),
            };
            button.SetResourceReference(FrameworkElement.StyleProperty, "Segment");
            button.Checked += (_, _) =>
            {
                if (settings.OverviewDynamic == dynamic) return;
                settings.OverviewDynamic = dynamic;
                settings.Save();
                ChangedEvent.Handlers?.Invoke();
            };
            buttons.Add((dynamic, button));
            segments.Children.Add(button);
        }
        System.Windows.Controls.Button? pause = null;
        pause = UiParts.Button("", () =>
        {
            settings.OverviewAnimationPaused = !settings.OverviewAnimationPaused;
            settings.Save();
            ChangedEvent.Handlers?.Invoke();
        });
        pause.ToolTip = L.T("overview-scenes.stops-or-restarts-movement-scene");
        void Sync()
        {
            pause.Content = settings.OverviewAnimationPaused ? L.T("overview-scenes.resume-animation") : L.T("overview-scenes.pause-animation");
            pause.Visibility = settings.OverviewDynamic ? Visibility.Visible : Visibility.Collapsed;
            foreach (var (dynamic, button) in buttons) button.IsChecked = settings.OverviewDynamic == dynamic;
        }
        Changed += Sync;
        Sync();

        var bar = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10),
        };
        bar.Children.Add(UiParts.Inset(segments));
        bar.Children.Add(pause);
        return bar;
    }

    /// <summary>Titolo di sezione in maiuscoletto, come nella colonna di destra delle scene.</summary>
    public static System.Windows.Controls.TextBlock Section(string text)
    {
        var t = UiParts.Caption(text.ToUpperInvariant());
        t.Margin = new Thickness(0, 0, 0, 8);
        return t;
    }

    /// <summary>Riga senza riquadro: nome e valore, una riga di dettaglio e una barra sottile.</summary>
    /// <summary>Riga di un avviso (pallino, titolo, ora e dettaglio) nelle panoramiche.</summary>
    public static UIElement EventRow(Brush dot, DateTimeOffset time, string title, string detail, UIElement? right, string? toolTip)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(new Run(title) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new LineBreak());
        var second = new Run($"{time.ToLocalTime():dd/MM HH:mm:ss} · {detail}") { FontSize = 12 };
        second.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorSecondaryBrush");
        text.Inlines.Add(second);

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), ToolTip = toolTip };
        var mark = UiParts.Dot(dot);
        DockPanel.SetDock(mark, Dock.Left);
        row.Children.Add(mark);
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
        }
        row.Children.Add(text);
        return row;
    }

    /// <summary>
    /// Una riga dell'elenco accanto alla scena: nome, valore, una riga di dettaglio e la barra. Con <paramref name="wrap"/>
    /// il dettaglio va a capo invece di finire con «…»: per i testi che di norma non stanno in una riga (la batteria,
    /// con stato e salute; revisione della 1.3.0).
    /// </summary>
    public static UIElement Row(string name, string value, string detail, double ratio, Color color, string? toolTip = null, bool wrap = false)
    {
        var head = new System.Windows.Controls.DockPanel();
        var v = new System.Windows.Controls.TextBlock { Text = value, FontWeight = FontWeights.SemiBold, Foreground = ChartShapes.Solid(color), Margin = new Thickness(8, 0, 0, 0) };
        System.Windows.Controls.DockPanel.SetDock(v, System.Windows.Controls.Dock.Right);
        head.Children.Add(v);
        head.Children.Add(new System.Windows.Controls.TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = UiParts.Caption(detail, wrap);
        sub.Margin = new Thickness(0, 3, 0, 6);
        var bar = new MiniBar { Value = Math.Clamp(ratio, 0, 1), Maximum = 1, Fill = ChartShapes.Solid(color), Height = 3 };
        var line = new System.Windows.Controls.Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 10, 0, 10), ToolTip = toolTip };
        line.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "AppGridBrush");
        var stack = new System.Windows.Controls.StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(sub);
        stack.Children.Add(bar);
        line.Child = stack;
        return line;
    }
}

/// <summary>
/// Sfumatura rossa d'allarme su tutta la finestra: trasparente al centro, più intensa verso i bordi dello schermo,
/// senza contorni. La accendono le scene della Panoramica in allarme mentre sono a schermo; pulsa piano con
/// un'animazione di opacità (nessun ridisegno).
/// </summary>
public sealed class AlarmVignette : FrameworkElement
{
    private static readonly HashSet<object> Active = [];
    private static event Action? Changed;

    private static readonly Brush Fill = Build();

    public AlarmVignette()
    {
        Visibility = Visibility.Collapsed;
        Loaded += (_, _) => { Changed += Update; Update(); };
        Unloaded += (_, _) => Changed -= Update;
    }

    /// <summary>Una scena dice se in questo momento vuole l'allarme a schermo.</summary>
    public static void Report(object owner, bool on)
    {
        if (on ? Active.Add(owner) : Active.Remove(owner)) Changed?.Invoke();
        if (on) UiScope.OnEnd(() => Active.Remove(owner)); // la scena chiusa con la dashboard non resta nell'elenco
    }

    private void Update()
    {
        var on = Active.Count > 0;
        if (on == IsVisible) return;
        Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on)
            BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.55, 1, TimeSpan.FromSeconds(1.4))
            {
                AutoReverse = true,
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = new System.Windows.Media.Animation.SineEase(),
            });
        else BeginAnimation(OpacityProperty, null);
    }

    private static RadialGradientBrush Build()
    {
        var red = UiParts.AlertColor;
        Color A(double a) => Color.FromArgb((byte)(255 * a), red.R, red.G, red.B);
        // Ellisse che tocca i quattro lati della finestra; oltre (gli angoli) resta il colore dell'ultimo stop.
        var brush = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5), GradientOrigin = new Point(0.5, 0.5), RadiusX = 0.62, RadiusY = 0.62,
            GradientStops =
            {
                new GradientStop(A(0), 0),
                new GradientStop(A(0), 0.45),
                new GradientStop(A(0.05), 0.65),
                new GradientStop(A(0.13), 0.85),
                new GradientStop(A(0.2), 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Fill, null, new Rect(0, 0, ActualWidth, ActualHeight));
}
