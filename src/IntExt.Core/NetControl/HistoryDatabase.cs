using Microsoft.Data.Sqlite;

namespace IntExt.Core.NetControl;

/// <summary>
/// Storico del traffico su disco (SQLite): totali per ora, programma e destinazione. Solo sul PC, nessun dato esce.
/// Le ore sono salvate come secondi Unix (UTC) dell'inizio dell'ora; il raggruppamento per giorno usa l'ora locale.
/// Thread-safe: una connessione, un lucchetto.
/// </summary>
public sealed class HistoryDatabase : IDisposable
{
    // Righe di un periodo (Report): tutte, o quelle di un programma. I valori passano sempre come parametri.
    private const string AllRowsSql = "SELECT hour, program, path, remote, host, sent, received FROM traffic_hour WHERE hour >= $from AND hour < $to";
    private const string ProgramRowsSql = AllRowsSql + " AND (path = $p COLLATE NOCASE OR program = $p COLLATE NOCASE OR program = $p2 COLLATE NOCASE)";

    private readonly Lock _lock = new();
    private readonly SqliteConnection _db;

    public HistoryDatabase(string path)
    {
        FilePath = path;
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA synchronous=NORMAL;");
        Execute("""
            CREATE TABLE IF NOT EXISTS traffic_hour (
                hour INTEGER NOT NULL,
                program TEXT NOT NULL,
                path TEXT NOT NULL,
                remote TEXT NOT NULL,
                host TEXT,
                sent INTEGER NOT NULL,
                received INTEGER NOT NULL,
                PRIMARY KEY (hour, path, program, remote)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS traffic_hour_path ON traffic_hour (path, hour);
            CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
    }

    public string FilePath { get; }

    public static long HourOf(DateTimeOffset time)
    {
        var s = time.ToUnixTimeSeconds();
        return s - (((s % 3600) + 3600) % 3600);
    }

    /// <summary>Somma i byte all'ora che contiene <paramref name="time"/>.</summary>
    public void Add(DateTimeOffset time, IReadOnlyCollection<TrafficDelta> deltas)
    {
        if (deltas.Count == 0) return;
        var hour = HourOf(time);
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO traffic_hour (hour, program, path, remote, host, sent, received)
                VALUES ($hour, $program, $path, $remote, $host, $sent, $received)
                ON CONFLICT (hour, path, program, remote) DO UPDATE SET
                    sent = sent + excluded.sent,
                    received = received + excluded.received,
                    host = COALESCE(excluded.host, host);
                """;
            var pHour = cmd.Parameters.Add("$hour", SqliteType.Integer);
            var pProgram = cmd.Parameters.Add("$program", SqliteType.Text);
            var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
            var pRemote = cmd.Parameters.Add("$remote", SqliteType.Text);
            var pHost = cmd.Parameters.Add("$host", SqliteType.Text);
            var pSent = cmd.Parameters.Add("$sent", SqliteType.Integer);
            var pReceived = cmd.Parameters.Add("$received", SqliteType.Integer);
            foreach (var d in deltas)
            {
                pHour.Value = hour;
                pProgram.Value = d.Program;
                pPath.Value = d.Path;
                pRemote.Value = d.Remote;
                pHost.Value = (object?)d.Host ?? DBNull.Value;
                pSent.Value = d.Sent;
                pReceived.Value = d.Received;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    /// <summary>Byte (inviati + ricevuti) dall'istante indicato: di un programma (percorso) o di tutti (null).</summary>
    public long UsedSince(string? path, DateTimeOffset since)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = path is null
                ? "SELECT COALESCE(SUM(sent + received), 0) FROM traffic_hour WHERE hour >= $from"
                : "SELECT COALESCE(SUM(sent + received), 0) FROM traffic_hour WHERE path = $path COLLATE NOCASE AND hour >= $from";
            cmd.Parameters.AddWithValue("$from", HourOf(since));
            if (path is not null) cmd.Parameters.AddWithValue("$path", path);
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    /// <summary>
    /// Report tra From e To. Kind Day: un intervallo per ora; Week: uno per giorno (ora locale di <paramref name="zone"/>).
    /// <paramref name="program"/> limita a un programma (percorso, o nome se non ha percorso).
    /// </summary>
    /// <remarks>
    /// Regole di coerenza (vedi HistoryConsistencyTests): gli elenchi di programmi e destinazioni sono completi, mai tagliati ai
    /// "primi N" (un taglio per traffico faceva sparire da un periodo lungo una destinazione presente in uno più corto);
    /// la somma degli elenchi e quella del grafico sono uguali ai totali; un periodo che ne contiene un altro ne contiene i dati.
    /// <paramref name="pairs"/>: aggiunge i totali per destinazione e programma (mappa delle connessioni).
    /// </remarks>
    public HistoryReportDto Report(DateTimeOffset from, DateTimeOffset to, ReportKind kind, string? program, TimeZoneInfo zone, bool pairs = false)
    {
        var rows = new List<(long Hour, string Program, string Path, string Remote, string? Host, long Sent, long Received)>();
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = program is null ? AllRowsSql : ProgramRowsSql;
            cmd.Parameters.AddWithValue("$from", HourOf(from));
            cmd.Parameters.AddWithValue("$to", to.ToUnixTimeSeconds());
            if (program is not null)
            {
                // Un nome (gruppo di programmi omonimi) prende tutte le copie; "Traffico non attribuito" anche col vecchio nome.
                cmd.Parameters.AddWithValue("$p", IntExt.Core.Connections.UnattributedTraffic.Is(program) ? IntExt.Core.Connections.UnattributedTraffic.Name : program);
                cmd.Parameters.AddWithValue("$p2", IntExt.Core.Connections.UnattributedTraffic.Is(program) ? IntExt.Core.Connections.UnattributedTraffic.OldName : program);
            }
            using var r = cmd.ExecuteReader();
            while (r.Read())
                rows.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5), r.GetInt64(6)));
        }

