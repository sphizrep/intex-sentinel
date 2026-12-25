using System.Globalization;
using Microsoft.Data.Sqlite;

namespace IntExt.Core.Resources;

/// <summary>
/// Storico di sistema (CPU, memoria, disco, rete) e delle app più attive, su disco (SQLite). Solo sul PC, nessun dato esce.
/// Un minuto per riga per i primi <see cref="MinuteDays"/> giorni, poi un'ora per riga; oltre la conservazione si cancella.
/// Percentuali salvate in centesimi e memoria delle app in KB, come interi: righe piccole.
/// Thread-safe: una connessione, un lucchetto.
/// </summary>
public sealed class ResourceHistoryDatabase : IDisposable
{
    /// <summary>Giorni con un dato al minuto; dopo, i minuti diventano ore.</summary>
    public const int MinuteDays = 7;

    public const int DefaultRetentionDays = 90;
    public const int MinRetentionDays = 7;
    public const int MaxRetentionDays = 3650;

    private const double Pct = 100;     // percentuali in centesimi
    private const double Kb = 1024;     // memoria delle app in KB
    private const double Dw = 10;       // watt in decimi

    /// <summary>"Consumo stimato": n minuti, somma delle medie al minuto e massimo, in decimi di watt (tabelle a parte, aggiunte in 0.16.2).</summary>
    private const string Power = "(t INTEGER PRIMARY KEY, n INTEGER NOT NULL, w INTEGER NOT NULL, w_max INTEGER NOT NULL)";

    /// <summary>Scritture temporanee, permanenti e non classificate in byte, n minuti con l'ascolto attivo (tabelle aggiunte in 0.16.9).</summary>
    private const string Writes = "(t INTEGER PRIMARY KEY, n INTEGER NOT NULL, tmp INTEGER NOT NULL, perm INTEGER NOT NULL, unk INTEGER NOT NULL)";

    /// <summary>GPU: n minuti, somma delle medie al minuto e picco, in centesimi di punto percentuale (tabelle aggiunte in 0.18).</summary>
    private const string Gpu = "(t INTEGER PRIMARY KEY, n INTEGER NOT NULL, u INTEGER NOT NULL, u_max INTEGER NOT NULL)";

    private readonly Lock _lock = new();
    private readonly SqliteConnection _db;

    public ResourceHistoryDatabase(string path)
    {
        FilePath = path;
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA synchronous=NORMAL;");
        // Il file del giornale WAL torna piccolo dopo ogni checkpoint invece di restare alla dimensione massima raggiunta.
        Execute("PRAGMA journal_size_limit=1048576;");
        const string sys = "(t INTEGER PRIMARY KEY, n INTEGER NOT NULL, cpu INTEGER NOT NULL, cpu_max INTEGER NOT NULL, mem INTEGER NOT NULL, mem_max INTEGER NOT NULL, " +
                           "disk INTEGER NOT NULL, disk_max INTEGER NOT NULL, rd INTEGER NOT NULL, wr INTEGER NOT NULL, tx INTEGER NOT NULL, rx INTEGER NOT NULL)";
        // Le righe al minuto delle app sono le più numerose: niente n e massimi (un minuto è il massimo di sé stesso).
        Execute($"""
            CREATE TABLE IF NOT EXISTS sys_minute {sys};
            CREATE TABLE IF NOT EXISTS sys_hour {sys};
            CREATE TABLE IF NOT EXISTS app (id INTEGER PRIMARY KEY, key TEXT NOT NULL UNIQUE, name TEXT NOT NULL, path TEXT);
            CREATE TABLE IF NOT EXISTS app_minute (t INTEGER NOT NULL, app INTEGER NOT NULL, cpu INTEGER NOT NULL, mem INTEGER NOT NULL,
                rd INTEGER NOT NULL, wr INTEGER NOT NULL, net INTEGER NOT NULL, PRIMARY KEY (t, app)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS app_hour (t INTEGER NOT NULL, app INTEGER NOT NULL, n INTEGER NOT NULL, cpu INTEGER NOT NULL, cpu_max INTEGER NOT NULL,
                mem INTEGER NOT NULL, mem_max INTEGER NOT NULL, rd INTEGER NOT NULL, wr INTEGER NOT NULL, net INTEGER NOT NULL, PRIMARY KEY (t, app)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS power_minute {Power};
            CREATE TABLE IF NOT EXISTS power_hour {Power};
            CREATE TABLE IF NOT EXISTS write_minute {Writes};
            CREATE TABLE IF NOT EXISTS write_hour {Writes};
            CREATE TABLE IF NOT EXISTS gpu_minute {Gpu};
            CREATE TABLE IF NOT EXISTS gpu_hour {Gpu};
            """);
    }

