namespace IntExt.Core.Disks;

/// <summary>Un punto della mappa dei dischi, nelle unità della mappa (a zoom 1 sono pixel).</summary>
public readonly record struct MapPoint(double X, double Y)
{
    public double DistanceTo(MapPoint other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));
}

/// <summary>Una partizione sulla mappa: la sfera attaccata al suo disco. Home è il posto di partenza, rispetto al centro del disco.</summary>
public sealed record MapPart(string Key, PartitionDto Partition, double Radius, MapPoint Home)
{
    /// <summary>Le partizioni che Windows tiene nascoste: piccole molecole, qualunque sia la loro misura.</summary>
    public bool Small => DiskMap.IsSmall(Partition);
}

/// <summary>Un disco sulla mappa, il nucleo. Reach: quanto spazio serve attorno al centro per lui e le sue sfere.</summary>
public sealed record MapDisk(string Key, PhysicalDiskDto Disk, double Radius, double Reach, IReadOnlyList<MapPart> Parts);

/// <summary>
/// Pagina Sistema · Dischi · Mappa: misure e posti di partenza. Si guarda prima il disco e poi il volume: i dischi si
/// confrontano fra loro per capacità, i volumi fra loro, e nessun volume è mai disegnato più grande di un disco, anche
/// quando contiene di più (un volume da 1,4 TB resta più piccolo di un disco da 1 TB).
/// </summary>
public static class DiskMap
{
    public const double MinDiskRadius = 70, MaxDiskRadius = 118;
    public const double MinPartRadius = 20, MaxPartRadius = 64, SmallRadius = 8;

    private const double Link = 46;          // spazio vuoto fra il disco e una sua sfera
    private const double Gap = 26;           // spazio vuoto fra due sfere vicine
    private const double SmallLabelRoom = 30; // una molecola porta il nome sotto di sé
    private const long SmallSize = 2L * 1024 * 1024 * 1024;

    public static bool IsSmall(PartitionDto p) => p.Kind switch
    {
        PartitionKind.Efi or PartitionKind.Reserved or PartitionKind.Recovery => true,
        // «Riservato per il sistema» dei dischi MBR, e i piccoli vuoti in fondo al disco.
        _ => p.Root is null && p.SizeBytes < SmallSize,
    };

    public static double DiskRadius(long size, long largest) =>
        MinDiskRadius + (MaxDiskRadius - MinDiskRadius) * Math.Sqrt(Share(size, largest));

    public static double PartRadius(PartitionDto p, long largest) =>
        IsSmall(p) ? SmallRadius : Math.Max(MinPartRadius, MaxPartRadius * Math.Sqrt(Share(p.SizeBytes, largest)));

    private static double Share(long size, long largest) => largest <= 0 ? 0 : Math.Clamp((double)size / largest, 0, 1);

    /// <summary>I dischi da mostrare, nell'ordine di Windows. Un lettore di schede vuoto (grandezza zero) non compare.</summary>
    public static IReadOnlyList<MapDisk> Build(DisksDto data)
    {
        var disks = data.Disks.Select(d => (Disk: d, Parts: PartsOf(d, data.Volumes), Size: SizeOf(d, data.Volumes)))
            .Where(d => d.Size > 0).OrderBy(d => d.Disk.Number).ToList();
        if (disks.Count == 0) return [];
        var largestDisk = disks.Max(d => d.Size);
        var largestPart = disks.SelectMany(d => d.Parts).Where(p => !IsSmall(p)).Select(p => p.SizeBytes).DefaultIfEmpty(0).Max();

        var result = new List<MapDisk>();
        var keys = new HashSet<string>();
        foreach (var (disk, parts, size) in disks)
        {
            var key = Unique(keys, KeyOf(disk, parts));
            var partKeys = new HashSet<string>();
            var radius = DiskRadius(size, largestDisk);
            var placed = Ring(radius, parts.Select(p => (PartRadius(p, largestPart), IsSmall(p))).ToList(), start: -2.4 + result.Count * 1.3);
            var mapped = parts.Select((p, i) => new MapPart(key + "/" + Unique(partKeys, p.Key), p, PartRadius(p, largestPart), placed[i])).ToList();
            var reach = mapped.Select(p => p.Home.DistanceTo(default) + (p.Small ? SmallLabelRoom : p.Radius)).Append(radius).Max();
            result.Add(new MapDisk(key, disk with { SizeBytes = size }, radius, reach, mapped));
        }
        return result;
    }

