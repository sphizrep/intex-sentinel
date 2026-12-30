namespace IntExt.Core.NetControl;

/// <summary>Regole firewall per programma: lo implementa il servizio con il Firewall di Windows, i test con un finto.</summary>
public interface IProgramFirewall
{
    void Block(string path, BlockDirection direction);
    void Unblock(string path);
    BlockDirection Present(string path);
}

/// <summary>Stato salvato su disco (net-control.json).</summary>
public sealed record NetControlState
{
    public List<ProgramBlockDto> Blocks { get; init; } = [];
    public List<QuotaDto> Quotas { get; init; } = [];
    public List<QuotaMark> Marks { get; init; } = [];
    public List<QuotaEventDto> Events { get; init; } = [];
    public long NextEventId { get; init; } = 1;
}

/// <summary>
/// Cuore del modulo Rete avanzata, nel servizio: programmi bloccati, quote (avviso e blocco facoltativo) e storico.
/// Tutto avviene sul PC. Thread-safe.
/// </summary>
public sealed class NetControlEngine
{
    public const int MaxEvents = 100;
    public const int MaxQuotas = 200;

    private readonly Lock _lock = new();
    private readonly IProgramFirewall _firewall;
    private readonly HistoryDatabase? _history;
    private readonly Action<NetControlState> _save;
    private readonly TimeZoneInfo _zone;
    private readonly string _windowsDirectory;
    private readonly string? _ownExecutable;
    private readonly Func<string, bool> _fileExists;
    private readonly List<ProgramBlockDto> _blocks;
    private readonly List<QuotaDto> _quotas;
    private readonly List<QuotaEventDto> _events;
    private readonly QuotaEvaluator _evaluator;
    private long _nextEventId;
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    public NetControlEngine(IProgramFirewall firewall, HistoryDatabase? history, NetControlState? state, Action<NetControlState> save,
        TimeZoneInfo zone, string windowsDirectory, string? ownExecutable, Func<string, bool> fileExists, string? historyProblem = null)
    {
        _firewall = firewall;
        _history = history;
        _save = save;
        _zone = zone;
        _windowsDirectory = windowsDirectory;
        _ownExecutable = ownExecutable;
        _fileExists = fileExists;
        HistoryProblem = historyProblem;
        state ??= new NetControlState();
        _blocks = state.Blocks.ToList();
        _quotas = state.Quotas.ToList();
        _events = state.Events.ToList();
        _evaluator = new QuotaEvaluator(state.Marks);
        _nextEventId = Math.Max(1, state.NextEventId);
    }

    /// <summary>Un programma bloccato (true) o sbloccato (false) da una quota, senza un comando dell'utente: per il registro delle azioni.</summary>
    public Action<bool, string>? QuotaChangedProgram { get; set; }

    public TrafficDeltaTracker Deltas { get; } = new();

    /// <summary>Null se lo storico funziona, altrimenti il motivo (es. file del database non apribile).</summary>
    public string? HistoryProblem { get; }

    public IReadOnlyList<QuotaEventDto> RecentEvents
    {
        get { lock (_lock) return _events.Take(20).ToList(); }
    }

    // ---------------- Programmi bloccati ----------------

    /// <summary>Blocca il programma (blocco manuale). Null se riuscito, altrimenti il motivo.</summary>
    public string? BlockProgram(string? path, BlockDirection direction, DateTimeOffset now)
    {
        var refusal = ProgramRules.Refusal(path, _windowsDirectory, _ownExecutable);
        if (refusal is not null) return refusal;
        if (direction == BlockDirection.None) return L.T("net-control-engine.choose-at-least-one-direction-outgoing");
        var p = ProgramRules.Normalize(path!);
        if (!_fileExists(p)) return L.T("net-control-engine.program-doesnt-exist", p);
        lock (_lock)
        {
            _firewall.Block(p, direction);
            _blocks.RemoveAll(b => SamePath(b.Path, p));
            _blocks.Add(new ProgramBlockDto(p, direction, now));
            Save();
        }
        return null;
    }

