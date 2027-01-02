using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using IntExt.Core;
using IntExt.Core.Disks;

namespace IntExt.App;

/// <summary>
/// Sistema · Dischi · Mappa: i dischi come nuclei, le partizioni come sfere collegate, le cartelle dentro i volumi. Si
/// trascinano le sfere per disporle, si trascina lo sfondo per spostare la vista, la rotellina ingrandisce, il doppio clic
/// entra. È tutto un disegno solo: ogni fotogramma ridisegna poche decine di figure.
/// </summary>
/// <remarks>
/// Consumi: alla frequenza dello schermo solo mentre qualcosa si muove davvero (vista, trascinamento, evidenza); da ferma
/// resta il galleggiare lento, a 25 disegni al secondo (8 se la finestra non è in primo piano). Con le animazioni ridotte,
/// e a batteria salvo Animazioni «Complete», il galleggiare non c'è e a mappa ferma non si disegna niente.
/// </remarks>
internal sealed class DiskMapScene : FrameworkElement
{
    private const double CalmZoom = 8;   // oltre, le sfere dei dischi e la loro onda non sono più a schermo
    private const double FreeZoom = 2.2; // oltre, si è dentro un volume: si sposta solo la vista
    private const double MinZoom = 0.15, MaxZoom = 200_000;