    /// <summary>
    /// Come si riconosce lo stesso disco quando torna: modello e numero di serie. Una chiavetta che non ne ha uno si
    /// riconosce dal codice del suo volume, che cambia quando la si formatta.
    /// </summary>
    public static string KeyOf(PhysicalDiskDto disk, IReadOnlyList<PartitionDto> parts) =>
        string.IsNullOrWhiteSpace(disk.Serial) && parts.Select(p => p.VolumeSerial).FirstOrDefault(s => s is not null) is { } volume
            ? $"{disk.Model}~{volume}" : disk.Key;

    /// <summary>Due chiavette uguali che dichiarano lo stesso numero di serie restano due dischi.</summary>
    private static string Unique(HashSet<string> taken, string key)
    {
        var name = key;
        for (var n = 2; !taken.Add(name); n++) name = $"{key} ({n})";
        return name;
    }

    private static long SizeOf(PhysicalDiskDto disk, IReadOnlyList<VolumeDto> volumes) =>
        disk.SizeBytes > 0 ? disk.SizeBytes : volumes.Where(v => v.DiskNumbers.Contains(disk.Number)).Sum(v => v.TotalBytes);

    /// <summary>Le partizioni lette dal servizio; se mancano (disco che non risponde), i volumi con una lettera.</summary>
    private static IReadOnlyList<PartitionDto> PartsOf(PhysicalDiskDto disk, IReadOnlyList<VolumeDto> volumes) =>
        disk.Partitions.Count > 0
            ? disk.Partitions
            : volumes.Where(v => v.DiskNumbers.Contains(disk.Number)).Select(v => new PartitionDto(PartitionKind.Basic, 0, v.TotalBytes)
            {
                Root = v.Root, Label = v.Label, FileSystem = v.FileSystem, TotalBytes = v.TotalBytes, FreeBytes = v.FreeBytes,
                Id = v.Root, Spanned = v.DiskNumbers.Count > 1,
            }).ToList();