    public string FilePath { get; }

    public static long HourOf(long unixSeconds) => unixSeconds - (((unixSeconds % 3600) + 3600) % 3600);

    public static int ClampRetention(int days) => Math.Clamp(days, MinRetentionDays, MaxRetentionDays);

    /// <summary>Salva i minuti raccolti in una sola transazione (una scrittura ogni pochi minuti).</summary>
    public void Add(IReadOnlyCollection<SystemSlice> system, IReadOnlyCollection<AppSlice> apps, IReadOnlyCollection<PowerSlice>? power = null,
        IReadOnlyCollection<WriteSplitSlice>? writes = null, IReadOnlyCollection<GpuSlice>? gpu = null)
    {
        power ??= [];
        writes ??= [];
        gpu ??= [];
        if (system.Count == 0 && apps.Count == 0 && power.Count == 0 && writes.Count == 0 && gpu.Count == 0) return;
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using (var cmd = _db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO sys_minute (t, n, cpu, cpu_max, mem, mem_max, disk, disk_max, rd, wr, tx, rx)
                    VALUES ($t, $n, $cpu, $cpuMax, $mem, $memMax, $disk, $diskMax, $rd, $wr, $tx, $rx)
                    ON CONFLICT (t) DO UPDATE SET n = excluded.n, cpu = excluded.cpu, cpu_max = excluded.cpu_max, mem = excluded.mem,
                        mem_max = excluded.mem_max, disk = excluded.disk, disk_max = excluded.disk_max, rd = excluded.rd, wr = excluded.wr,
                        tx = excluded.tx, rx = excluded.rx;
                    """;
                var p = Params(cmd, "$t", "$n", "$cpu", "$cpuMax", "$mem", "$memMax", "$disk", "$diskMax", "$rd", "$wr", "$tx", "$rx");
                foreach (var s in system)
                {
                    Set(p, s.Time, s.Minutes, P(s.CpuSum), P(s.CpuMax), P(s.MemorySum), P(s.MemoryMax), P(s.DiskSum), P(s.DiskMax),
                        s.ReadBytes, s.WriteBytes, s.SentBytes, s.ReceivedBytes);
                    cmd.ExecuteNonQuery();
                }
            }
            if (power.Count > 0)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO power_minute (t, n, w, w_max) VALUES ($t, $n, $w, $wMax)
                    ON CONFLICT (t) DO UPDATE SET n = excluded.n, w = excluded.w, w_max = excluded.w_max;
                    """;
                var p = Params(cmd, "$t", "$n", "$w", "$wMax");
                foreach (var w in power)
                {
                    Set(p, w.Time, w.Minutes, W(w.WattsSum), W(w.WattsMax));
                    cmd.ExecuteNonQuery();
                }
            }
            if (gpu.Count > 0)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO gpu_minute (t, n, u, u_max) VALUES ($t, $n, $u, $uMax)
                    ON CONFLICT (t) DO UPDATE SET n = excluded.n, u = excluded.u, u_max = excluded.u_max;
                    """;
                var p = Params(cmd, "$t", "$n", "$u", "$uMax");
                foreach (var g in gpu)
                {
                    Set(p, g.Time, g.Minutes, P(g.UsageSum), P(g.UsageMax));
                    cmd.ExecuteNonQuery();
                }
            }
            if (writes.Count > 0)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO write_minute (t, n, tmp, perm, unk) VALUES ($t, $n, $tmp, $perm, $unk)
                    ON CONFLICT (t) DO UPDATE SET n = excluded.n, tmp = excluded.tmp, perm = excluded.perm, unk = excluded.unk;
                    """;
                var p = Params(cmd, "$t", "$n", "$tmp", "$perm", "$unk");
                foreach (var w in writes)
                {
                    Set(p, w.Time, w.Minutes, Math.Max(0, w.TemporaryBytes), Math.Max(0, w.PermanentBytes), Math.Max(0, w.UnknownBytes));
                    cmd.ExecuteNonQuery();
                }
            }
            if (apps.Count > 0)
            {
                var ids = AppIds(tx, apps);
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO app_minute (t, app, cpu, mem, rd, wr, net) VALUES ($t, $app, $cpu, $mem, $rd, $wr, $net)
                    ON CONFLICT (t, app) DO UPDATE SET cpu = excluded.cpu, mem = excluded.mem, rd = excluded.rd, wr = excluded.wr, net = excluded.net;
                    """;
                var p = Params(cmd, "$t", "$app", "$cpu", "$mem", "$rd", "$wr", "$net");
                foreach (var a in apps)
                {
                    // Un minuto per riga: CpuSum e MemorySum sono già le medie del minuto.
                    Set(p, a.Time, ids[a.Key.ToLowerInvariant()], P(a.CpuSum), K(a.MemorySum), a.ReadBytes, a.WriteBytes, a.NetBytes);
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    private Dictionary<string, long> AppIds(SqliteTransaction tx, IEnumerable<AppSlice> apps)
    {
        var ids = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        // Il nome e il percorso più recenti sostituiscono i vecchi (es. un aggiornamento cambia la maiuscola del nome).
        cmd.CommandText = """
            INSERT INTO app (key, name, path) VALUES ($key, $name, $path)
            ON CONFLICT (key) DO UPDATE SET name = excluded.name, path = COALESCE(excluded.path, path)
            RETURNING id;
            """;
        var key = cmd.Parameters.Add("$key", SqliteType.Text);
        var name = cmd.Parameters.Add("$name", SqliteType.Text);
        var path = cmd.Parameters.Add("$path", SqliteType.Text);
        foreach (var a in apps)
        {
            var k = a.Key.ToLowerInvariant();
            if (ids.ContainsKey(k)) continue;
            key.Value = k;
            name.Value = a.Name;
            path.Value = (object?)a.Path ?? DBNull.Value;
            ids[k] = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        return ids;
    }

    /// <summary>
    /// Riassume per ora i minuti più vecchi di <see cref="MinuteDays"/> giorni e cancella quello che supera la conservazione.
    /// Da chiamare di rado (una volta all'ora). Ritorna le righe al minuto riassunte.
    /// </summary>
    public int Maintain(DateTimeOffset now)
    {
        var cutoff = HourOf(now.AddDays(-MinuteDays).ToUnixTimeSeconds());
        var purgeBefore = HourOf(now.AddDays(-RetentionDays).ToUnixTimeSeconds());
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            int Run(string sql, long value)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$c", value);
                return cmd.ExecuteNonQuery();
            }
            Run("""
                INSERT INTO sys_hour (t, n, cpu, cpu_max, mem, mem_max, disk, disk_max, rd, wr, tx, rx)
                SELECT t - (t % 3600), SUM(n), SUM(cpu), MAX(cpu_max), SUM(mem), MAX(mem_max), SUM(disk), MAX(disk_max), SUM(rd), SUM(wr), SUM(tx), SUM(rx)
                FROM sys_minute WHERE t < $c GROUP BY t - (t % 3600) ORDER BY 1
                ON CONFLICT (t) DO UPDATE SET n = n + excluded.n, cpu = cpu + excluded.cpu, cpu_max = MAX(cpu_max, excluded.cpu_max),
                    mem = mem + excluded.mem, mem_max = MAX(mem_max, excluded.mem_max), disk = disk + excluded.disk, disk_max = MAX(disk_max, excluded.disk_max),
                    rd = rd + excluded.rd, wr = wr + excluded.wr, tx = tx + excluded.tx, rx = rx + excluded.rx;
                """, cutoff);
            Run("""
                INSERT INTO app_hour (t, app, n, cpu, cpu_max, mem, mem_max, rd, wr, net)
                SELECT t - (t % 3600), app, COUNT(*), SUM(cpu), MAX(cpu), SUM(mem), MAX(mem), SUM(rd), SUM(wr), SUM(net)
                FROM app_minute WHERE t < $c GROUP BY t - (t % 3600), app ORDER BY 1, 2
                ON CONFLICT (t, app) DO UPDATE SET n = n + excluded.n, cpu = cpu + excluded.cpu, cpu_max = MAX(cpu_max, excluded.cpu_max),
                    mem = mem + excluded.mem, mem_max = MAX(mem_max, excluded.mem_max), rd = rd + excluded.rd, wr = wr + excluded.wr, net = net + excluded.net;
                """, cutoff);
            Run("""
                INSERT INTO power_hour (t, n, w, w_max)
                SELECT t - (t % 3600), SUM(n), SUM(w), MAX(w_max) FROM power_minute WHERE t < $c GROUP BY t - (t % 3600) ORDER BY 1
                ON CONFLICT (t) DO UPDATE SET n = n + excluded.n, w = w + excluded.w, w_max = MAX(w_max, excluded.w_max);
                """, cutoff);
            Run("""
                INSERT INTO write_hour (t, n, tmp, perm, unk)
                SELECT t - (t % 3600), SUM(n), SUM(tmp), SUM(perm), SUM(unk) FROM write_minute WHERE t < $c GROUP BY t - (t % 3600) ORDER BY 1
                ON CONFLICT (t) DO UPDATE SET n = n + excluded.n, tmp = tmp + excluded.tmp, perm = perm + excluded.perm, unk = unk + excluded.unk;
                """, cutoff);
            Run("""
                INSERT INTO gpu_hour (t, n, u, u_max)
                SELECT t - (t % 3600), SUM(n), SUM(u), MAX(u_max) FROM gpu_minute WHERE t < $c GROUP BY t - (t % 3600) ORDER BY 1
                ON CONFLICT (t) DO UPDATE SET n = n + excluded.n, u = u + excluded.u, u_max = MAX(u_max, excluded.u_max);
                """, cutoff);
            Run("DELETE FROM gpu_minute WHERE t < $c", cutoff);
            Run("DELETE FROM write_minute WHERE t < $c", cutoff);
            Run("DELETE FROM power_minute WHERE t < $c", cutoff);
            var rolled = Run("DELETE FROM sys_minute WHERE t < $c", cutoff);
            Run("DELETE FROM app_minute WHERE t < $c", cutoff);

            var purged = 0;
            foreach (var table in new[] { "sys_minute", "sys_hour", "app_minute", "app_hour", "power_minute", "power_hour", "write_minute", "write_hour", "gpu_minute", "gpu_hour" })
                purged += Run($"DELETE FROM {table} WHERE t < $c", purgeBefore);
            if (purged > 0)
                Run("DELETE FROM app WHERE id NOT IN (SELECT app FROM app_minute UNION SELECT app FROM app_hour)", 0);
            tx.Commit();
            // Lo spazio liberato viene riusato dalle righe nuove: niente VACUUM (riscriverebbe tutto il file).
            if (rolled > 0 || purged > 0) Execute("PRAGMA wal_checkpoint(TRUNCATE);");
            return rolled;
        }
    }

    /// <summary>
    /// Report tra <paramref name="from"/> e <paramref name="to"/> a intervalli di <paramref name="bucketSeconds"/> (almeno un'ora
    /// se il periodo comprende dati già riassunti per ora). <paramref name="app"/>: chiave dell'app di cui dare anche i punti.
    /// </summary>
    public ResourceHistoryDto Report(DateTimeOffset from, DateTimeOffset to, int bucketSeconds, string? app, DateTimeOffset now, int topApps = int.MaxValue)
    {
        var f = from.ToUnixTimeSeconds();
        var t = to.ToUnixTimeSeconds();
        var minuteFrom = HourOf(now.AddDays(-MinuteDays).ToUnixTimeSeconds());
        var bucket = Math.Max(60, bucketSeconds);
        lock (_lock)
        {
            // I dati al minuto più vecchi possono essere già stati riassunti: lì un punto ogni ora.
            if (f < minuteFrom && bucket < 3600 && Scalar("SELECT COUNT(*) FROM sys_hour WHERE t >= $f - ($f % 3600) AND t < $t", f, t) > 0) bucket = 3600;
            var count = (int)Math.Max(1, Math.Ceiling((t - f) / (double)bucket));

            // ---- Sistema ----
            var sys = new (int N, double Cpu, double CpuMax, double Mem, double MemMax, double Disk, double DiskMax, long Rd, long Wr, long Tx, long Rx)[count];
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT t, n, cpu, cpu_max, mem, mem_max, disk, disk_max, rd, wr, tx, rx FROM sys_minute WHERE t >= $f AND t < $t
                    UNION ALL
                    SELECT t, n, cpu, cpu_max, mem, mem_max, disk, disk_max, rd, wr, tx, rx FROM sys_hour WHERE t >= $f - ($f % 3600) AND t < $t
                    """;
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var i = (int)((r.GetInt64(0) - f) / bucket);
                    if (i < 0 || i >= count) continue;
                    ref var s = ref sys[i];
                    s.N += r.GetInt32(1);
                    s.Cpu += r.GetInt64(2) / Pct;
                    s.CpuMax = Math.Max(s.CpuMax, r.GetInt64(3) / Pct);
                    s.Mem += r.GetInt64(4) / Pct;
                    s.MemMax = Math.Max(s.MemMax, r.GetInt64(5) / Pct);
                    s.Disk += r.GetInt64(6) / Pct;
                    s.DiskMax = Math.Max(s.DiskMax, r.GetInt64(7) / Pct);
                    s.Rd += r.GetInt64(8);
                    s.Wr += r.GetInt64(9);
                    s.Tx += r.GetInt64(10);
                    s.Rx += r.GetInt64(11);
                }
            }
            // ---- Consumo stimato ----
            var power = new (int N, double Sum, double Max)[count];
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = "SELECT t, n, w, w_max FROM power_minute WHERE t >= $f AND t < $t UNION ALL SELECT t, n, w, w_max FROM power_hour WHERE t >= $f - ($f % 3600) AND t < $t";
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var i = (int)((r.GetInt64(0) - f) / bucket);
                    if (i < 0 || i >= count) continue;
                    ref var w = ref power[i];
                    w.N += r.GetInt32(1);
                    w.Sum += r.GetInt64(2) / Dw;
                    w.Max = Math.Max(w.Max, r.GetInt64(3) / Dw);
                }
            }
            var energyWh = power.Any(w => w.N > 0) ? power.Sum(w => w.Sum) / 60.0 : (double?)null; // media di un minuto × 1/60 h

            // ---- Scritture temporanee e permanenti ----
            var writes = new (int N, long Tmp, long Perm, long Unk)[count];
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = "SELECT t, n, tmp, perm, unk FROM write_minute WHERE t >= $f AND t < $t UNION ALL SELECT t, n, tmp, perm, unk FROM write_hour WHERE t >= $f - ($f % 3600) AND t < $t";
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var i = (int)((r.GetInt64(0) - f) / bucket);
                    if (i < 0 || i >= count) continue;
                    ref var w = ref writes[i];
                    w.N += r.GetInt32(1);
                    w.Tmp += r.GetInt64(2);
                    w.Perm += r.GetInt64(3);
                    w.Unk += r.GetInt64(4);
                }
            }
            var anyWrites = writes.Any(w => w.N > 0);

            // ---- GPU ----
            var gpus = new (int N, double Sum, double Max)[count];
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = "SELECT t, n, u, u_max FROM gpu_minute WHERE t >= $f AND t < $t UNION ALL SELECT t, n, u, u_max FROM gpu_hour WHERE t >= $f - ($f % 3600) AND t < $t";
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var i = (int)((r.GetInt64(0) - f) / bucket);
                    if (i < 0 || i >= count) continue;
                    ref var g = ref gpus[i];
                    g.N += r.GetInt32(1);
                    g.Sum += r.GetInt64(2) / Pct;
                    g.Max = Math.Max(g.Max, r.GetInt64(3) / Pct);
                }
            }

            var points = new List<ResourcePointDto>(count);
            var recorded = 0;
            for (var i = 0; i < count; i++)
            {
                var s = sys[i];
                recorded += s.N;
                var start = DateTimeOffset.FromUnixTimeSeconds(f + (long)i * bucket).ToOffset(from.Offset);
                var w = power[i];
                double? powerAvg = w.N > 0 ? w.Sum / w.N : null;
                double? powerMax = w.N > 0 ? w.Max : null;
                // Velocità medie sui minuti in cui l'ascolto c'era.
                var ws = writes[i];
                double wsec = ws.N * 60.0;
                double? tmp = ws.N > 0 ? ws.Tmp / wsec : null, perm = ws.N > 0 ? ws.Perm / wsec : null, unk = ws.N > 0 ? ws.Unk / wsec : null;
                var gs = gpus[i];
                double? gpuAvg = gs.N > 0 ? gs.Sum / gs.N : null, gpuMax = gs.N > 0 ? gs.Max : null;
                if (s.N == 0)
                {
                    points.Add(new ResourcePointDto(start, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, powerAvg, powerMax)
                        { TemporaryWritePerSecond = tmp, PermanentWritePerSecond = perm, UnknownWritePerSecond = unk, GpuAvg = gpuAvg, GpuMax = gpuMax });
                    continue;
                }
                double sec = s.N * 60.0;
                points.Add(new ResourcePointDto(start, s.N, s.Cpu / s.N, s.CpuMax, s.Mem / s.N, s.MemMax, s.Disk / s.N, s.DiskMax,
                    s.Rd / sec, s.Wr / sec, s.Tx / sec, s.Rx / sec, powerAvg, powerMax)
                    { TemporaryWritePerSecond = tmp, PermanentWritePerSecond = perm, UnknownWritePerSecond = unk, GpuAvg = gpuAvg, GpuMax = gpuMax });
            }

            // ---- App: totali del periodo ----
            var apps = new List<AppTotalDto>();
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = $"""
                    SELECT a.key, a.name, a.path, SUM(u.n), SUM(u.cpu), MAX(u.cpu_max), SUM(u.mem), MAX(u.mem_max), SUM(u.rd), SUM(u.wr), SUM(u.net)
                    FROM ({AppRows}) u
                    JOIN app a ON a.id = u.app
                    GROUP BY u.app
                    """;
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var n = r.GetInt32(3);
                    apps.Add(new AppTotalDto(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), n,
                        recorded == 0 ? 0 : r.GetInt64(4) / Pct / recorded, r.GetInt64(5) / Pct,
                        n == 0 ? 0 : r.GetInt64(6) * Kb / n, r.GetInt64(7) * Kb,
                        r.GetInt64(8), r.GetInt64(9), r.GetInt64(10)));
                }
            }
            apps = apps
                .OrderByDescending(a => a.CpuAvg + (a.ReadBytes + a.WriteBytes + a.NetBytes) / (1024.0 * 1024 * 60 * Math.Max(1, recorded)) + a.MemoryAvg / (100.0 * 1024 * 1024))
                .ThenBy(a => a.Key, StringComparer.Ordinal)
                .Take(topApps)
                .ToList();

            // ---- Un'app sola: i suoi punti ----
            List<AppPointDto>? appPoints = null;
            if (app is not null)
            {
                var acc = new (int N, double Cpu, double Mem, long Rd, long Wr, long Net)[count];
                using var cmd = _db.CreateCommand();
                cmd.CommandText = $"""
                    SELECT u.t, u.n, u.cpu, u.mem, u.rd, u.wr, u.net
                    FROM ({AppRows}) u
                    JOIN app a ON a.id = u.app WHERE a.key = $k
                    """;
                cmd.Parameters.AddWithValue("$f", f);
                cmd.Parameters.AddWithValue("$t", t);
                cmd.Parameters.AddWithValue("$k", app.ToLowerInvariant());
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                    {
                        var i = (int)((r.GetInt64(0) - f) / bucket);
                        if (i < 0 || i >= count) continue;
                        ref var a = ref acc[i];
                        a.N += r.GetInt32(1);
                        a.Cpu += r.GetInt64(2) / Pct;
                        a.Mem += r.GetInt64(3) * Kb;
                        a.Rd += r.GetInt64(4);
                        a.Wr += r.GetInt64(5);
                        a.Net += r.GetInt64(6);
                    }
                appPoints = new List<AppPointDto>(count);
                for (var i = 0; i < count; i++)
                {
                    var a = acc[i];
                    var minutes = Math.Max(1, sys[i].N);
                    double sec = minutes * 60.0;
                    appPoints.Add(new AppPointDto(points[i].Start, a.N, a.Cpu / minutes, a.N == 0 ? 0 : a.Mem / a.N, a.Rd / sec, a.Wr / sec, a.Net / sec));
                }
            }

            return new ResourceHistoryDto(from, to, bucket, points, apps)
            {
                App = app,
                AppPoints = appPoints,
                RecordedMinutes = recorded,
                DatabaseBytes = SizeBytes(),
                RetentionDays = RetentionDaysUnlocked(),
                Oldest = OldestUnlocked(),
                SavedUntil = SavedUntilUnlocked(),
                LastCleared = LastClearedUnlocked(),
                MinuteDays = MinuteDays,
                EnergyWh = energyWh,
                TemporaryWriteBytes = anyWrites ? writes.Sum(w => w.Tmp) : null,
                PermanentWriteBytes = anyWrites ? writes.Sum(w => w.Perm) : null,
                UnknownWriteBytes = anyWrites ? writes.Sum(w => w.Unk) : null,
            };
        }
    }

    public DateTimeOffset? Oldest()
    {
        lock (_lock) return OldestUnlocked();
    }

    private DateTimeOffset? OldestUnlocked()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT MIN(t) FROM (SELECT MIN(t) AS t FROM sys_minute UNION ALL SELECT MIN(t) FROM sys_hour)";
        return cmd.ExecuteScalar() is long s ? DateTimeOffset.FromUnixTimeSeconds(s) : null;
    }

    /// <summary>Fine dell'ultimo minuto salvato (null = storico vuoto): fin qui i dati sono nel database.</summary>
    public DateTimeOffset? SavedUntil()
    {
        lock (_lock) return SavedUntilUnlocked();
    }

    private DateTimeOffset? SavedUntilUnlocked()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT MAX(t) + 60 FROM sys_minute";
        if (cmd.ExecuteScalar() is long m) return DateTimeOffset.FromUnixTimeSeconds(m);
        cmd.CommandText = "SELECT MAX(t) + 3600 FROM sys_hour";
        return cmd.ExecuteScalar() is long h ? DateTimeOffset.FromUnixTimeSeconds(h) : null;
    }

    /// <summary>Cancella tutto lo storico di sistema e delle app e ricorda quando (vedi <see cref="LastCleared"/>).</summary>
    public void Clear(DateTimeOffset? now = null)
    {
        lock (_lock)
        {
            Execute("DELETE FROM sys_minute; DELETE FROM sys_hour; DELETE FROM app_minute; DELETE FROM app_hour; DELETE FROM app; DELETE FROM power_minute; DELETE FROM power_hour; DELETE FROM write_minute; DELETE FROM write_hour; DELETE FROM gpu_minute; DELETE FROM gpu_hour;");
            using (var cmd = _db.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO meta (key, value) VALUES ('last_clear', $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$v", (now ?? DateTimeOffset.Now).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
            Execute("PRAGMA wal_checkpoint(TRUNCATE);");
            Execute("VACUUM;");
        }
    }

    /// <summary>Quando è stato usato l'ultima volta "Cancella lo storico" (null = mai, o prima della 0.19.8).</summary>
    public DateTimeOffset? LastCleared
    {
        get
        {
            lock (_lock) return LastClearedUnlocked();
        }
    }

    private DateTimeOffset? LastClearedUnlocked()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = 'last_clear'";
        return cmd.ExecuteScalar() is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)
            ? DateTimeOffset.FromUnixTimeSeconds(t) : null;
    }

    /// <summary>Giorni di storico conservati.</summary>
    public int RetentionDays
    {
        get
        {
            lock (_lock) return RetentionDaysUnlocked();
        }
        set
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "INSERT INTO meta (key, value) VALUES ('retention_days', $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$v", ClampRetention(value).ToString(CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>Storico delle scritture temporanee e permanenti acceso (scelta dell'utente, spento all'origine).</summary>
    public bool WriteSplitEnabled
    {
        get
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "SELECT value FROM meta WHERE key = 'write_split'";
                return cmd.ExecuteScalar() is string s && s == "1";
            }
        }
        set
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "INSERT INTO meta (key, value) VALUES ('write_split', $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$v", value ? "1" : "0");
                cmd.ExecuteNonQuery();
            }
        }
    }

    private int RetentionDaysUnlocked()
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = "SELECT value FROM meta WHERE key = 'retention_days'";
        return cmd.ExecuteScalar() is string s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? ClampRetention(d) : DefaultRetentionDays;
    }

    public long SizeBytes()
    {
        long size = 0;
        foreach (var f in new[] { FilePath, FilePath + "-wal" })
        {
            try { if (File.Exists(f)) size += new FileInfo(f).Length; }
            catch (IOException) { }
        }
        return size;
    }

    /// <summary>Righe delle app al minuto e all'ora con le stesse colonne (t, app, n, cpu, cpu_max, mem, mem_max, rd, wr, net).</summary>
    // Le righe per ora partono dall'ora che contiene l'inizio del periodo: se il periodo non comincia all'ora esatta, i minuti
    // di quell'ora contati prima del riassunto restano contati anche dopo (stessi totali prima e dopo).
    private const string AppRows =
        "SELECT t, app, 1 AS n, cpu, cpu AS cpu_max, mem, mem AS mem_max, rd, wr, net FROM app_minute WHERE t >= $f AND t < $t " +
        "UNION ALL SELECT t, app, n, cpu, cpu_max, mem, mem_max, rd, wr, net FROM app_hour WHERE t >= $f - ($f % 3600) AND t < $t";

    private long Scalar(string sql, long f, long t)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$f", f);
        cmd.Parameters.AddWithValue("$t", t);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static long P(double percent) => (long)Math.Round(Math.Max(0, percent) * Pct);
    private static long W(double watts) => (long)Math.Round(Math.Max(0, watts) * Dw);
    private static long K(double bytes) => (long)Math.Round(Math.Max(0, bytes) / Kb);

    private static SqliteParameter[] Params(SqliteCommand cmd, params string[] names) =>
        names.Select(n => cmd.Parameters.Add(n, SqliteType.Integer)).ToArray();

    private static void Set(SqliteParameter[] p, params long[] values)
    {
        for (var i = 0; i < p.Length; i++) p[i].Value = values[i];
    }

    private void Execute(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        lock (_lock) _db.Dispose();
    }
}
