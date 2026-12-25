using IntExt.Core.Ipc;

namespace IntExt.Core.Alerts;

/// <summary>Stato salvato su disco: totale per indirizzo e ultimi tentativi.</summary>
public sealed record BlockedAttemptState(Dictionary<string, long> Totals, List<BlockedAttemptDto> Recent);

/// <summary>
/// Conta i tentativi di comunicare con destinazioni bloccate. Lo stesso tentativo può essere segnalato più volte
/// (ritrasmissioni, o da due fonti diverse): eventi con le stesse porte entro <see cref="MergeWindow"/> contano una volta.
/// Thread-safe.
/// </summary>
public sealed class BlockedAttemptLog
{
    public const int MaxRecentPerAddress = 1000;
    public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, long> _totals;
    private readonly Dictionary<string, List<BlockedAttemptDto>> _recent = new();

    public BlockedAttemptLog(BlockedAttemptState? state = null)
    {
        _totals = new Dictionary<string, long>(state?.Totals ?? []);
        foreach (var a in state?.Recent ?? [])
        {
            if (!_recent.TryGetValue(a.Address, out var list)) _recent[a.Address] = list = [];
            list.Add(a);
        }
        foreach (var list in _recent.Values) list.Sort((x, y) => x.Time.CompareTo(y.Time));
    }

    /// <summary>Dopo ogni nuovo tentativo contato.</summary>
    public event Action? Changed;

    /// <summary>Registra un tentativo. False se era un doppione di uno appena contato.</summary>
    public bool Record(BlockedAttemptDto attempt)
    {
        attempt = attempt with { Address = AlertBook.NormalizeAddress(attempt.Address) };
        lock (_lock)
        {
            if (!_recent.TryGetValue(attempt.Address, out var list)) _recent[attempt.Address] = list = [];
            for (var i = list.Count - 1; i >= 0 && attempt.Time - list[i].Time <= MergeWindow; i--)
            {
                var prev = list[i];
                if (prev.RemotePort == attempt.RemotePort && prev.LocalPort == attempt.LocalPort)
                {
                    // Stesso tentativo: teniamo il nome del programma se la nuova fonte lo conosce.
                    if (prev.Program is null && attempt.Program is not null) list[i] = prev with { Program = attempt.Program };
                    return false;
                }
            }
            list.Add(attempt);
            if (list.Count > MaxRecentPerAddress) list.RemoveRange(0, list.Count - MaxRecentPerAddress);
            _totals[attempt.Address] = _totals.GetValueOrDefault(attempt.Address) + 1;
        }
        Changed?.Invoke();
        return true;
    }

    public long CountOf(string address)
    {
        lock (_lock) return _totals.GetValueOrDefault(AlertBook.NormalizeAddress(address));
    }

    public DateTimeOffset? LastOf(string address)
    {
        lock (_lock)
            return _recent.TryGetValue(AlertBook.NormalizeAddress(address), out var l) && l.Count > 0 ? l[^1].Time : null;
    }

    /// <summary>Ultimi tentativi verso un indirizzo, dal più recente.</summary>
    public IReadOnlyList<BlockedAttemptDto> For(string address)
    {
        lock (_lock)
            return _recent.TryGetValue(AlertBook.NormalizeAddress(address), out var l)
                ? l.AsEnumerable().Reverse().ToList()
                : [];
    }

    public long Total
    {
        get { lock (_lock) return _totals.Values.Sum(); }
    }

    /// <summary>Tentativi da un certo istante (tra quelli conservati).</summary>
    public long Since(DateTimeOffset time)
    {
        lock (_lock) return _recent.Values.Sum(l => (long)l.Count(a => a.Time >= time));
    }

    public BlockedAttemptState State
    {
        get { lock (_lock) return new BlockedAttemptState(new Dictionary<string, long>(_totals), _recent.Values.SelectMany(l => l).ToList()); }
    }
}