    /// <summary>Le sfere attorno al disco, nell'ordine in cui le partizioni stanno sul disco, senza toccarsi.</summary>
    private static MapPoint[] Ring(double disk, IReadOnlyList<(double Radius, bool Small)> parts, double start)
    {
        if (parts.Count == 0) return [];
        double Room((double Radius, bool Small) p) => (p.Small ? SmallLabelRoom : p.Radius) + Gap / 2;
        double[] half;
        var extra = 0.0;
        // Tante partizioni: l'anello si allarga finché ci stanno tutte.
        while (true)
        {
            half = parts.Select(p => Math.Asin(Math.Min(1, Room(p) / (disk + Link + extra + p.Radius)))).ToArray();
            if (half.Sum() <= Math.PI) break;
            extra += 20;
        }
        var slack = (2 * Math.PI - 2 * half.Sum()) / parts.Count;
        var points = new MapPoint[parts.Count];
        var angle = start;
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) angle += half[i - 1] + half[i] + slack;
            var distance = disk + Link + extra + parts[i].Radius;
            points[i] = new MapPoint(distance * Math.Cos(angle), distance * Math.Sin(angle));
        }
        return points;
    }

    /// <summary>
    /// Dove sta ogni disco. Quelli già a posto (<paramref name="known"/>: spostati a mano, o già a schermo) non si muovono;
    /// uno nuovo, come una chiavetta appena collegata, prende il posto libero più vicino. Senza nessun posto noto i dischi
    /// si dispongono in righe, nella forma che riempie meglio una finestra larga.
    /// </summary>
    public static IReadOnlyDictionary<string, MapPoint> Arrange(IReadOnlyList<MapDisk> disks, IReadOnlyDictionary<string, MapPoint> known)
    {
        var places = disks.Where(d => known.ContainsKey(d.Key)).ToDictionary(d => d.Key, d => known[d.Key]);
        if (places.Count == 0) return Rows(disks);
        foreach (var disk in disks.Where(d => !places.ContainsKey(d.Key)).ToList())
            places[disk.Key] = FreeSpot(disks.Where(d => places.ContainsKey(d.Key)).Select(d => (places[d.Key], d.Reach)).ToList(), disk.Reach);
        return places;
    }

    private const double Shape = 1.7, Space = 24;

    private static Dictionary<string, MapPoint> Rows(IReadOnlyList<MapDisk> disks)
    {
        Dictionary<string, MapPoint> best = [];
        var bestScale = 0.0;
        for (var rows = 1; rows <= disks.Count; rows++)
        {
            var perRow = (int)Math.Ceiling(disks.Count / (double)rows);
            var lines = disks.Chunk(perRow).ToList();
            var width = lines.Max(l => l.Sum(d => 2 * d.Reach + Space));
            var height = lines.Sum(l => 2 * l.Max(d => d.Reach) + Space);
            var scale = Math.Min(Shape / width, 1 / height);
            if (scale <= bestScale) continue;
            bestScale = scale;
            best = [];
            var y = -height / 2;
            foreach (var line in lines)
            {
                var tall = 2 * line.Max(d => d.Reach) + Space;
                var x = -line.Sum(d => 2 * d.Reach + Space) / 2;
                foreach (var d in line)
                {
                    best[d.Key] = new MapPoint(x + d.Reach + Space / 2, y + tall / 2);
                    x += 2 * d.Reach + Space;
                }
                y += tall;
            }
        }
        return best;
    }

    private static MapPoint FreeSpot(IReadOnlyList<(MapPoint At, double Reach)> taken, double reach)
    {
        var center = new MapPoint(taken.Average(t => t.At.X), taken.Average(t => t.At.Y));
        for (var distance = 0.0; ; distance += 20)
            for (var i = 0; i < 24; i++)
            {
                var angle = i * Math.PI / 12;
                var at = new MapPoint(center.X + Shape * distance * Math.Cos(angle), center.Y + distance * Math.Sin(angle));
                if (taken.All(t => t.At.DistanceTo(at) >= t.Reach + reach + Space / 2)) return at;
            }
    }

    // ---------------- Cartelle dentro un volume ----------------

    public const double MinFolderRadius = 0.09;

    /// <summary>
    /// Cerchi dentro un cerchio di raggio 1, con l'area in proporzione alla grandezza: <paramref name="capacity"/> è la
    /// grandezza di chi li contiene, così in un volume quasi vuoto le cartelle si vedono piccole.
    /// </summary>
    public static (MapPoint At, double Radius)[] Pack(IReadOnlyList<long> sizes, long capacity)
    {
        var scale = 0.8 / Math.Sqrt(Math.Max(1, Math.Max(capacity, sizes.Sum(s => (double)s) * 1.35)));
        var r = sizes.Select(s => Math.Max(MinFolderRadius, scale * Math.Sqrt(Math.Max(0, s)))).ToArray();
        // Tante cartelle alla misura minima possono non starci: si stringono tutte insieme.
        var area = r.Sum(x => x * x);
        if (area > 0.62) for (var i = 0; i < r.Length; i++) r[i] *= Math.Sqrt(0.62 / area);
        var x = new double[r.Length];
        var y = new double[r.Length];
        for (var i = 0; i < r.Length; i++) (x[i], y[i]) = (0.5 * Math.Cos(i * 2.4 + 0.6), 0.5 * Math.Sin(i * 2.4 + 0.6));
        for (var turn = 0; turn < 500; turn++)
            for (var i = 0; i < r.Length; i++)
            {
                x[i] *= 0.995;
                y[i] *= 0.995;
                for (var j = i + 1; j < r.Length; j++)
                {
                    double dx = x[j] - x[i], dy = y[j] - y[i];
                    var q = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy));
                    var over = r[i] + r[j] + 0.03 - q;
                    if (over <= 0) continue;
                    x[i] -= dx / q * over / 2;
                    y[i] -= dy / q * over / 2;
                    x[j] += dx / q * over / 2;
                    y[j] += dy / q * over / 2;
                }
                var far = Math.Sqrt(x[i] * x[i] + y[i] * y[i]);
                var edge = 0.96 - r[i];
                if (far > edge) (x[i], y[i]) = (x[i] * edge / far, y[i] * edge / far);
            }
        return r.Select((radius, i) => (new MapPoint(x[i], y[i]), radius)).ToArray();
    }

    /// <summary>Le cartelle più grandi di un elenco, con le altre riunite in una voce sola che non si apre. I file sciolti restano fuori.</summary>
    public static IReadOnlyList<FolderEntryDto> Biggest(IReadOnlyList<FolderEntryDto> folders, int max = 14)
    {
        // I file che stanno direttamente nella cartella non sono una sfera: si leggono nell'elenco della cartella.
        // Anche le cartelle vuote sono cartelle: si vedono, alla misura minima.
        var sorted = folders.Where(f => f.Name != FolderEntryDto.FilesHere).OrderByDescending(f => f.Bytes).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (sorted.Count <= max) return sorted;
        var rest = sorted.Skip(max - 1).ToList();
        return [.. sorted.Take(max - 1), new FolderEntryDto(L.T("disk-map.others", rest.Count), rest.Sum(f => f.Bytes), rest.Sum(f => f.Files), IsFilesHere: true)];
    }
}