        // Intervalli del grafico, anche quelli vuoti.
        var buckets = new List<DateTimeOffset>();
        // Per ora: dalle ore salvate (inizio dell'ora UTC), a partire da quella che contiene From, così anche un periodo che
        // non comincia all'ora esatta ("ultime 24 ore") ha nel grafico tutte le righe contate nei totali.
        var localFrom = TimeZoneInfo.ConvertTime(from, zone).DateTime;
        var firstHour = DateTimeOffset.FromUnixTimeSeconds(HourOf(from));
        for (var i = 0; ; i++)
        {
            var start = kind == ReportKind.Day ? TimeZoneInfo.ConvertTime(firstHour.AddHours(i), zone) : QuotaPeriods.At(localFrom.Date.AddDays(i), zone);
            if (start >= to || i > 400) break;
            buckets.Add(start);
        }
        var sums = new (long Sent, long Received)[buckets.Count];
        foreach (var row in rows)
        {
            var t = DateTimeOffset.FromUnixTimeSeconds(row.Hour);
            var index = buckets.FindLastIndex(b => b <= t);
            if (index < 0) continue;
            sums[index] = (sums[index].Sent + row.Sent, sums[index].Received + row.Received);
        }
        var timeline = buckets.Select((b, i) => new HistoryBucketDto(b, sums[i].Sent, sums[i].Received)).ToList();

        var programs = rows
            .GroupBy(r => r.Path.Length > 0 ? r.Path.ToUpperInvariant() : "\0" + r.Program.ToUpperInvariant())
            .Select(g => new HistoryTotalDto(g.First().Program, g.First().Path.Length > 0 ? g.First().Path : null, g.Sum(r => r.Sent), g.Sum(r => r.Received)))
            .OrderByDescending(t => t.Total).ThenBy(t => t.Detail ?? t.Label, StringComparer.OrdinalIgnoreCase).ToList();
        // Il nome host è quello dell'ora più recente che ne ha uno.
        var destinations = rows
            .GroupBy(r => r.Remote)
            .Select(g => new HistoryTotalDto(g.Key, g.OrderByDescending(r => r.Hour).Select(r => r.Host).FirstOrDefault(h => h is not null), g.Sum(r => r.Sent), g.Sum(r => r.Received)))
            .OrderByDescending(t => t.Total).ThenBy(t => t.Label, StringComparer.Ordinal).ToList();
        var byPair = !pairs ? null : rows
            .GroupBy(r => (r.Remote, Program: r.Path.Length > 0 ? r.Path.ToUpperInvariant() : "\0" + r.Program.ToUpperInvariant()))
            .Select(g => new HistoryPairDto(g.Key.Remote, g.OrderByDescending(r => r.Hour).Select(r => r.Host).FirstOrDefault(h => h is not null),
                g.First().Program, g.First().Path.Length > 0 ? g.First().Path : null, g.Sum(r => r.Sent), g.Sum(r => r.Received)))
            .OrderByDescending(t => t.Sent + t.Received).ThenBy(t => t.Remote, StringComparer.Ordinal).ThenBy(t => t.Program, StringComparer.OrdinalIgnoreCase).ToList();

