using IntExt.Core.Blacklists;
using IntExt.Core.Disks;
using IntExt.Core.Hardware;
using IntExt.Core.Ipc;
using IntExt.Core.Lan;
using IntExt.Core.Sensors;
using IntExt.Core.SystemServices;
using IntExt.Windows.SystemMetrics;

namespace IntExt.App;

/// <summary>
/// Dati d'esempio per la prova con le foto (<c>--self-test-layout</c>): quello che il servizio, i sensori, i dischi, la
/// scheda video, la batteria e il Wi-Fi direbbero su un portatile qualunque. Sul PC della build non c'è niente di tutto
/// questo e le pagine restano vuote: le rifiniture che si vedono solo con i dati (un elenco che scorre, uno stato accanto
/// a un nome, un numero dell'asse dietro una linea) non si potevano fotografare.
/// Nomi e indirizzi sono inventati: indirizzi riservati alla documentazione (RFC 5737, RFC 7042) e domini example.*.
/// Niente di questa classe gira nell'uso normale: la accende solo la prova, e la spegne prima di finire.
/// </summary>
internal static class ExampleData
{
    private static readonly Lock Gate = new();

    /// <summary>Un'onda lenta con un po' di rumore, uguale a ogni giro: fra 0 e 1.</summary>
    private static double Wave(int step, int seed, double period = 40)
    {
        var slow = 0.5 + 0.5 * Math.Sin((step + seed * 7) * 2 * Math.PI / period);
        var noise = (step * 7919L + seed * 104729L) % 1000 / 1000.0;
        return Math.Clamp(0.78 * slow + 0.22 * noise, 0, 1);
    }

    // ---------------- Prove della linea Internet ----------------

    public static readonly double[] SpeedDown = [210, 690, 884, 921, 935, 938, 929, 936, 938, 931, 937, 934], SpeedUp = [120, 390, 472, 488, 495, 491, 486, 494, 497, 489, 493, 490];

    /// <summary>Indirizzo inventato (RFC 5737) del server delle prove d'esempio.</summary>
    public static readonly System.Net.IPAddress SpeedServer = System.Net.IPAddress.Parse("192.0.2.44");

    /// <summary>Tre prove della linea, dalla più vecchia: via cavo, in Wi-Fi, e una con l'upload non misurato.</summary>
    public static IEnumerable<(DateTimeOffset Time, IntExt.Core.NetOps.Iperf.InternetServer Server, IntExt.Core.NetOps.Iperf.InternetSpeedResult Result)> SpeedTests(DateTimeOffset now)
    {
        IntExt.Core.NetOps.Iperf.InternetSpeedResult Test(int server, double scale, double idle, double loaded, LinkKind link, long bps, string label, bool upload = true)
        {
            var s = IntExt.Core.NetOps.Iperf.InternetServers.All[server];
            double[] down = [.. SpeedDown.Select(v => v * scale)], up = upload ? [.. SpeedUp.Select(v => v * scale)] : [];
            return new()
            {
                ServerId = s.Id, City = s.City, Operator = s.Operator, Address = SpeedServer.ToString(), Seconds = 10, Streams = 8,
                DownloadMbps = IntExt.Core.NetOps.Iperf.InternetSpeedTest.Average(down), DownloadPerSecond = down, BytesReceived = (long)(down.Sum() * 125_000),
                UploadMbps = upload ? IntExt.Core.NetOps.Iperf.InternetSpeedTest.Average(up) : null, UploadPerSecond = up, BytesSent = (long)(up.Sum() * 125_000),
                IdlePingMs = idle, LoadedPingMs = loaded, Link = link, LinkBps = bps, OtherMbps = 4, OtherProgram = "backup.exe", Label = label,
            };
        }
        yield return (now.AddDays(-9), IntExt.Core.NetOps.Iperf.InternetServers.All[1], Test(1, 0.97, 24, 39, LinkKind.Ethernet, 1_000_000_000, "studio", upload: false));
        yield return (now.AddDays(-3), IntExt.Core.NetOps.Iperf.InternetServers.All[0], Test(0, 0.6, 21, 65, LinkKind.WiFi, 866_000_000, "divano"));
        yield return (now.AddMinutes(-20), IntExt.Core.NetOps.Iperf.InternetServers.All[0], Test(0, 1, 16, 31, LinkKind.Ethernet, 1_000_000_000, "studio, via cavo"));
    }

    // ---------------- Servizio ----------------

    /// <summary>
    /// Risposta d'esempio alle richieste di sola lettura che le pagine fotografate fanno al servizio, e all'analisi dello
    /// spazio (che qui non legge nessun disco); null per tutte le altre (comandi compresi), che vanno al servizio vero
    /// come sempre.
    /// </summary>
    public static IpcResponse? Answer(IpcRequest request)
    {
        lock (Gate)
            return request.Kind switch
            {
                IpcRequestKind.GetSnapshot => IpcResponse.Success(NextSnapshot()),
                IpcRequestKind.GetSensors => new IpcResponse(true) { Sensors = NextSensors() },
                IpcRequestKind.GetDisks => new IpcResponse(true) { Disks = Disks() },
                IpcRequestKind.GetServices => new IpcResponse(true) { Services = Services() },
                IpcRequestKind.StartDiskScan => StartScan(request.Text),
                IpcRequestKind.GetDiskScan => _scanRoot is { } root ? new IpcResponse(true) { DiskScan = Scan(root, request.Text ?? "") } : null,
                _ => null,
            };
    }