/// <summary>Il rettangolo che una scritta occupa sulla mappa.</summary>
public readonly record struct MapBox(double X, double Y, double Width, double Height)
{
    public bool Touches(MapBox other, double gap = 0) =>
        X < other.X + other.Width + gap && other.X < X + Width + gap && Y < other.Y + other.Height + gap && other.Y < Y + Height + gap;
}

/// <summary>Gli stili della mappa dei dischi, scelti in «Personalizza». I primi tre sono lo stesso grafo disegnato in modo diverso.</summary>
public static class DiskMapStyles
{
    public const string Spheres = "spheres", Rings = "rings", Crystals = "crystals", Tiles = "tiles";

    public static (string Id, string Name)[] All => [(Spheres, L.T("disk-map.spheres")), (Rings, L.T("disk-map.rings")), (Crystals, L.T("disk-map.crystals")), (Tiles, L.T("disk-map.tiles"))];

    /// <summary>Uno stile sconosciuto o mancante (impostazioni di un'altra versione) vale Sfere.</summary>
    public static string Normalize(string? id) => All.Any(s => s.Id == id) ? id! : Spheres;
}

/// <summary>Lo stile «Mattonelle»: ogni disco un rettangolo, diviso fra partizioni e cartelle in proporzione allo spazio.</summary>
public static class DiskTiles
{
    /// <summary>Lato della mattonella del disco più grande, nelle unità della mappa, e spazio fra due dischi.</summary>
    public const double Side = 420, Gap = 28, MinSide = 110;

    /// <summary>Parte minima di un disco data a una partizione: quelle nascoste, di pochi MB, devono restare visibili.</summary>
    public const double MinShare = 0.035;

    /// <summary>I dischi in fila, dal primo: l'area segue la capacità, allineati in basso.</summary>
    public static MapBox[] Disks(IReadOnlyList<long> sizes)
    {
        var boxes = new MapBox[sizes.Count];
        if (sizes.Count == 0) return boxes;
        var largest = Math.Max(1, sizes.Max());
        double x = 0;
        for (var i = 0; i < sizes.Count; i++)
        {
            var side = Math.Max(MinSide, Side * Math.Sqrt((double)Math.Max(0, sizes[i]) / largest));
            boxes[i] = new MapBox(x, Side - side, side, side);
            x += side + Gap;
        }
        return boxes;
    }

    /// <summary>I pesi delle partizioni di un disco: la dimensione, ma mai meno della parte minima.</summary>
    public static double[] PartWeights(IReadOnlyList<long> sizes)
    {
        var total = Math.Max(1.0, sizes.Sum(s => (double)Math.Max(0, s)));
        return sizes.Select(s => Math.Max(Math.Max(0, s) / total, MinShare)).ToArray();
    }