    private readonly DispatcherTimer _slow = UiScope.Track(new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) });
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<DiskMapItem> _disks = new();
    private readonly List<(DiskMapItem Item, Point At, double Radius)> _hits = new();
    private TimeSpan _last;
    private double _time;
    private int _tick;
    private bool _fast;

    private double _x, _y, _zoom = 1;          // vista di adesso
    private double _toX, _toY, _toZoom = 1;    // vista verso cui si va
    private Vector _slide;                     // slancio dopo un trascinamento dello sfondo
    private bool _homeWanted = true;           // «Vedi tutto»: segue la finestra e i dischi che arrivano

    private DiskMapItem? _selected, _hover, _open;

    public DiskMapScene()
    {
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null; // il fuoco si vede sulla sfera scelta e sul bordo della mappa
        Cursor = Cursors.Arrow;
        _slow.Tick += (_, _) =>
        {
            if (Window.GetWindow(this) is not { } window || window.WindowState == WindowState.Minimized) return;
            if (!window.IsActive && ++_tick % 3 != 0) return;
            Frame();
        };
        IsVisibleChanged += (_, _) => Wake();
        Loaded += (_, _) =>
        {
            PowerState.Changed -= OnChanged; PowerState.Changed += OnChanged;
            Accessibility.Changed -= OnChanged; Accessibility.Changed += OnChanged;
            Wake();
        };
        Unloaded += (_, _) =>
        {
            PowerState.Changed -= OnChanged;
            Accessibility.Changed -= OnChanged;
            _slow.Stop();
            Fast(false);
        };
        ThemeManager.Changed += () => { _texts.Clear(); Repaint(); };
        SizeChanged += (_, _) => { if (_homeWanted) AimHome(); Wake(); };
        IsKeyboardFocusedChanged += (_, _) => Wake();
    }

    private void OnChanged() => Dispatcher.BeginInvoke(() => { _texts.Clear(); Repaint(); });

    // ---------------- Quello che la pagina legge e chiede ----------------

    private string _style = DiskMapStyles.Spheres;

    /// <summary>Come si disegna la mappa (<see cref="DiskMapStyles"/>). Cambiando fra il grafo e le mattonelle la vista torna su tutto.</summary>
    public string Look
    {
        get => _style;
        set
        {
            value = DiskMapStyles.Normalize(value);
            if (value == _style) return;
            var regroup = (value == DiskMapStyles.Tiles) != Tiles;
            _style = value;
            if (regroup) { Release(); Home(); }
            Repaint();
        }
    }

    private bool Tiles => _style == DiskMapStyles.Tiles;
    private bool Rings => _style == DiskMapStyles.Rings;
    private bool Crystals => _style == DiskMapStyles.Crystals;

    /// <summary>I bordi della mappa sfumano nella pagina per questo tratto: niente finisce con un taglio dritto.</summary>
    private const double Fade = 30;

    /// <summary>Dentro un cristallo il contenuto si stringe: un esagono è più stretto del cerchio che lo contiene.</summary>
    private double Inner => Crystals ? 0.84 : 1;

    /// <summary>Spazio coperto a destra dal riquadro dei dettagli: la vista si centra nel resto.</summary>
    public double RightInset { get; set; }

    public IReadOnlyList<DiskMapItem> Disks => _disks;

    public DiskMapItem? Selected => _selected;

    /// <summary>Il volume o la cartella in cui si è entrati (null = si vedono tutti i dischi).</summary>
    public DiskMapItem? Open => _open;

    public event Action? SelectionChanged;
    public event Action? OpenChanged;

    /// <summary>Doppio clic o Invio su una sfera.</summary>
    public event Action<DiskMapItem>? Entered;

    /// <summary>L'utente ha spostato un disco o una sfera: da salvare.</summary>
    public event Action<DiskMapItem>? Moved;

    /// <summary>Una cartella trascinata è stata lasciata sopra un volume o una cartella che può riceverla.</summary>
    public event Action<DiskMapItem, DiskMapItem>? Dropped;

    /// <summary>Chi decide se la seconda sfera può ricevere la prima; senza, non si lascia niente da nessuna parte.</summary>
    public Func<DiskMapItem, DiskMapItem, bool>? CanDrop { get; set; }

    /// <summary>I posti scelti a mano per le cartelle, dentro chi le contiene (raggio 1): valgono più dell'ordine calcolato.</summary>
    public Dictionary<string, Point> FolderPlaces { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rimette le cartelle di una sfera nei posti scelti a mano, senza farle uscire dal bordo.</summary>
    private void Replace(DiskMapItem parent)
    {
        var placed = new HashSet<DiskMapItem>();
        foreach (var c in parent.Children)
            if (FolderPlaces.TryGetValue(c.Key, out var at))
            {
                (c.X, c.Y) = Within(at, c.Radius);
                placed.Add(c);
            }
        if (placed.Count > 0) MakeRoom(parent, placed);
    }

    /// <summary>
    /// Le cartelle che si sovrappongono a quelle ferme (messe a mano) si scostano quanto basta, senza uscire dal bordo.
    /// Se lo spazio non basta, la sovrapposizione che resta è la più piccola possibile.
    /// </summary>
    private static void MakeRoom(DiskMapItem parent, HashSet<DiskMapItem> still)
    {
        const double gap = 0.012;
        var all = parent.Children;
        for (var round = 0; round < 80; round++)
        {
            var moved = false;
            for (var i = 0; i < all.Count; i++)
                for (var j = i + 1; j < all.Count; j++)
                {
                    DiskMapItem a = all[i], b = all[j];
                    bool fa = still.Contains(a), fb = still.Contains(b);
                    if (fa && fb) continue;
                    double dx = b.X - a.X, dy = b.Y - a.Y, far = Math.Sqrt(dx * dx + dy * dy), need = a.Radius + b.Radius + gap;
                    if (far >= need) continue;
                    // Una sopra l'altra, stesso centro: si sceglie un verso che dipende da loro, sempre lo stesso.
                    if (far < 1e-6) (dx, dy, far) = (Math.Cos(i * 2.4 + j), Math.Sin(i * 2.4 + j), 1);
                    double push = (need - far) * 0.5, ux = dx / far, uy = dy / far;
                    double ta = fa ? 0 : fb ? 2 : 1, tb = fb ? 0 : fa ? 2 : 1;
                    (a.X, a.Y) = Within(new Point(a.X - ux * push * ta, a.Y - uy * push * ta), a.Radius);
                    (b.X, b.Y) = Within(new Point(b.X + ux * push * tb, b.Y + uy * push * tb), b.Radius);
                    moved = true;
                }
            if (!moved) break;
        }
    }

    private static (double X, double Y) Within(Point at, double radius)
    {
        var far = Math.Max(0, 1 - radius);
        var length = Math.Sqrt(at.X * at.X + at.Y * at.Y);
        return length <= far || length == 0 ? (at.X, at.Y) : (at.X / length * far, at.Y / length * far);
    }

    public void Select(DiskMapItem? item)
    {
        if (item is null || item == _selected) return;
        _selected = item;
        var said = L.T("disk-map-scene.disk-map", item.Name, ByteFormat.Format(item.Size));
        AutomationProperties.SetName(this, said);
        SelectionChanged?.Invoke();
        Wake();
    }

    /// <summary>Tutte le sfere, dal disco alle cartelle già lette.</summary>
    public IEnumerable<DiskMapItem> All()
    {
        IEnumerable<DiskMapItem> Walk(DiskMapItem i) => i.Children.SelectMany(Walk).Prepend(i);
        return _disks.SelectMany(Walk);
    }

    // ---------------- Dati ----------------

    /// <summary>
    /// Mostra questi dischi. Chi c'era già non si muove e cresce o cala alla sua misura; uno nuovo compare, uno tolto
    /// rimpicciolisce e sparisce. <paramref name="offsets"/>: sfere spostate a mano, rispetto al loro disco.
    /// </summary>
    public void SetDisks(IReadOnlyList<MapDisk> disks, IReadOnlyDictionary<string, MapPoint> places, IReadOnlyDictionary<string, MapPoint> offsets)
    {
        var index = 0;
        var before = _disks.Where(d => !d.Leaving).Select(d => d.Key).ToList();
        foreach (var data in disks)
        {
            var disk = _disks.FirstOrDefault(d => d.Key == data.Key);
            if (disk is null) _disks.Add(disk = new DiskMapItem { Key = data.Key, Name = "" });
            disk.Leaving = false;
            disk.Disk = data;
            disk.Name = DiskMapText.NameOf(data.Disk);
            disk.Size = data.Disk.SizeBytes;
            disk.Radius = data.Radius;
            disk.Color = DiskColor(index++);
            if (disk != _held) (disk.X, disk.Y) = (places[data.Key].X, places[data.Key].Y);

            disk.Children.RemoveAll(c => data.Parts.All(p => p.Key != c.Key));
            var big = 0;
            foreach (var part in data.Parts)
            {
                var item = disk.Children.FirstOrDefault(c => c.Key == part.Key);
                if (item is null) disk.Children.Add(item = new DiskMapItem { Key = part.Key, Parent = disk, Name = "" });
                item.Part = part;
                item.Name = DiskMapText.NameOf(part.Partition);
                item.Size = part.Partition.SizeBytes;
                item.Radius = part.Radius;
                item.Color = PartColor(part, disk.Color, part.Small || part.Partition.Kind == PartitionKind.Unallocated ? 0 : big++);
                foreach (var folder in All(item)) folder.Color = item.Color;
                if (item == _held) continue;
                var at = offsets.GetValueOrDefault(part.Key, part.Home);
                (item.X, item.Y) = (at.X, at.Y);
            }
        }
        foreach (var gone in _disks.Where(d => disks.All(m => m.Key != d.Key))) gone.Leaving = true;
        if (_selected is { } s && !Present(s)) Select(_disks.FirstOrDefault(d => !d.Leaving));
        if (_open is { } o && !Present(o)) Home();
        // La vista si allarga solo se i dischi sono cambiati: rileggere gli stessi non deve muoverla sotto il mouse.
        else if (_homeWanted && !before.ToHashSet().SetEquals(disks.Select(d => d.Key))) AimHome();
        Wake();

        static IEnumerable<DiskMapItem> All(DiskMapItem i) => i.Children.SelectMany(c => All(c).Prepend(c));
    }

    /// <summary>La voce del servizio per i file che stanno direttamente nella cartella, troppo lunga per una sfera.</summary>

    /// <summary>Le cartelle dentro un volume o una cartella: quelle già a schermo si spostano piano nel posto nuovo.</summary>
    public void SetFolders(DiskMapItem parent, IReadOnlyList<FolderEntryDto> folders, int count = 0)
    {
        var shown = DiskMap.Biggest(folders);
        // L'elenco arriva tagliato alle cartelle più grandi: il conto vero, se c'è, lo dà l'analisi.
        parent.FoldersInside = Math.Max(count, folders.Count(f => f.Name != FolderEntryDto.FilesHere));
        parent.FilesInside = folders.FirstOrDefault(f => f.Name == FolderEntryDto.FilesHere)?.Files ?? 0;
        var capacity = parent.Volume == parent ? parent.Part!.Partition.TotalBytes ?? parent.Size : parent.Size;
        var pack = DiskMap.Pack(shown.Select(f => f.Bytes).ToList(), capacity);
        var before = parent.Children.ToDictionary(c => c.Folder!.Name);
        parent.Children.Clear();
        for (var i = 0; i < shown.Count; i++)
        {
            var f = shown[i];
            if (!before.TryGetValue(f.Name, out var item))
            {
                var path = parent.Path.Length == 0 ? f.Name : parent.Path + "\\" + f.Name;
                item = new DiskMapItem { Key = parent.Volume!.Key + "|" + path, Parent = parent, Path = path, Name = f.Name == FolderEntryDto.FilesHere ? L.T("disk-map-scene.loose-files") : f.Name };
            }
            item.Folder = f;
            item.Size = f.Bytes;
            item.Color = parent.Color;
            (item.X, item.Y, item.Radius) = (pack[i].At.X, pack[i].At.Y, pack[i].Radius);
            parent.Children.Add(item);
        }
        Replace(parent);
        if (_selected is { } s && !Present(s)) Select(parent);
        Wake();
    }

    /// <summary>Aggiunge subito una cartella appena creata, vuota, e la sceglie: l'analisi non la conosce ancora.</summary>
    public DiskMapItem? AddFolder(DiskMapItem parent, string name, long bytes = 0, long files = 0)
    {
        if (parent.IsDisk || parent.Volume is not { } volume) return null;
        if (parent.Children.FirstOrDefault(c => string.Equals(c.Folder?.Name, name, StringComparison.OrdinalIgnoreCase)) is { } there) { Select(there); return there; }
        var path = parent.Path.Length == 0 ? name : parent.Path + "\\" + name;
        var item = new DiskMapItem { Key = volume.Key + "|" + path, Parent = parent, Path = path, Name = name, Folder = new FolderEntryDto(name, bytes, files), Size = bytes, Color = parent.Color };
        parent.Children.Add(item);
        // Le sfere si stringono per farle posto; quelle già a schermo si spostano piano.
        var capacity = volume == parent ? parent.Part!.Partition.TotalBytes ?? parent.Size : parent.Size;
        var pack = DiskMap.Pack(parent.Children.Select(c => c.Size).ToList(), capacity);
        for (var i = 0; i < parent.Children.Count; i++) (parent.Children[i].X, parent.Children[i].Y, parent.Children[i].Radius) = (pack[i].At.X, pack[i].At.Y, pack[i].Radius);
        parent.FoldersInside = (parent.FoldersInside ?? 0) + 1;
        Replace(parent);
        Select(item);
        Wake();
        return item;
    }

    /// <summary>Toglie una cartella dalla mappa (è stata eliminata): la scelta passa a chi la conteneva.</summary>
    public void Remove(DiskMapItem item)
    {
        if (item.Parent is not { } parent || !parent.Children.Remove(item)) return;
        if (parent.FoldersInside is > 0 and var n) parent.FoldersInside = n - 1;
        if (_selected is { } s && !Present(s)) Select(parent);
        if (_hover is { } h && !Present(h)) _hover = null;
        Wake();
    }

    private bool Present(DiskMapItem item)
    {
        for (var i = item; ; i = i.Parent)
        {
            if (i.Parent is null) return _disks.Contains(i) && !i.Leaving;
            if (!i.Parent.Children.Contains(i)) return false;
        }
    }

    // ---------------- Colori ----------------

    private static Color DiskColor(int index) => ThemeManager.ColorOf((index % 6) switch
    {
        0 => Metric.Cpu, 1 => Metric.Disk, 2 => Metric.Gpu, 3 => Metric.Download, 4 => Metric.Memory, _ => Metric.Upload,
    });

    private static Color PartColor(MapPart part, Color disk, int index) => part.Partition.Kind switch
    {
        PartitionKind.Efi => Color.FromRgb(0x2E, 0xC4, 0xB6),
        PartitionKind.Recovery => Color.FromRgb(0x35, 0xC4, 0x8D),
        PartitionKind.Reserved or PartitionKind.Unallocated => Color.FromRgb(0x93, 0xA0, 0xB5),
        // Il primo volume ha il colore del suo disco, gli altri gli stanno vicini.
        _ => part.Small ? Color.FromRgb(0x93, 0xA0, 0xB5) : Turn(disk, index * 38),
    };

    /// <summary>Lo stesso colore con la tinta girata di qualche grado.</summary>
    private static Color Turn(Color c, double degrees)
    {
        if (degrees == 0) return c;
        double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180), k = (1 - cos) / 3, q = Math.Sqrt(1 / 3.0) * sin;
        byte Channel(double a, double b, double d) => (byte)Math.Clamp(a * (cos + k) + b * (k - q) + d * (k + q), 0, 255);
        return Color.FromRgb(Channel(c.R, c.G, c.B), Channel(c.G, c.B, c.R), Channel(c.B, c.R, c.G));
    }

    // ---------------- Vista ----------------

    private Point Middle => new(Math.Max(120, ActualWidth - RightInset) / 2, ActualHeight / 2);

    private void Aim(double x, double y, double zoom)
    {
        _slide = default;
        _toZoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        (_toX, _toY) = (Middle.X - x * _toZoom, Middle.Y - y * _toZoom);
    }

    private void AimHome()
    {
        var present = _disks.Where(d => !d.Leaving).ToList();
        if (present.Count == 0 || ActualWidth < 40) return;
        var all = new Rect(new Point(present[0].X, present[0].Y), new Size(0, 0));
        if (Tiles)
        {
            var boxes = TileDisks();
            all = new Rect(boxes[0].Box.X, boxes[0].Box.Y, boxes[0].Box.Width, boxes[0].Box.Height);
            foreach (var (_, b) in boxes) all.Union(new Rect(b.X, b.Y, b.Width, b.Height));
        }
        else foreach (var d in present)
        {
            all.Union(Around(d.X, d.Y, d.Radius + 12));
            foreach (var p in d.Children) all.Union(Around(d.X + p.X, d.Y + p.Y, p.IsSmall ? 34 : p.Radius + 12));
        }
        const double edge = 22 + Fade;
        var zoom = Math.Min((2 * Middle.X - 2 * edge) / all.Width, (ActualHeight - 2 * edge) / all.Height);
        Aim(all.X + all.Width / 2, all.Y + all.Height / 2, Math.Min(zoom, 1.25));

        static Rect Around(double x, double y, double r) => new(x - r, y - r, 2 * r, 2 * r);
    }

    /// <summary>«Vedi tutto».</summary>
    public void Home()
    {
        _homeWanted = true;
        AimHome();
        Wake();
    }

    public void ZoomBy(double factor) => ZoomBy(factor, Middle);

    private void ZoomBy(double factor, Point around)
    {
        _homeWanted = false;
        _slide = default;
        var zoom = Math.Clamp(_toZoom * factor, MinZoom, MaxZoom);
        var q = zoom / _toZoom;
        (_toX, _toY, _toZoom) = (around.X - (around.X - _toX) * q, around.Y - (around.Y - _toY) * q, zoom);
        Wake();
    }

    /// <summary>Porta la vista dentro una sfera, fino a leggerne il contenuto.</summary>
    public void Enter(DiskMapItem item)
    {
        Select(item);
        _homeWanted = false;
        if (Tiles)
        {
            if (TileBox(item) is { Width: > 0, Height: > 0 } box)
                Aim(box.X + box.Width / 2, box.Y + box.Height / 2, 0.86 * Math.Min((2 * Middle.X - 2 * Fade) / box.Width, (ActualHeight - 2 * Fade) / box.Height));
            Wake();
            return;
        }
        var (x, y, r) = Rest(item);
        var room = Math.Min(2 * Middle.X, ActualHeight);
        Aim(x, y, (item.IsDisk ? room * 0.24 : item.IsSmall ? room * 0.1 : room * 0.42) / r);
        Wake();
    }

    // ---------------- Per la prova con le foto ----------------

    internal double SelfTestZoom => _zoom;

    /// <summary>Porta subito la vista dove sta andando e la ridisegna.</summary>
    internal void SelfTestSettle()
    {
        (_x, _y, _zoom) = (_toX, _toY, _toZoom);
        InvalidateVisual();
    }

    /// <summary>Quante volte la mappa è stata ridisegnata.</summary>
    internal int SelfTestRenders { get; private set; }

    /// <summary>
    /// Porta subito la vista sul bordo destro di una sfera (o mattonella), ingrandita <paramref name="times"/> volte rispetto a
    /// quando la si apre: è il caso più pesante, perché i bordi di tutte quelle che la contengono attraversano la vista.
    /// </summary>
    internal void SelfTestLook(DiskMapItem item, double times)
    {
        _homeWanted = false;
        double room = Math.Min(2 * Middle.X, ActualHeight), x, y, r;
        if (Tiles)
        {
            if (TileBox(item) is not { Width: > 0, Height: > 0 } box) return;
            (x, y, r) = (box.X + box.Width, box.Y + box.Height / 2, Math.Min(box.Width, box.Height) / 2);
        }
        else
        {
            (x, y, r) = Rest(item);
            x += r;
        }
        Aim(x, y, room * 0.42 / r * times);
        (_x, _y, _zoom) = (_toX, _toY, _toZoom);
        InvalidateVisual();
    }

    /// <summary>Dove starà una sfera quando il movimento è finito, nelle unità della mappa.</summary>
    private (double X, double Y, double R) Rest(DiskMapItem i)
    {
        if (i.IsDisk) return (i.X, i.Y, i.Radius);
        var up = Rest(i.Parent!);
        return i.IsPart ? (up.X + i.X, up.Y + i.Y, i.Radius) : (up.X + i.X * up.R * Inner, up.Y + i.Y * up.R * Inner, i.Radius * up.R * Inner);
    }

    // ---------------- Movimento ----------------

    private static bool Still => Accessibility.ReducedMotion;

    private static bool Drifts => !Still && !(PowerState.OnBattery && Accessibility.PausesOnBattery);

    /// <summary>Qualcosa è cambiato: si torna alla frequenza dello schermo finché non è tutto fermo.</summary>
    private void Wake()
    {
        if (!IsVisible || !IsLoaded) { _slow.Stop(); Fast(false); return; }
        Fast(true);
    }

    private void Repaint()
    {
        Wake();
        InvalidateVisual();
    }

    private void Fast(bool on)
    {
        if (on == _fast) return;
        _fast = on;
        if (on) { _slow.Stop(); _last = _clock.Elapsed; CompositionTarget.Rendering += OnRendering; }
        else CompositionTarget.Rendering -= OnRendering;
    }

    private TimeSpan _rendered;

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!IsVisible) { Fast(false); return; }
        if (e is RenderingEventArgs { RenderingTime: var at })
        {
            if (at == _rendered) return; // WPF può chiamare più volte per lo stesso fotogramma
            _rendered = at;
        }
        Frame();
    }

    private void Frame()
    {
        var now = _clock.Elapsed;
        var passed = Math.Min(0.12, (now - _last).TotalSeconds);
        _last = now;
        var busy = false;
        // Passi corti: le molle restano stabili anche quando i fotogrammi sono radi.
        var steps = Math.Clamp((int)Math.Ceiling(passed / 0.012), 1, 6);
        for (var i = 0; i < steps; i++) busy = Step(passed / steps);
        _disks.RemoveAll(d => d.Leaving && d.AtRadius < 1);
        InvalidateVisual();
        if (busy) { Fast(true); return; }
        Fast(false);
        // Da dentro un volume niente galleggia più: la mappa ferma non si ridisegna.
        if (Drifts && !Tiles && IsVisible && _zoom < CalmZoom) { if (!_slow.IsEnabled) _slow.Start(); }
        else _slow.Stop();
    }

    /// <summary>Un passo del movimento; true finché c'è qualcosa in moto oltre al galleggiare.</summary>
    private bool Step(double dt)
    {
        _time += dt;
        var ease = Still ? 1 : 1 - Math.Exp(-dt * 9);
        _toX += _slide.X * dt;
        _toY += _slide.Y * dt;
        _slide *= Math.Exp(-dt * 5);
        if (_slide.Length < 4) _slide = default;
        _x += (_toX - _x) * ease;
        _y += (_toY - _y) * ease;
        _zoom += (_toZoom - _zoom) * ease;
        var busy = _held is not null || _slide.Length > 0 || Math.Abs(_toX - _x) + Math.Abs(_toY - _y) > 0.4 || Math.Abs(_toZoom / _zoom - 1) > 0.001;

        var drift = Drifts && _zoom < FreeZoom ? 3.0 : 0;
        for (var i = 0; i < _disks.Count; i++)
        {
            var d = _disks[i];
            var target = d.Leaving ? 0 : d.Radius;
            if (!d.Placed) (d.AtX, d.AtY, d.AtRadius, d.Placed) = (d.X, d.Y, Still ? target : target * 0.3, true);
            var q = d == _held ? 1 : Math.Min(1, ease * 1.4);
            d.AtX += (d.X - d.AtX) * q;
            d.AtY += (d.Y - d.AtY) * q;
            busy |= Grow(d, target, ease) | Math.Abs(d.X - d.AtX) + Math.Abs(d.Y - d.AtY) > 0.2 | Light(d, dt);
            for (var j = 0; j < d.Children.Count; j++)
            {
                var p = d.Children[j];
                var phase = i * 2 + j * 1.7;
                var tx = d.AtX + p.X + drift * Math.Sin(_time * 0.55 + phase);
                var ty = d.AtY + p.Y + drift * Math.Cos(_time * 0.47 + phase * 1.3);
                if (!p.Placed) (p.AtX, p.AtY, p.AtRadius, p.Placed) = (tx, ty, Still ? p.Radius : 0, true);
                busy |= Grow(p, d.Leaving ? 0 : p.Radius, ease) | Light(p, dt) | Folders(p, dt, ease);
                if (Still || p == _held)
                {
                    (p.AtX, p.AtY, p.SpeedX, p.SpeedY) = (tx, ty, 0, 0);
                    continue;
                }
                var pull = p.IsSmall ? 140 : 95;
                p.SpeedX += ((tx - p.AtX) * pull - p.SpeedX * 13) * dt;
                p.SpeedY += ((ty - p.AtY) * pull - p.SpeedY * 13) * dt;
                p.AtX += p.SpeedX * dt;
                p.AtY += p.SpeedY * dt;
                busy |= Math.Abs(p.SpeedX) + Math.Abs(p.SpeedY) > 8;
            }
        }
        if (_zoom < FreeZoom) Push();
        return busy;
    }

    private static bool Grow(DiskMapItem i, double target, double ease)
    {
        i.AtRadius += (target - i.AtRadius) * ease;
        return Math.Abs(target - i.AtRadius) > target * 0.002 + 0.01;
    }

    private bool Light(DiskMapItem i, double dt)
    {
        var want = i == _selected || i == _drop ? 1 : i == _hover ? 0.55 : 0;
        i.Glow = Still ? want : i.Glow + (want - i.Glow) * (1 - Math.Exp(-dt * 12));
        return Math.Abs(want - i.Glow) > 0.01;
    }

    private bool Folders(DiskMapItem parent, double dt, double ease)
    {
        var busy = false;
        foreach (var f in parent.Children)
        {
            if (!f.Placed) (f.AtX, f.AtY, f.AtRadius, f.Placed) = (f.X, f.Y, Still ? f.Radius : 0, true);
            f.AtX += (f.X - f.AtX) * ease;
            f.AtY += (f.Y - f.AtY) * ease;
            f.AtRadius += (f.Radius - f.AtRadius) * ease;
            busy |= Math.Abs(f.X - f.AtX) + Math.Abs(f.Y - f.AtY) + Math.Abs(f.Radius - f.AtRadius) > 0.002 | Light(f, dt) | Folders(f, dt, ease);
        }
        return busy;
    }

    /// <summary>Le sfere non si coprono: una che ne tocca un'altra, o un disco, viene spinta di lato.</summary>
    private void Push()
    {
        foreach (var disk in _disks)
            foreach (var p in disk.Children)
            {
                if (p == _held) continue;
                foreach (var other in _disks)
                {
                    Apart(p, other, 0.5);
                    foreach (var q in other.Children)
                        if (q != p) Apart(p, q, q == _held ? 0.5 : 0.25);
                }
            }

        static void Apart(DiskMapItem p, DiskMapItem other, double share)
        {
            double dx = p.AtX - other.AtX, dy = p.AtY - other.AtY;
            var q = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            var over = p.AtRadius + other.AtRadius + 6 - q;
            if (over <= 0) return;
            p.AtX += dx / q * over * share;
            p.AtY += dy / q * over * share;
        }
    }

    // ---------------- Mouse e tastiera ----------------

    private DiskMapItem? _held, _pressed;

    /// <summary>La cartella che si sta trascinando, quanto è grande a schermo, e la sfera sotto il mouse che può riceverla.</summary>
    private DiskMapItem? _carried, _drop;
    private double _carriedRadius;
    private Size _carriedBox;

    /// <summary>
    /// Una cartella si prende e si porta via solo da dentro un volume, e solo se è piccola rispetto alla vista: da lontano
    /// chi la tocca sposta il suo volume, come sempre, e quelle grandi spostano la vista.
    /// </summary>
    private bool Carries(DiskMapItem? item, Point at)
    {
        if (item is not { IsFolder: true, Folder.IsFilesHere: false }) return false;
        if (!Tiles && _zoom <= FreeZoom) return false;
        double room = Math.Min(ActualWidth, ActualHeight);
        if (Tiles)
        {
            var hit = _tileHits.LastOrDefault(t => t.Item == item);
            if (hit.Item is null || hit.Box.Width > 0.6 * ActualWidth && hit.Box.Height > 0.6 * ActualHeight) return false;
            _carriedBox = hit.Box.Size;
            return true;
        }
        var ball = _hits.LastOrDefault(t => t.Item == item);
        if (ball.Item is null || ball.Radius > 0.3 * room) return false;
        _carriedRadius = ball.Radius;
        return true;
    }

    /// <summary>Trascinando da qui si prende una sfera (un disco, un volume o una cartella) invece di muovere la vista.</summary>
    private bool Takes(DiskMapItem item, Point at) => Carries(item, at) || !Tiles && _zoom <= FreeZoom;

    private static bool Under(DiskMapItem item, DiskMapItem root)
    {
        for (var i = item; i is not null; i = i.Parent) if (i == root) return true;
        return false;
    }

    /// <summary>La sfera più interna sotto il mouse, esclusa quella trascinata con ciò che contiene, se può riceverla.</summary>
    private DiskMapItem? DropAt(Point p, DiskMapItem carried)
    {
        DiskMapItem? found = null;
        if (Tiles)
        {
            for (var i = _tileHits.Count - 1; i >= 0 && found is null; i--)
                if (_tileHits[i].Box.Contains(p) && !Under(_tileHits[i].Item, carried)) found = _tileHits[i].Item;
        }
        else
            for (var i = _hits.Count - 1; i >= 0 && found is null; i--)
                if ((p - _hits[i].At).Length <= _hits[i].Radius && !Under(_hits[i].Item, carried)) found = _hits[i].Item;
        return found is { IsDisk: false } && CanDrop?.Invoke(carried, found) == true ? found : null;
    }

    /// <summary>Lasciata nel vuoto, la cartella resta dove è stata messa dentro chi la contiene; i file non si toccano.</summary>
    private void PlaceAt(DiskMapItem carried, Point p)
    {
        if (Tiles || carried.Parent is not { } parent) return;
        var up = _hits.LastOrDefault(t => t.Item == parent);
        if (up.Item is null || up.Radius < 1) return;
        var (x, y) = Within(new Point((p.X - up.At.X) / (up.Radius * Inner), (p.Y - up.At.Y) / (up.Radius * Inner)), carried.Radius);
        (carried.X, carried.Y) = (x, y);
        FolderPlaces[carried.Key] = new Point(x, y);
        // Le vicine le fanno posto; quelle già messe a mano che si sono dovute scostare tengono il posto nuovo.
        MakeRoom(parent, [carried]);
        foreach (var c in parent.Children.Where(c => c != carried && FolderPlaces.ContainsKey(c.Key)))
        {
            FolderPlaces[c.Key] = new Point(c.X, c.Y);
            Moved?.Invoke(c);
        }
        Moved?.Invoke(carried);
    }

    /// <summary>
    /// Per le foto: prende una cartella e la porta sopra la prima sorella che può riceverla, senza lasciarla.
    /// Dice su quale si è fermata.
    /// </summary>
    internal string SelfTestCarry(DiskMapItem item)
    {
        var from = Tiles ? _tileHits.LastOrDefault(t => t.Item == item) is { Item: not null } t ? new Point(t.Box.X + t.Box.Width / 2, t.Box.Y + t.Box.Height / 2) : default(Point?)
            : _hits.LastOrDefault(b => b.Item == item) is { Item: not null } b ? b.At : null;
        if (from is not { } start || !Carries(item, start)) return "NON SI PRENDE";
        foreach (var other in item.Parent!.Children.Where(c => c != item))
        {
            var to = Tiles ? _tileHits.LastOrDefault(x => x.Item == other) is { Item: not null } x ? new Point(x.Box.X + x.Box.Width / 2, x.Box.Y + x.Box.Height / 2) : default(Point?)
                : _hits.LastOrDefault(y => y.Item == other) is { Item: not null } y ? y.At : null;
            if (to is not { } end || DropAt(end, item) != other) continue;
            (_carried, _drop, _lastAt) = (item, other, end + new Vector(14, 10));
            Wake();
            return other.Name;
        }
        return "NESSUNA DESTINAZIONE";
    }

    /// <summary>Per le foto: lascia la cartella presa. Sopra la destinazione chiede lo spostamento, altrimenti la posa lì.</summary>
    internal void SelfTestLetGo(bool onTarget)
    {
        var (carried, drop, at) = (_carried, _drop, _lastAt);
        (_carried, _drop) = (null, null);
        if (carried is null) return;
        if (onTarget && drop is not null) Dropped?.Invoke(carried, drop);
        else PlaceAt(carried, at);
        Wake();
    }

    /// <summary>L'ombra della cartella trascinata, sopra tutto il resto.</summary>
    private void DrawCarried(DrawingContext dc)
    {
        if (_carried is not { } item) return;
        var pen = ChartShapes.Pen(ChartShapes.Solid(Alpha(item.Color, 0.9)), 1.6, dashed: true);
        var fill = ChartShapes.Solid(Alpha(item.Color, 0.22));
        double below;
        if (Tiles)
        {
            double w = Math.Clamp(_carriedBox.Width, 40, 220), h = Math.Clamp(_carriedBox.Height, 28, 160);
            dc.DrawRoundedRectangle(fill, pen, new Rect(_lastAt.X - w / 2, _lastAt.Y - h / 2, w, h), 4, 4);
            below = h / 2;
        }
        else
        {
            var r = Math.Max(10, _carriedRadius);
            dc.DrawEllipse(fill, pen, _lastAt, r, r);
            below = r;
        }
        var ink = ThemeManager.Current.Dark ? Color.FromRgb(0xF3, 0xF6, 0xFB) : Color.FromRgb(0x15, 0x19, 0x20);
        Write(dc, Short(item.Name, 12, true, 220, 4), _lastAt.X, _lastAt.Y + below + 4, 12, true, ink);
    }

    /// <summary>Il fuoco è arrivato dalla tastiera: solo allora si disegna la cornice della mappa.</summary>
    private bool _byKeys;

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        _byKeys = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        base.OnGotKeyboardFocus(e);
    }

    private bool _down, _moved;
    private Point _downAt, _lastAt;
    private double _heldX, _heldY;
    private TimeSpan _lastMove;

    private DiskMapItem? HitAt(Point p)
    {
        if (Tiles)
        {
            for (var i = _tileHits.Count - 1; i >= 0; i--)
                if (_tileHits[i].Box.Contains(p)) return _tileHits[i].Item;
            return null;
        }
        for (var i = _hits.Count - 1; i >= 0; i--)
            if ((p - _hits[i].At).Length <= Math.Max(12, _hits[i].Radius)) return _hits[i].Item;
        return null;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hit) => new PointHitTestResult(this, hit.HitPoint);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _byKeys = false;
        Focus();
        var at = e.GetPosition(this);
        var hit = HitAt(at);
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            Release();
            if (hit is not null) Entered?.Invoke(hit);
            return;
        }
        (_down, _moved, _downAt, _lastAt, _pressed) = (true, false, at, at, hit);
        (_toX, _toY, _toZoom, _slide) = (_x, _y, _zoom, default); // il clic ferma la vista dov'è
        CaptureMouse();
        Wake();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (!_down)
        {
            var hover = HitAt(at);
            // Il puntatore dice che cosa farà un trascinamento: le quattro frecce dove si prende una sfera, la mano dove
            // la sfera si può solo scegliere e trascinando si muove la vista.
            Cursor = hover is null ? Cursors.Arrow : Takes(hover, at) ? Cursors.SizeAll : Cursors.Hand;
            if (hover == _hover) return;
            _hover = hover;
            Wake();
            return;
        }
        if (!_moved)
        {
            if ((at - _downAt).Length < 4) return;
            _moved = true;
            // Una cartella non si stacca dal suo volume; dentro un volume si sposta la vista.
            _carried = Carries(_pressed, _downAt) ? _pressed : null;
            _held = _carried is not null || Tiles || _zoom > FreeZoom ? null : _pressed?.Volume ?? _pressed;
            if (_held is { } h) (_heldX, _heldY) = (h.X, h.Y);
            else if (_carried is null) _homeWanted = false;
            Cursor = _held is not null || _carried is not null ? Cursors.SizeAll : Cursors.ScrollAll;
        }
        if (_held is { } held) (held.X, held.Y) = (_heldX + (at.X - _downAt.X) / _zoom, _heldY + (at.Y - _downAt.Y) / _zoom);
        else if (_carried is { } carried) _drop = DropAt(at, carried);
        else
        {
            var now = _clock.Elapsed;
            var step = at - _lastAt;
            _toX += step.X;
            _toY += step.Y;
            _slide = default;
            _speed = _speed * 0.6 + step / Math.Max(0.004, (now - _lastMove).TotalSeconds) * 0.4;
            _lastMove = now;
        }
        _lastAt = at;
        Wake();
    }

    private Vector _speed;

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_down) return;
        e.Handled = true;
        var (moved, held, pressed, carried, drop) = (_moved, _held, _pressed, _carried, _drop);
        Release();
        if (!moved) Select(pressed);
        else if (carried is not null)
        {
            if (drop is not null) Dropped?.Invoke(carried, drop);
            else PlaceAt(carried, e.GetPosition(this));
        }
        else if (held is not null) Moved?.Invoke(held);
        else if (!Still && (_clock.Elapsed - _lastMove).TotalSeconds < 0.08) _slide = _speed;
        _speed = default;
        Wake();
    }

    private void Release()
    {
        (_down, _moved, _held, _pressed, _carried, _drop) = (false, false, null, null, null, null);
        Cursor = Cursors.Arrow;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_down && _held is { } held) Moved?.Invoke(held);
        Release();
        Wake();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover is null) return;
        _hover = null;
        Wake();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        ZoomBy(Math.Exp(Math.Clamp(e.Delta, -240, 240) * 0.0022), e.GetPosition(this));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var shift = Keyboard.Modifiers == ModifierKeys.Shift;
        if (Keyboard.Modifiers != ModifierKeys.None && !shift) return;
        if (!_byKeys) { _byKeys = true; Wake(); }
        var arrow = e.Key switch { Key.Left => new Vector(-1, 0), Key.Right => new Vector(1, 0), Key.Up => new Vector(0, -1), Key.Down => new Vector(0, 1), _ => default };
        e.Handled = true;
        if (arrow != default && shift)
        {
            if (!Tiles && _zoom <= FreeZoom && _selected is { IsFolder: false } s)
            {
                (s.X, s.Y) = (s.X + arrow.X * 20, s.Y + arrow.Y * 20);
                Moved?.Invoke(s);
                Wake();
            }
        }
        else if (arrow != default)
        {
            // Si scorre fra le sfere dello stesso livello: tutte da lontano, il contenuto dopo essere entrati.
            var list = _open is { Children.Count: > 0 } open ? open.Children : _disks.Where(d => !d.Leaving).SelectMany(d => d.Children.Prepend(d)).ToList();
            if (list.Count == 0) return;
            var i = _selected is null ? -1 : list.IndexOf(_selected);
            Select(list[((i < 0 ? 0 : i + (arrow.X + arrow.Y > 0 ? 1 : -1)) + list.Count) % list.Count]);
        }
        else if (e.Key == Key.Enter && _selected is { } chosen) Entered?.Invoke(chosen);
        else if (e.Key is Key.Escape or Key.Back && _open is { } inside)
        {
            if (inside.Parent is { IsDisk: false } up) Enter(up);
            else { Select(inside); Home(); }
        }
        else if (e.Key is Key.Add or Key.OemPlus) ZoomBy(1.5);
        else if (e.Key is Key.Subtract or Key.OemMinus) ZoomBy(1 / 1.5);
        else if (e.Key == Key.Home) Home();
        else e.Handled = false;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Per i lettori di schermo: la mappa è un'immagine con un nome, che dice la sfera scelta.</summary>
    private sealed class Peer(DiskMapScene owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetLocalizedControlTypeCore() => L.T("disk-map-scene.map");
        protected override string GetClassNameCore() => nameof(DiskMapScene);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }

    // ---------------- Disegno ----------------

    private static Color Alpha(Color c, double alpha) => Color.FromArgb((byte)(255 * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);
    private static double Ease(double v, double from, double to)
    {
        var t = Math.Clamp((v - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 40) return;
        SelfTestRenders++;
        _hits.Clear();
        _tileHits.Clear();
        _labels.Clear();
        _plans.Clear();
        DiskMapItem? open = null;
        // Niente riquadro: la mappa sta sullo sfondo della pagina e ai bordi sfuma, in orizzontale e in verticale.
        dc.PushOpacityMask(Edge(w, true));
        dc.PushOpacityMask(Edge(h, false));
        // La sfumatura si misura su ciò che è disegnato: il ritaglio e un fondo trasparente la tengono sui bordi della mappa, non su quelli delle figure.
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (Tiles)
        {
            foreach (var (disk, box) in TileDisks()) DrawTile(dc, disk, box, ref open);
        }
        else
        {
            DrawBack(dc);
            foreach (var d in _disks)
                foreach (var p in d.Children) DrawLink(dc, d, p);
            foreach (var d in _disks) DrawBall(dc, d, ToScreen(d), d.AtRadius * _zoom, 1, ref open);
            foreach (var d in _disks)
                foreach (var p in d.Children) DrawBall(dc, p, ToScreen(p), p.AtRadius * _zoom, 1, ref open);
        }
        foreach (var l in _labels) DrawLabel(dc, l.Item, l.At, l.Radius, l.Opacity, l.Opened);
        // I nomi che ne coprirebbero un altro restano nascosti: vince la sfera scelta, poi quella sotto il mouse, poi la più grande.
        var fits = DiskMapLabels.Fit(_plans.Select(p => (p.Box, p.Weight, p.Item == _selected || p.Item == _hover)).ToList());
        for (var i = 0; i < _plans.Count; i++)
            if (fits[i]) Paint(dc, _plans[i]);
        DrawCarried(dc);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        if (IsKeyboardFocused && _byKeys)
            dc.DrawRoundedRectangle(null, ChartShapes.Pen(ChartShapes.Solid(ThemeManager.ColorOf(Metric.Cpu)), 2), new Rect(1, 1, w - 2, h - 2), 11, 11);
        if (open == _open) return;
        _open = open;
        Dispatcher.BeginInvoke(() => OpenChanged?.Invoke());
    }

    private Point ToScreen(DiskMapItem i) => new(i.AtX * _zoom + _x, i.AtY * _zoom + _y);

    private readonly Dictionary<(double, bool), Brush> _edges = new();

    /// <summary>Opaco al centro, trasparente verso due bordi opposti.</summary>
    private Brush Edge(double length, bool across)
    {
        if (_edges.TryGetValue((length, across), out var known)) return known;
        if (_edges.Count > 8) _edges.Clear();
        var part = Math.Min(0.45, Fade / length);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = across ? new Point(1, 0) : new Point(0, 1),
            GradientStops = [new(Colors.Transparent, 0), new(Colors.Black, part), new(Colors.Black, 1 - part), new(Colors.Transparent, 1)],
        };
        brush.Freeze();
        return _edges[(length, across)] = brush;
    }

    /// <summary>Un alone largo del colore di ogni disco, che lo segue.</summary>
    private void DrawBack(DrawingContext dc)
    {
        var dark = ThemeManager.Current.Dark;
        foreach (var d in _disks.Take(4))
        {
            var r = 330 * Math.Min(1.6, _zoom);
            var halo = new RadialGradientBrush(Alpha(d.Color, (dark ? 0.16 : 0.1) * d.AtRadius / DiskMap.MaxDiskRadius), Alpha(d.Color, 0));
            halo.Freeze();
            dc.DrawEllipse(halo, null, ToScreen(d), r, r);
        }
    }

    /// <summary>Il collegamento: largo dove esce dal disco, sottile a metà, come una goccia che si allunga.</summary>
    private void DrawLink(DrawingContext dc, DiskMapItem disk, DiskMapItem part)
    {
        Point a = ToScreen(disk), b = ToScreen(part);
        double ra = disk.AtRadius * _zoom, rb = part.AtRadius * _zoom;
        var line = b - a;
        var length = line.Length;
        if (length <= ra + rb + 1 || rb < 0.5) return;
        var opacity = (0.35 + 0.5 * Math.Max(part.Glow, disk.Glow * 0.7)) * (1 - 0.75 * Ease(_zoom, 1.6, 4));
        var u = line / length;
        var n = new Vector(-u.Y, u.X);
        var small = part.IsSmall;
        var ha = (small ? 0.03 : 0.17) * ra * Math.Sqrt(Math.Min(1, 0.35 + part.AtRadius / 90));
        var hb = rb * (small ? 0.3 : 0.5);
        var p1 = a + u * (Math.Sqrt(ra * ra - ha * ha) - 1);
        var p2 = b - u * (Math.Sqrt(rb * rb - hb * hb) - 1);
        // Da dentro un volume i collegamenti sono lontani e lunghi milioni di pixel: fuori dalla vista non si disegnano, e una
        // linea tratteggiata si accorcia al pezzo che si vede (ogni trattino costa, anche quelli fuori).
        var wide = Math.Max(ha, hb) + 4;
        var view = new Rect(-wide, -wide, ActualWidth + 2 * wide, ActualHeight + 2 * wide);
        if (!view.IntersectsWith(new Rect(p1, p2))) return;
        if (part.IsFree)
        {
            if (!Shorten(ref p1, ref p2, view)) return;
            dc.DrawLine(ChartShapes.Pen(ChartShapes.Solid(Alpha(part.Color, opacity)), 2, dashed: true), p1, p2);
            return;
        }
        var brush = new LinearGradientBrush(Alpha(disk.Color, opacity), Alpha(part.Color, opacity), p1, p2) { MappingMode = BrushMappingMode.Absolute };
        brush.Freeze();
        if (Rings)
        {
            dc.DrawLine(ChartShapes.Pen(brush, small ? 1.2 : 1.8), a + u * ra, b - u * rb);
            return;
        }
        if (Crystals)
        {
            // Parte da sotto gli esagoni, che vengono disegnati dopo e la coprono fino al bordo.
            dc.DrawLine(ChartShapes.Pen(brush, small ? 1.6 : Math.Clamp(rb * 0.09, 2.5, 5)), a + u * ra * 0.87, b - u * rb * 0.87);
            return;
        }
        var middle = p1 + (p2 - p1) / 2;
        var waist = small ? 0 : Math.Min(ra, rb) * 0.02;
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(p1 + n * ha, true, true);
            g.QuadraticBezierTo(middle + n * waist, p2 + n * hb, false, false);
            g.LineTo(p2 - n * hb, false, false);
            g.QuadraticBezierTo(middle - n * waist, p1 - n * ha, false, false);
        }
        shape.Freeze();
        dc.DrawGeometry(brush, null, shape);
        dc.DrawLine(ChartShapes.Pen(brush, small ? 1.4 : 2.2), p1, p2);
    }

    /// <summary>Accorcia un segmento al pezzo dentro il rettangolo; false se non lo tocca.</summary>
    private static bool Shorten(ref Point a, ref Point b, Rect box)
    {
        double from = 0, to = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - box.Left), (dx, box.Right - a.X), (-dy, a.Y - box.Top), (dy, box.Bottom - a.Y) })
        {
            if (p == 0) { if (q < 0) return false; continue; }
            var t = q / p;
            if (p < 0) from = Math.Max(from, t);
            else to = Math.Min(to, t);
        }
        if (from > to) return false;
        (a, b) = (new Point(a.X + dx * from, a.Y + dy * from), new Point(a.X + dx * to, a.Y + dy * to));
        return true;
    }

    private readonly List<(DiskMapItem Item, Point At, double Radius, double Opacity, double Opened)> _labels = new();

    private void DrawBall(DrawingContext dc, DiskMapItem item, Point at, double r, double opacity, ref DiskMapItem? open)
    {
        double w = ActualWidth, h = ActualHeight;
        if (opacity < 0.02 || r < 0.5 || at.X + r < -60 || at.X - r > w + 60 || at.Y + r < -60 || at.Y - r > h + 60) return;
        // Una sfera enorme che passa solo vicino all'angolo della vista: il suo riquadro la tocca, lei no.
        if (r > Huge && (at - new Point(Math.Clamp(at.X, 0, w), Math.Clamp(at.Y, 0, h))).Length > r + 60) return;
        var theme = ThemeManager.Current;
        var color = item.Color;
        // Quanto è «aperta»: ingrandendo un volume letto, il suo riempimento lascia il posto alle cartelle.
        var opened = !item.IsDisk && item.Children.Count > 0 ? Ease(r, 120, 210) : 0;
        if (opacity > 0.5) _hits.Add((item, at, r));
        // Da molto dentro la sfera copre tutta la vista: basta tingere lo sfondo, senza un cerchio di milioni di pixel.
        var reach = Math.Sqrt(Math.Pow(Math.Max(at.X, w - at.X), 2) + Math.Pow(Math.Max(at.Y, h - at.Y), 2));
        // Un livello di trasparenza è una superficie in più da comporre: serve solo mentre la sfera compare.
        var faded = opacity < 0.995;
        if (faded) dc.PushOpacity(opacity);
        // La sfera contiene tutta la vista: non lascia colore né bordo, e non si disegna un cerchio più grande dello schermo.
        if (!item.IsDisk && opened >= 1 && reach < r * 0.86 && r > Math.Min(w, h)) { }
        else if (r > Huge && !Crystals) DrawEdge(dc, item, at, r);
        else
        {
            var glow = item.IsDisk ? 0.45 + 0.25 * item.Glow : 0.5 * item.Glow;
            if (glow > 0.02 && r < 900 && Crystals)
            {
                // L'alone segue l'esagono: tre contorni larghi e leggeri, uno dentro l'altro.
                foreach (var (wide, part) in new[] { (item.IsDisk ? 34.0 : 22, 0.1), (item.IsDisk ? 20.0 : 13, 0.16), (item.IsDisk ? 9.0 : 6, 0.26) })
                {
                    var pen = new Pen(ChartShapes.Solid(Alpha(color, glow * part)), wide) { LineJoin = PenLineJoin.Round };
                    pen.Freeze();
                    dc.DrawGeometry(null, pen, Hexagon(at, r + wide / 2 - 1));
                }
            }
            else if (glow > 0.02 && r < 900)
            {
                var outer = r + (item.IsDisk ? 46 : 26);
                var edge = r / outer;
                var light = new RadialGradientBrush(
                [
                    new GradientStop(Alpha(color, 0), Math.Max(0, edge - 1 / outer)), new GradientStop(Alpha(color, glow), edge),
                    new GradientStop(Alpha(color, glow * 0.3), edge + (1 - edge) * 0.4), new GradientStop(Alpha(color, 0), 1),
                ]);
                light.Freeze();
                dc.DrawEllipse(light, null, at, outer, outer);
            }
            if (Rings) DrawRing(dc, item, at, r);
            else if (Crystals) DrawCrystal(dc, item, at, r, opened);
            else
            {
                if (!item.IsFolder) dc.DrawEllipse(ChartShapes.Solid(theme.Dark ? Color.FromRgb(0x0B, 0x10, 0x18) : theme.Page), null, at, r, r);
                // Entrando in una sfera il suo colore si ritira: dentro si vede lo sfondo della pagina, non una tinta su tutta la mappa.
                var inside = item.IsDisk ? 0 : (int)Math.Round(8 * opened * Ease(r, 0.4 * Math.Min(w, h), Math.Min(w, h)));
                dc.DrawEllipse(Body(color, item.IsDisk, inside), null, at, r, r);
                if (item.Glow > 0.02 && !item.IsDisk && inside < 4) dc.DrawEllipse(ChartShapes.Solid(Alpha(color, 0.1 * item.Glow)), null, at, r, r);
                if (opened < 1 && item.IsPart && item.Used is { } used) DrawLevel(dc, at, r, used, color, 1 - opened);
                dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.6 + 0.4 * item.Glow)), 1 + 1.2 * item.Glow, dashed: item.IsFree), at, Math.Max(1, r - 0.5), Math.Max(1, r - 0.5));
            }
        }
        if (faded) dc.Pop();
        // Si è «dentro» la sfera che riempie la vista, non in una più piccola che capita al centro.
        if (opened > 0.5 && (at - Middle).Length < r && r > 0.36 * Math.Min(2 * Middle.X, h)) open = item;
        // Le scritte arrivano per ultime: a metà dissolvenza si leggerebbero sopra quella di chi le contiene.
        _labels.Add((item, at, r, Ease(opacity, 0.4, 0.95), opened));
        if (opened > 0)
            foreach (var c in item.Children)
                DrawBall(dc, c, new Point(at.X + c.AtX * r * Inner, at.Y + c.AtY * r * Inner), c.AtRadius * r * Inner, opacity * opened, ref open);
    }

    /// <summary>Oltre questo raggio, in pixel, una sfera non si disegna più intera: ne resta a schermo solo un pezzo di bordo.</summary>
    private const double Huge = 1500;

    /// <summary>
    /// Il pezzo visibile di una sfera enorme: scendendo di molti livelli quelle che contengono la vista hanno raggi di milioni
    /// di pixel, e disegnarle intere costa a ogni fotogramma. Qui restano un arco corto e la tinta dalla sua parte.
    /// </summary>
    private void DrawEdge(DrawingContext dc, DiskMapItem item, Point at, double r)
    {
        double w = ActualWidth, h = ActualHeight;
        var middle = new Point(w / 2, h / 2);
        var reach = Math.Sqrt(w * w + h * h) / 2 + 40;
        var to = middle - at;
        if (to.Length < 1) return;
        to.Normalize();
        double turn = Math.Atan2(to.Y, to.X), half = Math.Asin(Math.Min(1, 2 * reach / r));
        Point a = new(at.X + r * Math.Cos(turn - half), at.Y + r * Math.Sin(turn - half)), b = new(at.X + r * Math.Cos(turn + half), at.Y + r * Math.Sin(turn + half));
        var inward = to * -4 * reach;
        StreamGeometry fill = new(), line = new();
        using (var g = fill.Open())
        {
            g.BeginFigure(a, true, true);
            g.ArcTo(b, new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            g.LineTo(b + inward, false, false);
            g.LineTo(a + inward, false, false);
        }
        using (var g = line.Open())
        {
            g.BeginFigure(a, false, false);
            g.ArcTo(b, new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        }
        fill.Freeze();
        line.Freeze();
        var color = item.Color;
        dc.DrawGeometry(ChartShapes.Solid(Alpha(color, 0.02)), null, fill);
        var pen = !Rings ? ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.6 + 0.4 * item.Glow)), 1 + 1.2 * item.Glow, dashed: item.IsFree)
            : item.IsDisk ? ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.92)), 3)
            : item.IsFolder ? ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.7 + 0.3 * item.Glow)), 1.4)
            : ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.42 + 0.4 * item.Glow)), 1.2, dashed: item.IsFree);
        dc.DrawGeometry(null, pen, line);
    }

    // ---------------- Stile «Anelli» ----------------

    /// <summary>Cerchi vuoti e sottili: l'arco più spesso, dall'alto in senso orario, dice quanto è occupato il volume.</summary>
    private void DrawRing(DrawingContext dc, DiskMapItem item, Point at, double r)
    {
        var color = item.Color;
        var glow = item.Glow;
        if (item.IsDisk)
        {
            dc.DrawEllipse(ChartShapes.Solid(Alpha(color, 0.13 + 0.06 * glow)), ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.92)), 3), at, Math.Max(1, r - 1.5), Math.Max(1, r - 1.5));
            if (r > 26) dc.DrawEllipse(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.36)), 1), at, r - 9, r - 9);
            return;
        }
        if (item.IsFolder)
        {
            dc.DrawEllipse(ChartShapes.Solid(Alpha(color, 0.05 + 0.1 * glow)), ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.7 + 0.3 * glow)), 1.4), at, Math.Max(1, r - 0.7), Math.Max(1, r - 0.7));
            return;
        }
        dc.DrawEllipse(ChartShapes.Solid(Alpha(color, 0.04 + 0.07 * glow)), ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.42 + 0.4 * glow)), 1.2, dashed: item.IsFree), at, Math.Max(1, r - 0.6), Math.Max(1, r - 0.6));
        if (item.Used is not { } used || used <= 0.002 || r < 6) return;
        var thick = Math.Clamp(r * 0.07, 2.5, 14);
        var arc = r - thick / 2;
        var pen = new Pen(ChartShapes.Solid(Alpha(color, 1)), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        if (used > 0.995) { dc.DrawEllipse(null, pen, at, arc, arc); return; }
        var angle = 2 * Math.PI * used;
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(at.X, at.Y - arc), false, false);
            g.ArcTo(new Point(at.X + arc * Math.Sin(angle), at.Y - arc * Math.Cos(angle)), new Size(arc, arc), 0, used > 0.5, SweepDirection.Clockwise, true, true);
        }
        shape.Freeze();
        dc.DrawGeometry(null, pen, shape);
    }

    // ---------------- Stile «Cristalli» ----------------

    private static StreamGeometry Hexagon(Point at, double r)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            for (var i = 0; i < 6; i++)
            {
                var t = Math.PI / 3 * i - Math.PI / 2;
                var p = new Point(at.X + r * Math.Cos(t), at.Y + r * Math.Sin(t));
                if (i == 0) g.BeginFigure(p, true, true);
                else g.LineTo(p, true, true);
            }
        }
        shape.Freeze();
        return shape;
    }

    /// <summary>Esagoni sfaccettati al posto delle sfere; il livello dello spazio usato è una linea dritta.</summary>
    private void DrawCrystal(DrawingContext dc, DiskMapItem item, Point at, double r, double opened)
    {
        var theme = ThemeManager.Current;
        var color = item.Color;
        var hex = Hexagon(at, r);
        if (!item.IsFolder) dc.DrawGeometry(ChartShapes.Solid(theme.Dark ? Color.FromRgb(0x0B, 0x10, 0x18) : theme.Page), null, hex);
        dc.DrawGeometry(Body(color, item.IsDisk), null, hex);
        if (item.Glow > 0.02 && !item.IsDisk) dc.DrawGeometry(ChartShapes.Solid(Alpha(color, 0.1 * item.Glow)), null, hex);
        if (opened < 1 && item.IsPart && item.Used is { } used and > 0.002)
        {
            var y = at.Y + r - 2 * r * Math.Min(used, 0.998);
            dc.PushClip(hex);
            dc.PushOpacity(1 - opened);
            dc.DrawRectangle(ChartShapes.Solid(Alpha(color, 0.36)), null, new Rect(at.X - r, y, 2 * r, at.Y + r - y));
            dc.DrawLine(ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.95)), 1.6), new Point(at.X - r, y), new Point(at.X + r, y));
            dc.Pop();
            dc.Pop();
        }
        if (r > 16 && opened < 0.5)
        {
            // Tre facce più chiare, una sì e una no.
            var light = ChartShapes.Solid(Alpha(Colors.White, (theme.Dark ? 0.07 : 0.16) * (1 - 2 * opened)));
            for (var i = 0; i < 6; i += 2)
            {
                double t1 = Math.PI / 3 * i - Math.PI / 2, t2 = t1 + Math.PI / 3;
                var face = new StreamGeometry();
                using (var g = face.Open())
                {
                    g.BeginFigure(at, true, true);
                    g.LineTo(new Point(at.X + r * Math.Cos(t1), at.Y + r * Math.Sin(t1)), false, false);
                    g.LineTo(new Point(at.X + r * Math.Cos(t2), at.Y + r * Math.Sin(t2)), false, false);
                }
                face.Freeze();
                dc.DrawGeometry(light, null, face);
            }
        }
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.6 + 0.4 * item.Glow)), 1 + 1.2 * item.Glow, dashed: item.IsFree), Hexagon(at, Math.Max(1, r - 0.5)));
    }

    // ---------------- Stile «Mattonelle» ----------------

    private readonly List<(DiskMapItem Item, Rect Box)> _tileHits = new();

    private List<(DiskMapItem Disk, MapBox Box)> TileDisks()
    {
        var present = _disks.Where(d => !d.Leaving).ToList();
        var boxes = DiskTiles.Disks(present.Select(d => d.Size).ToList());
        return present.Select((d, i) => (d, boxes[i])).ToList();
    }

    /// <summary>Le mattonelle del contenuto: le partizioni dentro il disco, le cartelle nella parte usata del volume.</summary>
    private static MapBox[] TileChildren(DiskMapItem item, MapBox box)
    {
        var inside = DiskTiles.Inside(box);
        if (item.IsDisk) return DiskTiles.Split(DiskTiles.PartWeights(item.Children.Select(c => c.Size).ToList()), inside);
        if (item.IsPart) inside = inside with { Width = inside.Width * UsedShare(item) };
        // Le cartelle mostrate possono non essere tutto il contenuto: occupano solo la loro parte, il resto resta vuoto.
        var whole = item.IsPart && item.Part!.Partition is { TotalBytes: { } total, FreeBytes: { } free } ? total - free : item.Size;
        var shown = item.Children.Sum(c => (double)Math.Max(1, c.Size));
        if (whole > 0 && shown < whole) inside = inside with { Width = inside.Width * Math.Max(0.2, shown / whole) };
        // Una cartella vuota o minuscola tiene comunque una mattonella che si vede e si sceglie.
        var least = Math.Max(1, item.Children.Sum(c => (double)c.Size) * 0.012);
        return DiskTiles.Split(item.Children.Select(c => Math.Max(least, c.Size)).ToList(), inside);
    }

    private static double UsedShare(DiskMapItem part) => part.Used is { } used ? Math.Clamp(used, 0.14, 1) : 1;

    /// <summary>Il posto di una mattonella, nelle unità della mappa.</summary>
    private MapBox? TileBox(DiskMapItem item)
    {
        if (item.Parent is not { } parent)
        {
            foreach (var (disk, box) in TileDisks())
                if (disk == item) return box;
            return null;
        }
        var i = parent.Children.IndexOf(item);
        return i < 0 || TileBox(parent) is not { } up ? null : TileChildren(parent, up)[i];
    }

    private Rect OnScreen(MapBox b) => new(b.X * _zoom + _x, b.Y * _zoom + _y, b.Width * _zoom, b.Height * _zoom);

    private void DrawTile(DrawingContext dc, DiskMapItem item, MapBox box, ref DiskMapItem? open)
    {
        double w = ActualWidth, h = ActualHeight;
        var s = OnScreen(box);
        if (s.Width < 2 || s.Height < 2 || s.Right < 0 || s.Bottom < 0 || s.Left > w || s.Top > h) return;
        _tileHits.Add((item, s));
        var dark = ThemeManager.Current.Dark;
        var color = item.Color;
        var gap = Math.Min(1.5, Math.Min(s.Width, s.Height) * 0.08);
        var body = new Rect(s.X + gap, s.Y + gap, s.Width - 2 * gap, s.Height - 2 * gap);
        // Una mattonella molto più grande della vista si disegna solo fin poco oltre i bordi: un contorno tratteggiato lungo
        // milioni di pixel costerebbe a ogni fotogramma.
        var around = body.Width > 3 * w || body.Height > 3 * h;
        if (around) body.Intersect(new Rect(-60, -60, w + 120, h + 120));
        if (body.IsEmpty) return;
        var round = Math.Min(7, Math.Min(body.Width, body.Height) * 0.2);
        var kids = item.Children.Count > 0 && Math.Min(s.Width, s.Height) >= 76;
        // Le mattonelle che contengono tutta la vista tingono appena: molti livelli dentro, una sopra l'altra, coprirebbero tutto di colore.
        var fill = around ? 0.03 : (item.IsDisk ? 0.12 : item.IsFolder ? 0.2 : 0.06) + 0.1 * item.Glow;
        // Sotto il disco un fondo scuro (chiaro nei temi chiari): la mattonella si stacca dalla pagina anche se ha un colore vicino.
        if (item.IsDisk) dc.DrawRoundedRectangle(ChartShapes.Solid(dark ? Color.FromArgb(0x8C, 0x0B, 0x10, 0x18) : Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)), null, body, round, round);
        dc.DrawRoundedRectangle(ChartShapes.Solid(Alpha(color, fill)), null, body, round, round);
        if (item.IsPart && item.Used is { } used and > 0.002)
        {
            // Senza cartelle lette il livello sale dal basso come nelle sfere; con le cartelle la parte usata è quella a sinistra.
            dc.PushClip(new RectangleGeometry(body, round, round));
            var level = kids
                ? new Rect(body.X, body.Y, body.Width * (0.03 + 0.94 * UsedShare(item)) + body.Width * 0.015, body.Height)
                : new Rect(body.X, body.Bottom - body.Height * used, body.Width, body.Height * used);
            dc.DrawRectangle(ChartShapes.Solid(Alpha(color, kids ? 0.08 : 0.24)), null, level);
            dc.Pop();
        }
        dc.DrawRoundedRectangle(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, (item.IsDisk ? 0.9 : 0.5) + 0.4 * item.Glow)), (item.IsDisk ? 1.6 : 1) + 1.2 * item.Glow, dashed: item.IsFree), body, round, round);

        Color ink = dark ? Color.FromRgb(0xF3, 0xF6, 0xFB) : Color.FromRgb(0x15, 0x19, 0x20), quiet = dark ? Color.FromRgb(0xD3, 0xDA, 0xE6) : Color.FromRgb(0x44, 0x4C, 0x5A);
        var size = item.IsDisk ? 15.0 : 13;
        var room = body.Width - 16;
        var head = kids ? s.Height * 0.15 : body.Height;
        var numbers = ByteFormat.Format(item.Size) + (item.Used is { } share ? $" · {share * 100:0}%" : "");
        if (room >= 34 && head >= size + 7)
        {
            var name = Fit(item.Name, size, room, ink);
            var top = body.Y + Math.Max(3, Math.Min(7, (head - size - 5) / 2));
            WriteLeft(dc, name, body.X + 8, top, size, true, ink);
            var named = TextOf(name, size, true, ink).Text.Width;
            if (kids || head < size + 26)
            {
                // Una riga sola: la dimensione segue il nome, se c'è posto.
                if (named + 12 + TextOf(numbers, 12, false, quiet).Text.Width <= room) WriteLeft(dc, numbers, body.X + 8 + named + 10, top + size - 12, 12, false, quiet);
            }
            else
            {
                WriteLeft(dc, Fit(numbers, 12, room, quiet, false), body.X + 8, top + size + 4, 12, false, quiet);
                if (item.Labels.Count > 0 && head >= size + 52 && TagsWidth(item.Labels) is var tags && tags <= room)
                    DrawTags(dc, item.Labels, body.X + 8 + tags / 2, top + size + 24);
            }
        }
        else if (item.IsDisk && body.Y > size + 12)
        {
            // Un disco piccolo non ha posto per il nome nella sua riga: sta appena sopra.
            var name = Fit(item.Name, 13, Math.Max(body.Width, 150), ink);
            Write(dc, name, body.X + Math.Max(body.Width, TextOf(name, 13, true, ink).Text.Width) / 2, body.Y - 20, 13, true, ink);
        }
        else if (room >= 10 && body.Height >= 42 && body.Width < 34 && item.IsSmall)
        {
            // Le partizioni nascoste sono strisce strette: il nome sta in verticale.
            dc.PushTransform(new RotateTransform(-90, body.X + body.Width / 2, body.Y + body.Height / 2));
            Write(dc, Fit(item.Name, 11.5, body.Height - 10, quiet, false), body.X + body.Width / 2, body.Y + body.Height / 2 - 8, 11.5, false, quiet);
            dc.Pop();
        }
        if (!kids) return;
        if (item is { IsPart: true, Used: not null } && UsedShare(item) < 0.8)
        {
            var free = item.Part!.Partition.FreeBytes is { } bytes ? L.T("disk-map-scene.free", ByteFormat.Format(bytes)) : "";
            var left = body.X + body.Width * (0.045 + 0.94 * UsedShare(item));
            if (free.Length > 0 && TextOf(free, 12, false, quiet).Text.Width + 12 <= body.Right - left)
                Write(dc, free, (left + body.Right) / 2, body.Y + body.Height / 2 - 8, 12, false, quiet);
        }
        // Si è «dentro» la mattonella che riempie la vista.
        if (!item.IsDisk && s.Contains(Middle) && (s.Width >= 0.62 * 2 * Middle.X || s.Height >= 0.62 * h)) open = item;
        var boxes = TileChildren(item, box);
        for (var i = 0; i < boxes.Length; i++) DrawTile(dc, item.Children[i], boxes[i], ref open);
    }

    /// <summary>Il testo accorciato con i puntini finché sta nella larghezza.</summary>
    private string Fit(string text, double size, double room, Color color, bool bold = true)
    {
        _ = color;
        return text.Length <= 2 && WidthOf(text, size, bold) > room ? "" : Short(text, size, bold, room, 2);
    }

    private readonly Dictionary<(string, double, bool), double> _widths = new();

    /// <summary>
    /// Quanto è larga una scritta. Solo la misura, senza il contorno delle lettere: per accorciare un nome se ne provano
    /// molte, e a ogni passo di zoom cambiano.
    /// </summary>
    private double WidthOf(string text, double size, bool bold)
    {
        var key = (text, size, bold);
        if (_widths.TryGetValue(key, out var known)) return known;
        if (_widths.Count > 20_000) _widths.Clear();
        return _widths[key] = ChartText.Make(this, text, size, Brushes.Black, bold).Width;
    }

    /// <summary>Il nome intero se ci sta, altrimenti il suo inizio con i puntini; vuoto sotto <paramref name="least"/> lettere.</summary>
    private string Short(string text, double size, bool bold, double room, int least)
    {
        if (text.Length <= least || WidthOf(text, size, bold) <= room) return text;
        // La larghezza cresce con le lettere: si cerca il taglio a metà, in pochi tentativi invece di uno per lettera.
        int low = 0, high = text.Length - 1;
        while (low < high)
        {
            var half = (low + high + 1) / 2;
            if (WidthOf(text[..half].TrimEnd() + "…", size, bold) <= room) low = half; else high = half - 1;
        }
        return low < least ? "" : text[..low].TrimEnd() + "…";
    }

    private void WriteLeft(DrawingContext dc, string text, double left, double top, double size, bool bold, Color color)
    {
        if (text.Length == 0) return;
        Write(dc, text, left + TextOf(text, size, bold, color).Text.Width / 2, top, size, bold, color);
    }

    private static readonly Dictionary<(Color, bool, bool, int), Brush> Bodies = new();

    /// <summary>Il riempimento di una sfera; <paramref name="light"/> da 0 a 8 lo schiarisce, per quella in cui si è entrati.</summary>
    private static Brush Body(Color c, bool disk, int light = 0)
    {
        var dark = ThemeManager.Current.Dark;
        if (Bodies.TryGetValue((c, disk, dark, light), out var known)) return known;
        if (Bodies.Count > 600) Bodies.Clear();
        var keep = 1 - 0.9 * light / 8.0;
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.34, 0.3), Center = new Point(0.5, 0.5), RadiusX = 0.5, RadiusY = 0.5,
            GradientStops = disk
                ? [new(Alpha(c, dark ? 0.95 : 0.6), 0), new(Alpha(c, dark ? 0.42 : 0.4), 0.6), new(Alpha(c, dark ? 0.22 : 0.3), 1)]
                : [new(Alpha(c, 0.34 * keep), 0), new(Alpha(c, 0.11 * keep), 1)],
        };
        brush.Freeze();
        return Bodies[(c, disk, dark, light)] = brush;
    }

    /// <summary>Il livello dello spazio usato, con una piccola onda in cima.</summary>
    private void DrawLevel(DrawingContext dc, Point at, double r, double used, Color color, double opacity)
    {
        if (used <= 0.002) return;
        var y = at.Y + r - 2 * r * Math.Min(used, 0.998);
        var half = Math.Sqrt(Math.Max(0, r * r - (y - at.Y) * (y - at.Y)));
        var tall = Drifts ? Math.Min(3, r * 0.03) : 0;
        var top = new List<Point>();
        for (var i = 0; i <= 24; i++)
        {
            var s = i / 24.0;
            // L'onda si spegne ai bordi, così il riempimento combacia sempre con la sfera.
            top.Add(new Point(at.X - half + 2 * half * s, y + tall * Math.Sin(Math.PI * s) * Math.Sin(i * 0.42 + _time * 1.3 + at.X * 0.01)));
        }
        StreamGeometry fill = new(), line = new();
        using (var g = fill.Open())
        {
            g.BeginFigure(top[0], true, true);
            g.PolyLineTo(top, false, true);
            g.ArcTo(top[0], new Size(r, r), 0, used > 0.5, SweepDirection.Clockwise, false, true);
        }
        using (var g = line.Open())
        {
            g.BeginFigure(top[0], false, false);
            g.PolyLineTo(top, true, true);
        }
        fill.Freeze();
        line.Freeze();
        dc.PushOpacity(opacity);
        dc.DrawGeometry(ChartShapes.Solid(Alpha(color, 0.36)), null, fill);
        dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(color, 0.95)), 1.6), line);
        dc.Pop();
    }

    // ---------------- Scritte ----------------

    private readonly Dictionary<(string, double, bool, Color), (FormattedText Text, Geometry? Edge)> _texts = new();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        _texts.Clear();
        _widths.Clear();
        base.OnDpiChanged(oldDpi, newDpi);
        Repaint();
    }

    private (FormattedText Text, Geometry? Edge) TextOf(string text, double size, bool bold, Color color, bool edged = true)
    {
        var key = (text, size, bold, color);
        if (_texts.TryGetValue(key, out var known)) return known;
        if (_texts.Count > 3000) _texts.Clear();
        var made = ChartText.Make(this, text, size, ChartShapes.Solid(color), bold);
        var edge = edged ? made.BuildGeometry(new Point(0, 0)) : null;
        edge?.Freeze();
        return _texts[key] = (made, edge);
    }

    /// <summary>Scritta centrata con un contorno del colore dello sfondo: si legge sopra qualunque sfera.</summary>
    private void Write(DrawingContext dc, string text, double x, double top, double size, bool bold, Color color)
    {
        var (made, edge) = TextOf(text, size, bold, color);
        var at = new Point(Math.Round(x - made.Width / 2), Math.Round(top));
        if (edge is not null)
        {
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.DrawGeometry(null, ChartShapes.Pen(ChartShapes.Solid(Alpha(ThemeManager.Current.Dark ? Color.FromRgb(6, 9, 15) : Colors.White, 0.72)), 3.5), edge);
            dc.Pop();
        }
        dc.DrawText(made, at);
    }

    private void DrawLabel(DrawingContext dc, DiskMapItem item, Point at, double r, double opacity, double opened)
    {
        if (item.IsFolder && r < 20 || r < 3 || opacity < 0.03) return;
        var closed = 1 - Ease(opened, 0.1, 0.5);
        if (closed > 0.03) Lines(dc, item, at.X, r >= 44 ? null : at.Y + r + 4, at.Y, r, opacity * closed, whole: false);
        if (opened > 0.45)
        {
            var shown = Ease(opened, 0.45, 0.9) * (1 - Ease(r, ActualHeight * 0.5, ActualHeight * 0.64));
            if (shown > 0.03) Lines(dc, item, at.X, Math.Max(8, at.Y - r - 40 - (item.Labels.Count > 0 ? 22 : 0)), at.Y, r, opacity * shown, whole: true);
        }
    }

    private void Lines(DrawingContext dc, DiskMapItem item, double x, double? top, double center, double r, double opacity, bool whole)
    {
        var dark = ThemeManager.Current.Dark;
        Color ink = dark ? Color.FromRgb(0xF3, 0xF6, 0xFB) : Color.FromRgb(0x15, 0x19, 0x20), quiet = dark ? Color.FromRgb(0xD3, 0xDA, 0xE6) : Color.FromRgb(0x44, 0x4C, 0x5A);
        var size = item.IsDisk ? 16.0 : r > 60 ? 15 : 13;
        var names = new List<string> { item.Name };
        double Wide(string s) => WidthOf(s, size, true);
        // Il titolo di una sfera aperta sta su una riga: un nome lunghissimo non attraversa le sfere vicine.
        if (whole) names = [Short(item.Name, size, true, Math.Clamp(r * 1.6, 220, Math.Max(220, ActualWidth * 0.45)), 4) is { Length: > 0 } title ? title : item.Name[..Math.Min(4, item.Name.Length)] + "…"];
        // Sotto una sfera piccola il nome può sporgere, ma non attraversare le vicine.
        else if (top is not null) names = [Short(item.Name, size, true, Math.Max(150, r * 3), 4) is { Length: > 0 } below ? below : item.Name];
        else if (top is null && Wide(item.Name) > r * 1.75)
        {
            names = [""];
            foreach (var word in item.Name.Split(' '))
                if (names[^1].Length == 0) names[^1] = word;
                else if (Wide(names[^1] + " " + word) <= r * 1.7) names[^1] += " " + word;
                else names.Add(word);
            // Una parola sola più larga della sfera (un nome di cartella lungo) si accorcia.
            for (var i = 0; i < names.Count; i++)
                if (Short(names[i], size, true, r * 1.85, 4) is { Length: > 0 } cut) names[i] = cut;
                else names[i] = names[i][..Math.Min(4, names[i].Length)] + "…";
            if (names.Count > 3) names = [names[0], names[1], names[2].TrimEnd('…') + "…"];
        }
        var numbers = ByteFormat.Format(item.Size) + (item.Used is { } used && !whole ? $" · {used * 100:0}%" : "")
            + (item.Folder is { } folder ? " · " + L.N("common.files", folder.Files) : "");
        double line = size + 4, height = names.Count * line + 16 + (item.Labels.Count > 0 ? 22 : 0);
        var y = top ?? center - height / 2;
        var width = Math.Max(names.Max(Wide), WidthOf(numbers, 12, false));
        if (item.Labels.Count > 0) width = Math.Max(width, TagsWidth(item.Labels));
        // Il titolo di una sfera aperta e i dischi passano davanti alle sfere chiuse; fra queste, la più grande.
        var weight = r + (whole ? 20000 : item.IsDisk ? 10000 : 0);
        _plans.Add(new(item, names, numbers, x, y, size, opacity, new MapBox(x - width / 2, y, width, height), weight));
    }

    private sealed record LabelPlan(DiskMapItem Item, List<string> Names, string Numbers, double X, double Top, double Size, double Opacity, MapBox Box, double Weight);

    private readonly List<LabelPlan> _plans = new();

    private void Paint(DrawingContext dc, LabelPlan plan)
    {
        var dark = ThemeManager.Current.Dark;
        Color ink = dark ? Color.FromRgb(0xF3, 0xF6, 0xFB) : Color.FromRgb(0x15, 0x19, 0x20), quiet = dark ? Color.FromRgb(0xD3, 0xDA, 0xE6) : Color.FromRgb(0x44, 0x4C, 0x5A);
        var y = plan.Top;
        dc.PushOpacity(plan.Opacity);
        foreach (var name in plan.Names)
        {
            Write(dc, name, plan.X, y, plan.Size, true, ink);
            y += plan.Size + 4;
        }
        Write(dc, plan.Numbers, plan.X, y, 12, false, quiet);
        y += 19;
        if (plan.Item.Labels.Count > 0) DrawTags(dc, plan.Item.Labels, plan.X, y);
        dc.Pop();
    }

    private double TagsWidth(IReadOnlyList<DiskMapLabel> labels)
    {
        var widths = labels.Where(l => l.Text.Trim().Length > 0).Select(l => TextOf(l.Text.Trim(), 11.5, true, Colors.White, edged: false).Text.Width + 16).ToList();
        return widths.Sum() + 4 * Math.Max(0, widths.Count - 1);
    }

    private void DrawTags(DrawingContext dc, IReadOnlyList<DiskMapLabel> labels, double x, double y)
    {
        var tags = labels.Where(l => l.Text.Trim().Length > 0).Select(l =>
        {
            var back = ColorMenu.Parse(l.Color) ?? DiskMapLabel.Start;
            var ink = 0.299 * back.R + 0.587 * back.G + 0.114 * back.B > 140 ? Color.FromRgb(0x0B, 0x0E, 0x13) : Colors.White;
            return (Back: back, TextOf(l.Text.Trim(), 11.5, true, ink, edged: false).Text);
        }).ToList();
        x -= (tags.Sum(t => t.Text.Width + 16) + 4 * (tags.Count - 1)) / 2;
        foreach (var (back, text) in tags)
        {
            dc.DrawRoundedRectangle(ChartShapes.Solid(back), null, new Rect(x, y, text.Width + 16, 19), 9.5, 9.5);
            dc.DrawText(text, new Point(x + 8, y + (19 - text.Height) / 2));
            x += text.Width + 20;
        }
    }
}