    /// <summary>Quante fotografie chiedere di fila per riempire i grafici del traffico (due secondi l'una).</summary>
    public const int WarmupSnapshots = 75;

    private sealed record Flow(string Program, int Pid, string Protocol, int LocalPort, string Address, int Port, string? Host, string State, double Down, double Up);

    // Velocità in byte al secondo: nessun programma arriva alla soglia degli avvisi di traffico (1 MB/s).
    private static readonly Flow[] Flows =
    [
        new("browser.exe", 4312, "TCP", 52144, "203.0.113.20", 443, "video.example.com", "ESTABLISHED", 262_000, 9_000),
        new("browser.exe", 4312, "TCP", 52150, "203.0.113.21", 443, "immagini.example.com", "ESTABLISHED", 41_000, 2_500),
        new("browser.exe", 4312, "UDP", 60112, "198.51.100.40", 443, "notizie.example.org", "", 18_000, 1_200),
        new("videochiamata.exe", 9020, "UDP", 50004, "198.51.100.77", 3478, "riunioni.example.net", "", 148_000, 126_000),
        new("musica.exe", 7716, "TCP", 52201, "192.0.2.61", 443, "audio.example.com", "ESTABLISHED", 96_000, 1_800),
        new("backup.exe", 6240, "TCP", 52230, "192.0.2.90", 443, "archivio.example.net", "ESTABLISHED", 3_200, 84_000),
        new("aggiornamenti.exe", 3380, "TCP", 52260, "203.0.113.150", 443, "download.example.com", "ESTABLISHED", 38_000, 900),
        new("posta.exe", 5108, "TCP", 52090, "198.51.100.12", 993, "imap.example.org", "ESTABLISHED", 2_100, 600),
        new("posta.exe", 5108, "TCP", 52095, "198.51.100.12", 587, "smtp.example.org", "TIME_WAIT", 0, 0),
        new("svchost.exe", 1432, "TCP", 49720, "192.0.2.4", 443, "servizi.example.net", "ESTABLISHED", 350, 280),
        new("svchost.exe", 1432, "UDP", 5353, "*", 0, null, "LISTENING", 0, 0),
    ];

    private static readonly long[] Sent = new long[Flows.Length];
    private static readonly long[] Received = new long[Flows.Length];
    private static int _snapshots;
    private static DateTimeOffset _clock;

    private static string? PathOf(string program) => program == "svchost.exe"
        ? @"C:\Windows\System32\svchost.exe"
        : $@"C:\Program Files\Esempio\{program}";

    /// <summary>
    /// La fotografia successiva. Il suo orologio avanza di due secondi a ogni richiesta, come gli aggiornamenti veri, e
    /// parte abbastanza indietro da arrivare ad adesso dopo <see cref="WarmupSnapshots"/> richieste: così la prova riempie
    /// i grafici del traffico senza aspettare. I contatori partono da zero e salgono soltanto, come quelli veri.
    /// </summary>
    private static Snapshot NextSnapshot()
    {
        var step = _snapshots++;
        _clock = step == 0 ? DateTimeOffset.Now.AddSeconds(-2 * WarmupSnapshots) : _clock.AddSeconds(2);
        var connections = new List<ConnectionDto>(Flows.Length);
        for (var i = 0; i < Flows.Length; i++)
        {
            var f = Flows[i];
            if (step > 0)
            {
                Received[i] += (long)(f.Down * 2 * (0.55 + 0.9 * Wave(step, i)));
                Sent[i] += (long)(f.Up * 2 * (0.55 + 0.9 * Wave(step, i + 31)));
            }
            var open = f.Address == "*"; // porta aperta senza un altro capo: il servizio non ne conta i byte
            connections.Add(new ConnectionDto(f.Protocol, open ? "0.0.0.0" : "192.168.1.20", f.LocalPort, f.Address, f.Port, f.State, f.Pid, f.Program,
                PathOf(f.Program), f.Host, open ? -1 : Sent[i], open ? -1 : Received[i], []));
        }
        var programs = connections
            .GroupBy(c => (c.ProcessName, c.ProcessPath))
            .Select(g => new ProgramTrafficDto(g.Key.ProcessName, g.Key.ProcessPath, g.Sum(c => Math.Max(0, c.BytesSent)), g.Sum(c => Math.Max(0, c.BytesReceived)), g.Count()))
            .OrderByDescending(p => p.BytesSent + p.BytesReceived)
            .ThenBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int[] ranges = [5, 1_412, 4_537, 518, 81_734];
        var lists = BlacklistSource.Defaults
            .Select((s, i) => new BlacklistStatusDto(s.DisplayName, ranges[i % ranges.Length], _clock.AddHours(-6 - i))
            {
                Id = s.Id, Kind = s.Kind, Category = s.Category, Reliability = s.Reliability, Description = s.Description,
                Mode = i == 0 ? ListMode.AutoBlock : ListMode.Alert,
            })
            .ToList();
        lists.Add(new BlacklistStatusDto(ManualBlacklist.Label, 3, null)
        {
            Id = ManualBlacklist.Id, Category = "Personale", Description = "Indirizzi, prefissi e domini aggiunti da te",
        });

        IReadOnlyList<VettedDto> vetted =
        [
            new("203.0.113.77", VettedStatus.Blocked, _clock.AddDays(-3), "tracciamento.example.net", "browser.exe", ["FireHOL level1"])
            {
                BlockedAttempts = 14, LastBlockedAttempt = _clock.AddMinutes(-42),
            },
            new("198.51.100.200", VettedStatus.Allowed, _clock.AddDays(-9), "cdn.example.org", "aggiornamenti.exe", ["Emerging Threats compromised"]),
        ];

        // Nessun alert in attesa: farebbe partire una notifica di Windows a ogni giro della prova.
        return new Snapshot(_clock, Elevated: true, TrafficCountersAvailable: true, connections, programs, [], vetted, lists)
        {
            EtwEventCount = 18_000 + step * 42L,
            EtwUdpEventCount = 5_200 + step * 11L,
            EtwRawEventCount = 21_000 + step * 50L,
            EtwSource = "esempio",
            BlockedAttemptsTotal = 61,
            BlockedAttemptsLastDay = 14,
            ProgramWatchEnabled = true,
        };
    }