    /// <summary>Toglie le regole del programma, sia manuali sia create da una quota.</summary>
    public void UnblockProgram(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var p = ProgramRules.Normalize(path);
        lock (_lock)
        {
            _firewall.Unblock(p);
            _blocks.RemoveAll(b => SamePath(b.Path, p));
            Save();
        }
    }

    // ---------------- Quote ----------------

    /// <summary>Crea o modifica una quota. Null se riuscito, altrimenti il motivo.</summary>
    public string? SaveQuota(QuotaDto? quota, DateTimeOffset now)
    {
        if (quota is null) return L.T("net-control-engine.no-data-limit-given");
        if (quota.LimitBytes <= 0) return L.T("net-control-engine.limit-must-be-greater-than-zero");
        if (quota.LimitBytes > 1L << 50) return L.T("net-control-engine.limit-is-too-large");
        var path = quota.ProgramPath is { } raw && !string.IsNullOrWhiteSpace(raw) ? ProgramRules.Normalize(raw) : null;
        if (quota.BlockWhenExceeded)
        {
            if (path is null) return L.T("net-control-engine.blocking-when-limit-is-exceeded-is");
            if (ProgramRules.Refusal(path, _windowsDirectory, _ownExecutable) is { } refusal) return refusal;
        }
        var id = string.IsNullOrWhiteSpace(quota.Id) ? Guid.NewGuid().ToString("N")[..12] : quota.Id;
        var q = quota with { Id = id, ProgramPath = path };
        lock (_lock)
        {
            var index = _quotas.FindIndex(x => x.Id == id);
            if (index < 0 && _quotas.Count >= MaxQuotas) return L.T("net-control-engine.too-many-data-limits");
            if (index >= 0) _quotas[index] = q; else _quotas.Add(q);
            // Dopo una modifica la quota si rivaluta da capo; un blocco che aveva creato si toglie e torna se serve ancora.
            _evaluator.Reset(id);
            RemoveQuotaBlocks(id);
            Save();
        }
        EvaluateQuotas(now);
        return null;
    }

    public void DeleteQuota(string? id)
    {
        lock (_lock)
        {
            if (_quotas.RemoveAll(q => q.Id == id) == 0) return;
            RemoveQuotaBlocks(id!);
            _evaluator.Reset(id!);
            Save();
        }
    }

    /// <summary>Byte usati dalla quota dall'inizio del periodo: storico su disco più quelli non ancora salvati.</summary>
    private long UsedSince(QuotaDto q, DateTimeOffset start) =>
        (_history?.UsedSince(q.ProgramPath, start) ?? 0) + Deltas.PendingFor(q.ProgramPath);

    // ---------------- Ciclo periodico ----------------

    /// <summary>
    /// Ogni minuto: salva nello storico il traffico accumulato, controlla le quote, toglie i blocchi delle quote scaduti
    /// e una volta al giorno elimina lo storico più vecchio della conservazione scelta.
    /// </summary>
    public void Tick(DateTimeOffset now)
    {
        Flush(now);
        ExpireBlocks(now);
        EvaluateQuotas(now);
        if (_history is not null && now - _lastPurge > TimeSpan.FromHours(6))
        {
            _lastPurge = now;
            _history.Purge(now.AddDays(-_history.RetentionDays));
        }
    }

    public void Flush(DateTimeOffset now) => _history?.Add(now, Deltas.TakePending());

    private void ExpireBlocks(DateTimeOffset now)
    {
        lock (_lock)
        {
            var expired = _blocks.Where(b => b.Until is { } until && until <= now).ToList();
            if (expired.Count == 0) return;
            foreach (var b in expired)
            {
                try { _firewall.Unblock(b.Path); }
                catch (InvalidOperationException) { continue; } // ancora bloccato: resta nell'elenco e si riprova al prossimo giro
                _blocks.Remove(b);
                QuotaChangedProgram?.Invoke(false, b.Path);
                AddEvent(now, b.QuotaId ?? "", L.T("net-control-engine.unblocked", b.FileName), L.T("net-control-engine.new-data-limit-period-has-started"), false);
            }
            Save();
        }
    }