        return new HistoryReportDto(from, to, kind, timeline, programs, destinations, rows.Sum(r => r.Sent), rows.Sum(r => r.Received))
        {
            Pairs = byPair,
            Program = program,
            DatabaseBytes = SizeBytes(),
            RetentionDays = RetentionDays,
            Oldest = Oldest(),
        };
    }

    /// <summary>
    /// Destinazioni contattate nello storico (per il controllo retroattivo delle blacklist): per ogni indirizzo remoto
    /// l'ultimo nome host noto, il programma dell'ora più recente e l'ora dell'ultimo contatto.
    /// </summary>
    public List<HistoryContact> Contacts()
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            // Una passata sola in ordine di ora: l'ultima riga di ogni indirizzo vince, il nome host è l'ultimo non vuoto.
            cmd.CommandText = "SELECT remote, hour, program, path, host FROM traffic_hour ORDER BY hour";
            using var reader = cmd.ExecuteReader();
            var byRemote = new Dictionary<string, HistoryContact>(StringComparer.Ordinal);
            while (reader.Read())
            {
                var remote = reader.GetString(0);
                var host = reader.IsDBNull(4) ? null : reader.GetString(4);
                byRemote.TryGetValue(remote, out var previous);
                byRemote[remote] = new HistoryContact(
                    remote,
                    DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(1)),
                    reader.GetString(2),
                    reader.GetString(3) is { Length: > 0 } path ? path : null,
                    host ?? previous?.Host);
            }
            var result = byRemote.Values.ToList();
            return result;
        }
    }

    /// <summary>
    /// Programmi (con percorso) presenti nello storico, con l'ora in cui compaiono per la prima volta: riempiono l'elenco
    /// dei programmi conosciuti alla prima attivazione di «Programmi nuovi in rete».
    /// </summary>
    public List<(string Path, string Program, DateTimeOffset FirstHour)> ProgramsFirstSeen()
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT path, MIN(program), MIN(hour) FROM traffic_hour WHERE path <> '' GROUP BY path COLLATE NOCASE";
            using var reader = cmd.ExecuteReader();
            var result = new List<(string, string, DateTimeOffset)>();
            while (reader.Read())
                result.Add((reader.GetString(0), reader.GetString(1), DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(2))));
            return result;
        }
    }

    public DateTimeOffset? Oldest()
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT MIN(hour) FROM traffic_hour";
            return cmd.ExecuteScalar() is long s ? DateTimeOffset.FromUnixTimeSeconds(s) : null;
        }
    }

    /// <summary>Toglie le ore più vecchie di <paramref name="before"/>. Ritorna le righe tolte.</summary>
    public int Purge(DateTimeOffset before)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM traffic_hour WHERE hour < $before";
            cmd.Parameters.AddWithValue("$before", HourOf(before));
            var removed = cmd.ExecuteNonQuery();
            if (removed > 0) Execute("PRAGMA wal_checkpoint(TRUNCATE);");
            return removed;
        }
    }

    /// <summary>Cancella tutto lo storico.</summary>
    public void Clear()
    {
        lock (_lock)
        {
            Execute("DELETE FROM traffic_hour;");
            Execute("PRAGMA wal_checkpoint(TRUNCATE);");
            Execute("VACUUM;");
        }
    }

    /// <summary>Giorni di storico conservati.</summary>
    public int RetentionDays
    {
        get
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "SELECT value FROM meta WHERE key = 'retention_days'";
                return cmd.ExecuteScalar() is string s && int.TryParse(s, out var d) ? HistoryRetention.Clamp(d) : HistoryRetention.Default;
            }
        }
        set
        {
            lock (_lock)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = "INSERT INTO meta (key, value) VALUES ('retention_days', $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value";
                cmd.Parameters.AddWithValue("$v", HistoryRetention.Clamp(value).ToString(System.Globalization.CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
        }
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

/// <summary>Una destinazione dello storico: ultimo contatto (inizio dell'ora), programma e nome host.</summary>
public sealed record HistoryContact(string Remote, DateTimeOffset LastHour, string Program, string? Path, string? Host);