    private static int _sensorReads;
    private static readonly float[] Lowest = new float[3];
    private static readonly float[] Highest = new float[3];

    /// <summary>
    /// Vero = il primo disco segna <see cref="HotDiskC"/> gradi, oltre la soglia consigliata: serve a fotografare la
    /// Panoramica di Sistema con un allarme in corso (il rosso deve andare sul disco, non sul componente più impegnato).
    /// </summary>
    public static bool HotDisk { get; set; }

    public const float HotDiskC = 71;

    /// <summary>
    /// Sensori di un portatile che non dice né la temperatura della scheda video né i giri delle ventole (capita spesso):
    /// processore e due dischi, sotto le soglie degli avvisi. A ogni lettura i valori si muovono un poco.
    /// </summary>
    private static SensorsDto NextSensors()
    {
        var step = _sensorReads++;
        SensorDto Reading(int i, string hardware, string type, string name, double low, double high, double period)
        {
            var value = HotDisk && i == 1 ? HotDiskC : (float)Math.Round(low + (high - low) * Wave(step, i + 3, period), 1);
            Lowest[i] = step == 0 ? value : Math.Min(Lowest[i], value);
            Highest[i] = step == 0 ? value : Math.Max(Highest[i], value);
            return new SensorDto(hardware, type, name, SensorGroups.Temperature, value, Lowest[i], Highest[i]);
        }
        return new SensorsDto(DateTimeOffset.Now, DriverInstalled: true,
        [
            Reading(0, "Processore d'esempio a 8 core", "Cpu", "Core (Tctl/Tdie)", 43, 61, 70),
            Reading(1, DiskNames[0], "Storage", "Temperature", 37, 42, 120),
            Reading(2, DiskNames[1], "Storage", "Temperature", 31, 34, 150),
        ], Error: null)
        {
            PowerWatts = Math.Round(9 + 14 * Wave(step, 9, 50), 1),
        };
    }

    // Il primo nome è lungo apposta: deve accorciarsi con i puntini e lasciare lo stato accanto a sé.
    private static readonly string[] DiskNames = ["Esempio NVMe SSD serie Professionale EX-1024-A7 con un nome di modello lungo", "Esempio SSD 500"];

    /// <summary>La chiavetta d'esempio è collegata: la prova la mette e la toglie, per guardare la mappa dei dischi.</summary>
    public static bool Stick { get; set; }