    public void EvaluateQuotas(DateTimeOffset now)
    {
        lock (_lock)
        {
            var outcomes = _evaluator.Evaluate(_quotas, UsedSince, now, _zone);
            foreach (var o in outcomes)
            {
                var blocked = false;
                var note = "";
                if (o.ShouldBlock)
                {
                    var path = o.Quota.ProgramPath!;
                    if (_blocks.Any(b => SamePath(b.Path, path)))
                    {
                        note = L.T("net-control-engine.program-was-already-blocked");
                    }
                    else
                    {
                        try
                        {
                            _firewall.Block(path, BlockDirection.Both);
                            _blocks.Add(new ProgramBlockDto(path, BlockDirection.Both, now) { QuotaId = o.Quota.Id, Until = o.PeriodEnd });
                            blocked = true;
                            QuotaChangedProgram?.Invoke(true, path);
                        }
                        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
                        {
                            note = L.T("net-control-engine.couldnt-block-it", ex.Message);
                        }
                    }
                }
                AddEvent(now, o.Quota.Id, o.Title, blocked || !o.ShouldBlock ? o.Text + note : L.T("net-control-engine.text", ByteFormat.Format(o.Used), ByteFormat.Format(o.Quota.LimitBytes), note), blocked);
            }
            if (outcomes.Count > 0) Save();
        }
    }

    // ---------------- Lettura ----------------

    public NetControlDto Read(DateTimeOffset now)
    {
        lock (_lock)
        {
            var blocks = _blocks.Select(b =>
            {
                BlockDirection present;
                try { present = _firewall.Present(b.Path); }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException) { present = BlockDirection.None; }
                return b with { InFirewall = (present & b.Direction) == b.Direction };
            }).OrderBy(b => b.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            var quotas = _quotas.Select(q =>
            {
                var start = QuotaPeriods.Start(q.Period, now, _zone);
                var used = UsedSince(q, start);
                return new QuotaStatusDto(q, used, start, QuotaPeriods.End(q.Period, now, _zone), used >= q.LimitBytes,
                    _blocks.Any(b => b.QuotaId == q.Id));
            }).ToList();
            return new NetControlDto(blocks, quotas, _events.ToList())
            {
                RetentionDays = _history?.RetentionDays ?? HistoryRetention.Default,
                DatabaseBytes = _history?.SizeBytes() ?? 0,
                HistoryProblem = HistoryProblem,
            };
        }
    }

    public HistoryReportDto? Report(DateTimeOffset from, DateTimeOffset to, ReportKind kind, string? program, bool pairs = false)
    {
        if (_history is null) return null;
        Flush(DateTimeOffset.Now);
        return _history.Report(from, to, kind, string.IsNullOrWhiteSpace(program) ? null : program, _zone, pairs);
    }

    public void SetRetention(int days, DateTimeOffset now)
    {
        if (_history is null) return;
        _history.RetentionDays = days;
        _history.Purge(now.AddDays(-_history.RetentionDays));
    }

    public void ClearHistory()
    {
        Deltas.TakePending();
        _history?.Clear();
    }

    // ---------------- Utilità ----------------

    private void RemoveQuotaBlocks(string quotaId)
    {
        foreach (var b in _blocks.Where(b => b.QuotaId == quotaId).ToList())
        {
            _firewall.Unblock(b.Path);
            _blocks.Remove(b);
        }
    }

    private void AddEvent(DateTimeOffset now, string quotaId, string title, string text, bool blocked)
    {
        _events.Insert(0, new QuotaEventDto(_nextEventId++, now, quotaId, title, text, blocked));
        if (_events.Count > MaxEvents) _events.RemoveRange(MaxEvents, _events.Count - MaxEvents);
    }

    private void Save() => _save(new NetControlState
    {
        Blocks = _blocks.ToList(),
        Quotas = _quotas.ToList(),
        Marks = _evaluator.Marks.ToList(),
        Events = _events.ToList(),
        NextEventId = _nextEventId,
    });

    private static bool SamePath(string a, string b) => string.Equals(ProgramRules.Key(a), ProgramRules.Key(b), StringComparison.Ordinal);
}