    /// <summary>
    /// Divide un rettangolo in mattonelle con l'area in proporzione ai pesi, tenendole più quadrate possibile. Il risultato
    /// è nell'ordine dei pesi; un peso nullo ha una mattonella vuota.
    /// </summary>
    public static MapBox[] Split(IReadOnlyList<double> weights, MapBox area)
    {
        var boxes = new MapBox[weights.Count];
        var total = weights.Sum(w => Math.Max(0, w));
        if (total <= 0 || area.Width <= 0 || area.Height <= 0) return boxes;
        var order = Enumerable.Range(0, weights.Count).Where(i => weights[i] > 0).OrderByDescending(i => weights[i]).ToList();
        var scale = area.Width * area.Height / total;
        var (x, y, w, h) = (area.X, area.Y, area.Width, area.Height);
        var next = 0;
        while (next < order.Count)
        {
            var side = Math.Min(w, h);
            var row = new List<int>();
            double sum = 0, worst = double.MaxValue, first = 0;
            while (next < order.Count)
            {
                var a = weights[order[next]] * scale;
                if (row.Count == 0) first = a;
                var grown = sum + a;
                var ratio = Math.Max(side * side * first / (grown * grown), grown * grown / (side * side * a));
                if (row.Count > 0 && ratio > worst) break;
                row.Add(order[next++]);
                (sum, worst) = (grown, ratio);
            }
            // L'ultima fila prende tutto lo spazio rimasto: gli arrotondamenti non lasciano fessure.
            var thick = next >= order.Count ? (w >= h ? w : h) : sum / side;
            double along = 0;
            foreach (var i in row)
            {
                var length = weights[i] * scale / sum * side;
                boxes[i] = w >= h ? new MapBox(x, y + along, thick, length) : new MapBox(x + along, y, length, thick);
                along += length;
            }
            if (w >= h) (x, w) = (x + thick, w - thick);
            else (y, h) = (y + thick, h - thick);
        }
        return boxes;
    }

    /// <summary>La parte di una mattonella lasciata al contenuto: sotto la riga del nome, con un piccolo margine.</summary>
    public static MapBox Inside(MapBox tile) => new(tile.X + tile.Width * 0.03, tile.Y + tile.Height * 0.15, tile.Width * 0.94, tile.Height * 0.82);
}

/// <summary>Quali scritte della mappa mostrare quando non c'è posto per tutte.</summary>
public static class DiskMapLabels
{
    /// <summary>
    /// Passano prima le scritte obbligate (la sfera scelta, quella sotto il mouse), poi le altre dalla più importante: una
    /// scritta che ne coprirebbe una già passata resta nascosta. Le obbligate si mostrano sempre.
    /// </summary>
    public static bool[] Fit(IReadOnlyList<(MapBox Box, double Weight, bool Must)> labels, double gap = 2)
    {
        var shown = new bool[labels.Count];
        var placed = new List<MapBox>();
        foreach (var i in Enumerable.Range(0, labels.Count).OrderByDescending(i => labels[i].Must).ThenByDescending(i => labels[i].Weight))
        {
            var (box, _, must) = labels[i];
            if (!must && placed.Any(p => p.Touches(box, gap))) continue;
            shown[i] = true;
            placed.Add(box);
        }
        return shown;
    }
}

/// <summary>Nomi e spiegazioni, in parole semplici, di ciò che la mappa dei dischi mostra.</summary>
public static class DiskMapText
{
    /// <summary>Quando è finita l'analisi: "alle 17:51" se è di oggi, altrimenti anche il giorno ("ieri alle 17:51", "il 28/12 alle 17:51").</summary>
    public static string ReadAt(DateTime finished, DateTime now)
    {
        var clock = finished.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return (now.Date - finished.Date).Days switch
        {
            0 => L.T("disk-map.at", clock),
            1 => L.T("disk-map.yesterday-at", clock),
            _ => L.T("disk-map.on-at", finished.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture), clock),
        };
    }

    public static string NameOf(PhysicalDiskDto disk) => disk.Bus == "USB" ? L.T("disk-map.disk-usb", disk.Number) : L.T("disk-map.disk", disk.Number);

    public static string NameOf(PartitionDto p) => p switch
    {
        { Root: { } root } => p.Label is { } label ? $"{root.TrimEnd('\\')} {label}" : root.TrimEnd('\\'),
        { Kind: PartitionKind.Efi } => L.T("disk-map.boot"),
        { Kind: PartitionKind.Reserved } => L.T("disk-map.reserved"),
        { Kind: PartitionKind.Recovery } => L.T("disk-map.recovery"),
        { Kind: PartitionKind.Unallocated } => L.T("disk-map.unallocated"),
        { Label: { } label } => label,
        { Kind: PartitionKind.Linux } => "Linux",
        { Kind: PartitionKind.Dynamic } => L.T("disk-map.dynamic-disk"),
        { Kind: PartitionKind.StorageSpaces } => L.T("disk-map.storage-spaces"),
        { Kind: PartitionKind.Basic } => L.T("disk-map.no-letter"),
        _ => p.Name ?? L.T("disk-map.other-partition"),
    };

    public static string Explain(PartitionDto p, bool system) => p switch
    {
        { Kind: PartitionKind.Efi } => L.T("disk-map.files-that-start-windows-its-hidden"),
        { Kind: PartitionKind.Reserved } => L.T("disk-map.small-space-that-windows-keeps-for"),
        { Kind: PartitionKind.Recovery } => L.T("disk-map.tools-pc-uses-to-repair-itself"),
        { Kind: PartitionKind.Unallocated } => L.T("disk-map.space-that-doesnt-belong-to-any"),
        { Kind: PartitionKind.Linux } => L.T("disk-map.linux-partition-windows-cant-read-whats"),
        { Kind: PartitionKind.Dynamic } => L.T("disk-map.space-that-windows-manages-as-dynamic"),
        { Kind: PartitionKind.StorageSpaces } => L.T("disk-map.space-pooled-with-other-disks-by"),
        { Kind: PartitionKind.Other } => L.T("disk-map.partition-created-by-another-system-or"),
        { Spanned: true } => L.T("disk-map.volume-spread-over-several-disks-total"),
        { Root: null } => L.T("disk-map.partition-without-letter-windows-doesnt-show"),
        { FileSystem: null } => L.T("disk-map.windows-cant-read-whats-in-it"),
        _ when system => L.T("disk-map.windows-volume-system-programs-and-user"),
        _ => L.T("disk-map.data-volume"),
    };
}