    private static DisksDto Disks()
    {
        var data = FixedDisks();
        if (!Stick) return data;
        const long gib = 1024L * 1024 * 1024, size = 58 * gib;
        return data with
        {
            Volumes = [.. data.Volumes, new VolumeDto(@"F:\", "Chiavetta", "exFAT", VolumeDto.Removable, size, 26 * gib, [2])],
            Disks =
            [
                .. data.Disks,
                new PhysicalDiskDto(2, "Esempio USB 64", null, "USB", IsSsd: false, Removable: true, size)
                {
                    Volumes = [@"F:\"], SmartProblem = "Disco USB: i dati SMART di solito non passano attraverso l'adattatore USB.",
                    Partitions = [new PartitionDto(PartitionKind.Basic, 0, size)
                        { Root = @"F:\", Label = "Chiavetta", FileSystem = "exFAT", TotalBytes = size, FreeBytes = 26 * gib, VolumeSerial = "0000E5E0" }],
                },
            ],
        };
    }

    private static DisksDto FixedDisks()
    {
        const long gb = 1000L * 1000 * 1000, gib = 1024L * 1024 * 1024, mib = 1024L * 1024;
        return new DisksDto(DateTimeOffset.Now,
        [
            new VolumeDto(@"C:\", "Windows", "NTFS", VolumeDto.Local, 951 * gib, 412 * gib, [0]),
            new VolumeDto(@"D:\", "Dati", "NTFS", VolumeDto.Local, 320 * gib, 144 * gib, [1]),
            new VolumeDto(@"E:\", "Foto", "NTFS", VolumeDto.Local, 100 * gib, 71 * gib, [1]),
        ],
        [
            new PhysicalDiskDto(0, DiskNames[0], "ESEMPIO-0001", "NVMe", IsSsd: true, Removable: false, 1024 * gb)
            {
                Volumes = [@"C:\"],
                Partitions =
                [
                    new PartitionDto(PartitionKind.Efi, mib, 100 * mib) { FileSystem = "FAT32", TotalBytes = 96 * mib, FreeBytes = 63 * mib, Id = "avvio" },
                    new PartitionDto(PartitionKind.Reserved, 101 * mib, 16 * mib) { Id = "riservata" },
                    new PartitionDto(PartitionKind.Basic, 117 * mib, 951 * gib)
                        { Root = @"C:\", Label = "Windows", FileSystem = "NTFS", TotalBytes = 951 * gib, FreeBytes = 412 * gib, Id = "sistema" },
                    new PartitionDto(PartitionKind.Recovery, 952 * gib, 750 * mib) { FileSystem = "NTFS", TotalBytes = 750 * mib, FreeBytes = 160 * mib, Id = "ripristino" },
                ],
                Level = DiskHealthLevel.Good,
                Smart = new SmartData
                {
                    PowerOnHours = 3_412, PowerCycles = 1_287, TemperatureC = 39, WearPercent = 4, AvailableSparePercent = 100,
                    AvailableSpareThreshold = 10, MediaErrors = 0, UnsafeShutdowns = 23, CriticalWarning = 0,
                    DataReadBytes = 18_400 * gb, DataWrittenBytes = 12_900 * gb,
                },
            },
            new PhysicalDiskDto(1, DiskNames[1], "ESEMPIO-0002", "SATA", IsSsd: true, Removable: false, 500 * gb)
            {
                Volumes = [@"D:\", @"E:\"],
                Partitions =
                [
                    new PartitionDto(PartitionKind.Reserved, mib, 16 * mib) { Id = "riservata" },
                    new PartitionDto(PartitionKind.Basic, 17 * mib, 320 * gib)
                        { Root = @"D:\", Label = "Dati", FileSystem = "NTFS", TotalBytes = 320 * gib, FreeBytes = 144 * gib, Id = "dati" },
                    new PartitionDto(PartitionKind.Basic, 321 * gib, 100 * gib)
                        { Root = @"E:\", Label = "Foto", FileSystem = "NTFS", TotalBytes = 100 * gib, FreeBytes = 71 * gib, Id = "foto" },
                    new PartitionDto(PartitionKind.Unallocated, 421 * gib, 44 * gib),
                ],
                Level = DiskHealthLevel.Good,
                Smart = new SmartData
                {
                    PowerOnHours = 9_870, PowerCycles = 2_140, TemperatureC = 33, WearPercent = 11, ReallocatedSectors = 0,
                    PendingSectors = 0, UncorrectableErrors = 0, CrcErrors = 0, DataWrittenBytes = 21_300 * gb,
                },
            },
        ]);
    }

    // ---------------- Analisi dello spazio ----------------

    /// <summary>Quanti livelli di cartelle ha la gerarchia lunga dell'analisi d'esempio.</summary>
    public const int DeepLevels = 14;

    private static readonly string[] LongParts = ["userexperience-desktop", "dual-hellofaceinstaller", "microsoft-windows-esempio", "winappsdk-vnext-runtime", "microsoft-edge-webview", "netfx4-esempio-servizi"];

    /// <summary>Un nome nello stile delle cartelle dei componenti di Windows: lungo, senza spazi, diverso dagli altri solo in fondo.</summary>
    private static string LongName(int i) => $"amd64_{LongParts[i % LongParts.Length]}_31bf3856ad364e35_10.0.26100.{9000 + i * 7}_none_{(uint)(i * 2654435761u):x8}{(uint)(i * 40503u + 77):x8}";

    private static string? _scanRoot;
    private static DateTimeOffset _scanStarted;

    private static IpcResponse StartScan(string? root)
    {
        _scanRoot = string.IsNullOrEmpty(root) ? @"C:\" : root;
        _scanStarted = DateTimeOffset.Now;
        return new IpcResponse(true);
    }

    /// <summary>
    /// L'analisi d'esempio di un volume, già finita quando la pagina la chiede. Quella di C: ha molte righe; quella di D:
    /// ne ha poche e con altri nomi, come un volume quasi vuoto che finisce subito: è il caso della 1.3.0, dove le righe
    /// dell'analisi di prima restavano a schermo sotto il titolo di quella nuova. Dentro «Archivio» c'è un secondo
    /// livello, per provare anche l'apertura di una cartella ad analisi finita.
    /// </summary>
    private static DiskScanDto Scan(string root, string path)
    {
        const long gb = 1000L * 1000 * 1000, mb = 1000L * 1000;
        var when = new DateTime(2026, 11, 3, 9, 30, 0, DateTimeKind.Utc);
        var first = root.StartsWith("C", StringComparison.OrdinalIgnoreCase);
        // Dentro «Video» una gerarchia lunga, per misurare la mappa quando si scende di molti livelli.
        const string deepStart = @"Utenti\Esempio\Video";
        var deep = first && path.StartsWith(deepStart, StringComparison.OrdinalIgnoreCase) ? path[deepStart.Length..].Count(c => c == '\\') : -1;
        IReadOnlyList<FolderEntryDto> children = deep is >= 0 and < DeepLevels
            ? Enumerable.Range(1, 12).Select(i => new FolderEntryDto($"Cartella {i}", (long)(142 * gb / Math.Pow(3, deep) * 0.9 / (i + 1.6)), 2_000 / (deep + 1) + 13 - i, HasChildren: deep + 1 < DeepLevels)).ToList()
            : deep >= DeepLevels ? []
            // Dentro «Windows» una cartella come WinSxS: duecento sottocartelle dai nomi lunghissimi e quasi uguali.
            : first && path.Equals("Windows", StringComparison.OrdinalIgnoreCase)
            ? [new("Componenti", 16 * gb, 123_302, HasChildren: true), new("System32", 9 * gb, 61_400), new("Caratteri", 2 * gb, 1_900), new(FolderEntryDto.FilesHere, 400 * mb, 85, IsFilesHere: true)]
            : first && path.Equals(@"Windows\Componenti", StringComparison.OrdinalIgnoreCase)
            ? Enumerable.Range(0, 201).Select(i => new FolderEntryDto(LongName(i), (long)(669 * mb / (1 + i * 0.35)), 900 - i * 3, HasChildren: true)).ToList()
            : first && path.StartsWith(@"Windows\Componenti\", StringComparison.OrdinalIgnoreCase)
            ? Enumerable.Range(0, 9).Select(i => new FolderEntryDto(i == 0 ? "Locales" : i == 1 ? "WidevineCdm" : LongName(300 + i), 128 * mb / (i + 1), 40 - i)).Append(new FolderEntryDto(FolderEntryDto.FilesHere, 504 * mb, 61, IsFilesHere: true)).ToList()
            : first && path.Equals("Utenti", StringComparison.OrdinalIgnoreCase)
            ? [new("Esempio", 296 * gb, 402_100, HasChildren: true), new("Pubblica", 22 * gb, 10_200, HasChildren: true)]
            : first && path.Equals(@"Utenti\Esempio", StringComparison.OrdinalIgnoreCase)
            ?
            [
                new("Video", 142 * gb, 1_930, HasChildren: true), new("Immagini", 88 * gb, 61_200), new("Download", 41 * gb, 870),
                new("Documenti", 25 * gb, 338_100),
            ]
            : first && path.Length > 0 ? [new("Esempio", 6 * gb, 1_100), new("Altro", 2 * gb, 140), new(FolderEntryDto.FilesHere, 1501 * mb, 4, IsFilesHere: true)]
            : first
            ?
            [
                new("Utenti", 318 * gb, 412_300, HasChildren: true),
                new("Programmi", 96 * gb, 188_400, HasChildren: true),
                new("Dati dei programmi", 64 * gb, 96_100, HasChildren: true),
                new("Windows", 31 * gb, 241_700, HasChildren: true),
                new("Ripristino", 9 * gb, 1_240, HasChildren: true),
                new("Cartella vuota", 0, 0),
                new(FolderEntryDto.FilesHere, 21 * gb, 6, IsFilesHere: true),
            ]
            : path.Equals("Archivio", StringComparison.OrdinalIgnoreCase)
                ? [new("2025", 70 * gb, 1), new("2024", 51 * gb, 1)]
                : [new("Archivio", 121 * gb, 2, HasChildren: true), new("Copie", 55 * gb, 1)];
        IReadOnlyList<ExtensionDto> types = first
            ?
            [
                new(".mp4", 142 * gb, 1_930), new(".jpg", 88 * gb, 61_200), new(".dll", 47 * gb, 122_800), new(".zip", 39 * gb, 870),
                new(".iso", 22 * gb, 4), new(".exe", 19 * gb, 9_450), new(".pdf", 12 * gb, 7_300), new(ExtensionDto.None, 8 * gb, 54_100),
            ]
            : [new(".zip", 121 * gb, 2), new(".img", 55 * gb, 1)];
        IReadOnlyList<LargeFileDto> largest = first
            ?
            [
                new(@"C:\pagefile.sys", 16 * gb, when), new(@"C:\Utenti\Esempio\Video\gita-in-montagna.mp4", 9_400 * mb, when.AddDays(-40)),
                new(@"C:\Utenti\Esempio\Download\sistema-esempio.iso", 6_100 * mb, when.AddDays(-12)),
                new(@"C:\hiberfil.sys", 5 * gb, when), new(@"C:\Utenti\Esempio\Documenti\archivio-foto.zip", 4_300 * mb, when.AddDays(-90)),
                new(@"C:\Programmi\Esempio\dati\mappe.bin", 3_800 * mb, when.AddDays(-200)),
            ]
            :
            [
                new(@"D:\Archivio\2025\copia-completa.zip", 70 * gb, when.AddDays(-5)), new(@"D:\Copie\disco-vecchio.img", 55 * gb, when.AddDays(-300)),
                new(@"D:\Archivio\2024\copia-completa.zip", 51 * gb, when.AddDays(-370)),
            ];
        var total = first ? 539 * gb : 176 * gb;
        var here = path.Length == 0 ? total : children.Sum(c => c.Bytes);
        return new DiskScanDto(root, DiskScanState.Done, _scanStarted, _scanStarted.AddSeconds(first ? 94 : 1),
            Files: first ? 946_746 : 3, Folders: first ? 118_204 : 4, Bytes: total, Inaccessible: first ? 3 : 0, LinksSkipped: first ? 12 : 0,
            Path: path, PathBytes: here, Children: children, Extensions: types, Largest: largest) { PathFolders = children.Count(c => !c.IsFilesHere) };
    }

    private static ServicesDto Services()
    {
        (string Name, string Display, bool Running, ServiceStartMode Mode)[] known =
        [
            ("Audiosrv", "Audio di Windows", true, ServiceStartMode.Automatic),
            ("BITS", "Servizio trasferimento intelligente in background", false, ServiceStartMode.Manual),
            ("Dhcp", "Client DHCP", true, ServiceStartMode.Automatic),
            ("Dnscache", "Client DNS", true, ServiceStartMode.Automatic),
            ("EventLog", "Registro eventi di Windows", true, ServiceStartMode.Automatic),
            ("LanmanWorkstation", "Workstation", true, ServiceStartMode.Automatic),
            ("mpssvc", "Windows Defender Firewall", true, ServiceStartMode.Automatic),
            ("Spooler", "Spooler di stampa", false, ServiceStartMode.Automatic),
            ("Themes", "Temi", true, ServiceStartMode.Automatic),
            ("W32Time", "Ora di Windows", false, ServiceStartMode.Manual),
            ("WSearch", "Windows Search", true, ServiceStartMode.AutomaticDelayed),
            ("wuauserv", "Windows Update", false, ServiceStartMode.Manual),
        ];
        var list = known
            .Select((k, i) => new ServiceDto(k.Name, k.Display, k.Running ? ServiceStatus.Running : ServiceStatus.Stopped, k.Mode, k.Running ? 900 + i * 44 : 0, [])
            {
                Description = $"Servizio d'esempio: {k.Display}.", Account = "LocalSystem", Path = @"C:\Windows\System32\svchost.exe -k esempio",
            })
            .ToList();
        for (var i = 1; i <= 30; i++)
        {
            var running = i % 4 != 0;
            var mode = i % 5 == 0 ? ServiceStartMode.Manual : i % 9 == 0 ? ServiceStartMode.Disabled : ServiceStartMode.Automatic;
            list.Add(new ServiceDto($"EsempioSvc{i:00}", $"Servizio d'esempio {i:00}", running ? ServiceStatus.Running : ServiceStatus.Stopped, mode, running ? 2_000 + i * 36 : 0, [])
            {
                Description = "Un servizio inventato per la prova con le foto.", Account = i % 3 == 0 ? "NT AUTHORITY\\LocalService" : "LocalSystem",
                Path = $@"C:\Program Files\Esempio\servizio{i:00}.exe",
            });
        }
        return new ServicesDto(DateTimeOffset.Now, list);
    }

    // ---------------- Scheda video ----------------

    private static int _gpuReads;

    /// <summary>
    /// Una scheda video integrata con la memoria condivisa in uso intorno a 512 MB: è il caso in cui la linea passava
    /// dietro il numero dell'asse in «Memoria della GPU».
    /// </summary>
    public static GpuSample NextGpu()
    {
        const long mb = 1024 * 1024;
        var step = Interlocked.Increment(ref _gpuReads);
        var use = 3 + 22 * Wave(step, 11, 45);
        var engines = new Dictionary<string, double>
        {
            ["3D"] = use, ["Copy"] = 1 + 5 * Wave(step, 12, 30), ["VideoDecode"] = 8 * Wave(step, 13, 60), ["VideoProcessing"] = 2 * Wave(step, 14, 25),
        };
        var adapter = new GpuAdapterSample("0x00000000_0x0000E5E1", "Grafica integrata d'esempio", GpuKind.Gpu, use, engines,
            DedicatedUsed: (long)((88 + 18 * Wave(step, 15, 80)) * mb), SharedUsed: (long)((470 + 90 * Wave(step, 16, 55)) * mb),
            DedicatedTotal: 128 * mb, SharedTotal: 7_936 * mb, Integrated: true);
        return new GpuSample([adapter], new Dictionary<int, double> { [Environment.ProcessId] = Math.Round(use * 0.7, 1), [4] = Math.Round(use * 0.2, 1) });
    }

    // ---------------- Batteria ----------------

    /// <summary>A batteria al 76%, con la riga di salute e cicli: il testo più lungo che la riga della Panoramica deve tenere.</summary>
    public static ((int Percent, bool Charging, TimeSpan? Left) Now, BatteryInfo.Report Report) Battery =>
        ((76, false, new TimeSpan(3, 5, 0)), new BatteryInfo.Report(56_000, 51_800, 39_400, -11_800, 212));

    // ---------------- Wi-Fi ----------------

    public const string Ssid = "Rete-Esempio";
    private static readonly string[] AccessPoints = ["00:00:5E:00:53:1A", "00:00:5E:00:53:2C", "00:00:5E:00:53:4F"];
    private static int _wifiReads;

    public static WifiReading NextWifi()
    {
        var step = Interlocked.Increment(ref _wifiReads);
        var dbm = (int)Math.Round(-64 + 9 * Wave(step, 21, 30));
        return new WifiReading
        {
            Time = DateTimeOffset.Now, Connected = true, Detailed = true, HasAdapter = true, Adapter = "Wi-Fi d'esempio AX",
            Ssid = Ssid, Bssid = AccessPoints[0], Rssi = dbm, Quality = Math.Clamp(2 * (dbm + 100), 0, 100), Bars = 4,
            Channel = 44, FrequencyMhz = 5220, ChannelWidthMhz = 80, Security = WifiSecurity.Wpa2Personal, Cipher = "CCMP",
            RxMbps = 866, TxMbps = 780, PhyType = 10,
        };
    }

    /// <summary>
    /// Eventi, reti conosciute e storico del segnale come dopo qualche giorno d'uso, aggiunti a quelli della sorveglianza
    /// (che ha già visto la rete d'esempio con la prima lettura). Restituisce come toglierli.
    /// </summary>
    public static Action AddWifiHistory(WifiWatch watch, DateTimeOffset now)
    {
        var data = watch.Data;
        WifiAccessPoint Ap(string bssid, int channel, int mhz, WifiSecurity security, double daysAgo) => new()
        {
            Bssid = bssid, Channel = channel, FrequencyMhz = mhz, Security = security, FirstSeen = now.AddDays(-daysAgo - 20), LastSeen = now.AddDays(-daysAgo), Known = true,
        };
        WifiNetwork Net(string ssid, double daysAgo, params WifiAccessPoint[] aps) => new()
        {
            Ssid = ssid, FirstSeen = now.AddDays(-daysAgo - 20), LastSeen = now.AddDays(-daysAgo), AccessPoints = [.. aps],
        };

        // La rete in uso ha tre access point (una rete mesh): gli altri due oltre a quello della lettura.
        var here = watch.Network(Ssid);
        var mesh = new[] { Ap(AccessPoints[1], 6, 2437, WifiSecurity.Wpa2Personal, 0.05), Ap(AccessPoints[2], 44, 5220, WifiSecurity.Wpa2Personal, 1) };
        here?.AccessPoints.AddRange(mesh);
        var networks = new List<WifiNetwork>
        {
            Net("Ufficio-Esempio-5G", 1, Ap("00:00:5E:00:53:70", 100, 5500, WifiSecurity.Wpa3Personal, 1), Ap("00:00:5E:00:53:71", 36, 5180, WifiSecurity.Wpa3Personal, 1)),
            Net("Bar-Esempio-Libero", 0.14, Ap("00:00:5E:00:53:80", 11, 2462, WifiSecurity.Open, 0.14)),
            Net("Hotspot del telefono d'esempio", 4, Ap("00:00:5E:00:53:90", 1, 2412, WifiSecurity.Wpa2Personal, 4)),
            Net("Ospiti-Esempio", 9, Ap("00:00:5E:00:53:A0", 6, 2437, WifiSecurity.Wpa2Personal, 9)),
            Net("Biblioteca-Esempio-con-un-nome-lungo", 16, Ap("00:00:5E:00:53:B0", 149, 5745, WifiSecurity.Wpa2Enterprise, 16)),
        };
        data.Networks.AddRange(networks);

        var events = new List<WifiEvent>();
        void Event(double minutesAgo, WifiEventKind kind, string ssid, string? bssid, string title, string text) =>
            events.Add(new WifiEvent { Id = data.NextId++, At = now.AddMinutes(-minutesAgo), Kind = kind, Ssid = ssid, Bssid = bssid, Title = title, Text = text });
        const string bar = "Bar-Esempio-Libero";
        Event(1_610, WifiEventKind.Connected, Ssid, AccessPoints[2], $"Collegato a {Ssid}", "5 GHz · WPA2");
        Event(1_490, WifiEventKind.ApChanged, Ssid, AccessPoints[0], "Cambio di access point", $"{WifiWatch.Tail(AccessPoints[2])} → {WifiWatch.Tail(AccessPoints[0])}, stessa rete");
        Event(196, WifiEventKind.Connected, bar, "00:00:5E:00:53:80", $"Collegato a {bar}", "2,4 GHz · nessuna (aperta) · rete mai vista prima");
        Event(196, WifiEventKind.OpenNetwork, bar, "00:00:5E:00:53:80", "Rete Wi-Fi aperta",
            $"{bar} non ha password: chi è vicino può leggere il traffico non cifrato. Meglio usare una VPN o l'hotspot del telefono.");
        Event(123, WifiEventKind.Disconnected, bar, "00:00:5E:00:53:80", "Wi-Fi scollegato", $"Non più collegato a {bar}.");
        Event(122, WifiEventKind.Connected, Ssid, AccessPoints[0], $"Collegato a {Ssid}", "5 GHz · WPA2");
        Event(70, WifiEventKind.ApChanged, Ssid, AccessPoints[1], "Cambio di access point",
            $"{WifiWatch.Tail(AccessPoints[0])} → {WifiWatch.Tail(AccessPoints[1])}, stessa rete, 5 GHz → 2,4 GHz");
        Event(34, WifiEventKind.WeakSignal, Ssid, AccessPoints[1], "Segnale Wi-Fi debole",
            $"{WifiSignal.Text(-79)} da più di {data.WeakSeconds} secondi su {Ssid}. La connessione può rallentare o cadere.");
        Event(31, WifiEventKind.SignalBack, Ssid, AccessPoints[1], "Segnale tornato buono", $"Segnale debole per 3 minuti, ora {WifiSignal.Text(-61)}.");
        Event(4, WifiEventKind.ApChanged, Ssid, AccessPoints[0], "Cambio di access point",
            $"{WifiWatch.Tail(AccessPoints[1])} → {WifiWatch.Tail(AccessPoints[0])}, stessa rete, 2,4 GHz → 5 GHz");
        data.Events.AddRange(events);

        // Venti ore di segnale, un punto al minuto, con il tratto debole di mezz'ora fa.
        var minutes = new List<WifiSample>();
        for (var m = 20 * 60; m >= 2; m--)
        {
            var dbm = m is >= 31 and <= 36 ? -79.0 : Math.Round(-66 + 12 * Wave(m, 23, 180), 1);
            minutes.Add(new WifiSample(now.AddMinutes(-m), dbm, dbm - 3));
        }
        data.Minutes.InsertRange(0, minutes);

        return () =>
        {
            data.Events.RemoveAll(e => events.Contains(e) || e.Ssid == Ssid);
            data.Networks.RemoveAll(n => networks.Contains(n) || n.Ssid == Ssid);
            data.Minutes.RemoveAll(minutes.Contains);
        };
    }

    /// <summary>Bersaglio inventato delle prove di latenza d'esempio.</summary>
    public const string LatencyTarget = "esempio.example.net";

    /// <summary>
    /// Tre gruppi di ping lontani giorni l'uno dall'altro, come chi prova la linea ogni tanto: per fotografare la latenza
    /// storica con i vuoti fra i gruppi. Il secondo gruppo ha un'ora disturbata. Rende ciò che serve a toglierli.
    /// </summary>
    public static Action AddLatencyHistory(IntExt.Core.NetOps.NetOpsLog log, DateTimeOffset now)
    {
        var added = new List<IntExt.Core.NetOps.NetOpsEntry>();
        void Group(double daysAgo, params double[] averages)
        {
            for (var i = 0; i < averages.Length; i++)
            {
                var avg = averages[i];
                var jitter = avg > 25 ? 14 : 2 + i % 3;
                added.Add(new IntExt.Core.NetOps.NetOpsEntry
                {
                    Time = now.AddDays(-daysAgo).AddMinutes(-10 * (averages.Length - i)), Tool = IntExt.Core.NetOps.NetTool.Ping, Target = LatencyTarget,
                    Summary = $"{avg:0} ms medi, 0% persi", Options = "10 ping", AvgMs = avg, MinMs = avg - jitter / 2.0, MaxMs = avg + jitter, LossPercent = 0,
                });
            }
        }
        Group(19, 15, 14, 16, 15, 17, 14, 15);
        Group(9, 16, 18, 34, 41, 29, 17, 15, 16);
        Group(0, 14, 15, 13, 16, 15, 14, 17, 15, 14);
        // Il registro tiene le prove dalla più recente.
        foreach (var e in added.OrderBy(e => e.Time)) log.Data.Entries.Insert(0, e);
        return () => log.Data.Entries.RemoveAll(added.Contains);
    }

    /// <summary>
    /// Traceroute ripetuto con perdite (indirizzi da documentazione): righe pulite, sotto la metà, dalla metà in su e un
    /// router intermedio che non risponde mai, che resta senza colore.
    /// </summary>
    public static List<IntExt.Core.NetOps.HopStats> LossyRoute()
    {
        var hops = new List<IntExt.Core.NetOps.HopStats>();
        foreach (var (address, name, ms, lost) in new (string?, string?, double, int)[]
                 {
                     ("192.168.1.1", "router.example.net", 1, 0), ("192.0.2.1", "accesso.example.net", 9, 2), (null, null, 0, 10),
                     ("198.51.100.9", "transito.example.net", 18, 0), ("203.0.113.40", "nodo.example.net", 24, 6), ("203.0.113.77", LatencyTarget, 26, 3),
                 })
        {
            var hop = new IntExt.Core.NetOps.HopStats(hops.Count + 1) { HostName = name };
            for (var i = 0; i < 10; i++) hop.Add(i < 10 - lost ? address : null, ms + i % 3, address == "203.0.113.77");
            hops.Add(hop);
        }
        return hops;
    }
}