/// <summary>Cartelle e file della mappa come percorsi di Windows: per aprirli in Esplora file e per l'elenco dei file più grandi.</summary>
public static class DiskFiles
{
    /// <summary>Quanti file più grandi si mostrano nel pannello dei dettagli.</summary>
    public const int Shown = 5;

    /// <summary>Il percorso intero di una cartella dell'analisi: la radice del volume ("C:\") più il percorso dentro il volume.</summary>
    public static string FullPath(string root, string inside)
    {
        var start = root.TrimEnd('\\', '/');
        var rest = inside.Replace('/', '\\').Trim('\\');
        return rest.Length == 0 ? start + "\\" : start + "\\" + rest;
    }

    /// <summary>
    /// I file più grandi che stanno dentro una cartella, dal più grande: si cercano fra quelli che l'analisi tiene per tutto
    /// il volume. Con <paramref name="looseOnly"/> solo quelli direttamente nella cartella, non nelle sue sottocartelle.
    /// </summary>
    public static IReadOnlyList<LargeFileDto> Under(IReadOnlyList<LargeFileDto> largest, string folder, bool looseOnly = false, int max = Shown)
    {
        var start = folder.TrimEnd('\\', '/') + "\\";
        return largest
            .Where(f => f.Path.Length > start.Length && f.Path.StartsWith(start, StringComparison.OrdinalIgnoreCase)
                        && (!looseOnly || f.Path.IndexOf('\\', start.Length) < 0))
            .OrderByDescending(f => f.Bytes)
            .Take(max)
            .ToList();
    }

    /// <summary>Quanti file elenca al massimo l'elenco di una cartella.</summary>
    public const int Listed = 200;

    /// <summary>
    /// I file che stanno direttamente in una cartella, dal più grande, letti adesso dal disco (solo nomi e dimensioni).
    /// <c>Total</c> dice quanti sono in tutto, anche oltre <paramref name="max"/>. Una cartella che non si lascia leggere
    /// dà l'errore di Windows a chi chiama.
    /// </summary>
    public static (IReadOnlyList<LargeFileDto> Files, int Total) Direct(string folder, int max = Listed)
    {
        var all = new DirectoryInfo(folder)
            .EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
            .Select(f => new LargeFileDto(f.FullName, f.Length, f.LastWriteTimeUtc))
            .ToList();
        return (all.OrderByDescending(f => f.Bytes).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Take(max).ToList(), all.Count);
    }

    /// <summary>Gli argomenti per Esplora file: apre la cartella, oppure (con <paramref name="select"/>) quella che contiene il file, con il file scelto.</summary>
    public static string ExplorerArguments(string path, bool select) => select ? $"/select,\"{path}\"" : $"\"{path}\"";
}
