using System.Net;
using IntExt.Core.Ipc;

namespace IntExt.Core.Alerts;

/// <summary>Stato salvato su disco: alert recenti, destinazioni vagliate, contatore degli id.</summary>
public sealed record AlertBookState(List<AlertDto> Alerts, List<VettedDto> Vetted, long NextId);

/// <summary>
/// Regole degli alert e della lista "Vagliate":
///  - un alert alla prima occorrenza di una destinazione (IP) in blacklist;
///  - nessun nuovo alert per un IP bloccato, consentito da un alert o con un alert ancora in attesa;
///  - un IP sbloccato dopo un blocco torna "da vagliare": alla connessione successiva nuovo alert;
///  - Blocca/Consenti salva la decisione nelle Vagliate e aggiorna gli alert di quell'IP.
/// Thread-safe. Non sa nulla del firewall: lo applica chi chiama <see cref="Decide"/>.
/// </summary>
public sealed class AlertBook
{
    public const int MaxAlerts = 200;

    private readonly Lock _lock = new();
    private readonly List<AlertDto> _alerts;
    private readonly Dictionary<string, VettedDto> _vetted;
    private long _nextId;

    public AlertBook(AlertBookState? state = null)
    {
        _alerts = state?.Alerts.ToList() ?? [];
        _vetted = (state?.Vetted ?? []).ToDictionary(v => NormalizeAddress(v.Address));
        _nextId = Math.Max(state?.NextId ?? 1, _alerts.Select(a => a.Id + 1).DefaultIfEmpty(1).Max());
    }

    /// <summary>Notificato dopo ogni modifica, per salvare lo stato.</summary>
    public event Action<AlertBookState>? Changed;

    public IReadOnlyList<AlertDto> Alerts
    {
        get { lock (_lock) return _alerts.OrderByDescending(a => a.Time).ToList(); }
    }

    public IReadOnlyList<VettedDto> Vetted
    {
        get { lock (_lock) return _vetted.Values.OrderByDescending(v => v.DecidedAt).ToList(); }
    }

    public VettedStatus? StatusOf(string address)
    {
        lock (_lock) return _vetted.TryGetValue(NormalizeAddress(address), out var v) ? v.Status : null;
    }

    /// <summary>Una connessione verso un IP in blacklist è appena comparsa. Ritorna il nuovo alert, o null se non serve.</summary>
    public AlertDto? OnBlacklistedConnection(ConnectionDto c, DateTimeOffset now, string? domain = null,
        Blacklists.NotBlockedReason? notBlocked = null)
    {
        if (c.Blacklists.Count == 0) return null;
        var address = NormalizeAddress(c.RemoteAddress);
        AlertDto alert;
        lock (_lock)
        {
            if (_vetted.TryGetValue(address, out var vetted) && !vetted.AlertAgain) return null;
            if (_alerts.Any(a => a.Status == VettedStatus.Pending && NormalizeAddress(a.RemoteAddress) == address)) return null;

            alert = new AlertDto(_nextId++, now, c.ProcessName, c.ProcessPath, address, c.RemotePort, c.Host, c.Blacklists, VettedStatus.Pending)
            {
                Domain = domain,
                NotBlocked = notBlocked,
            };
            AddAlert(alert);
        }
        RaiseChanged();
        return alert;
    }

    /// <summary>
    /// Blocco automatico o preventivo già applicato dal servizio: registra l'alert (stato Bloccata) e la decisione nelle
    /// Vagliate. Ritorna null, senza toccare nulla, se la destinazione è già bloccata o se l'utente l'ha consentita:
    /// una destinazione Consentita non viene mai bloccata in automatico.
    /// </summary>
    public AlertDto? RecordAutomaticBlock(
        string address, int port, string processName, string? processPath, string? host,
        IReadOnlyList<string> blacklists, string? domain, AlertKind kind, DateTimeOffset now,
        DateTimeOffset? expiresAt = null)
    {
        address = NormalizeAddress(address);
        AlertDto alert;
        lock (_lock)
        {
            if (_vetted.TryGetValue(address, out var vetted)) return null; // Bloccata: niente da fare; Consentita: mai in automatico
            alert = new AlertDto(_nextId++, now, processName, processPath, address, port, host, blacklists, VettedStatus.Blocked)
            {
                Kind = kind,
                Domain = domain,
                BlockedUntil = expiresAt,
            };
            for (var i = 0; i < _alerts.Count; i++)
                if (NormalizeAddress(_alerts[i].RemoteAddress) == address && _alerts[i].Status == VettedStatus.Pending)
                    _alerts[i] = _alerts[i] with { Status = VettedStatus.Blocked };
            AddAlert(alert);
            _vetted[address] = new VettedDto(address, VettedStatus.Blocked, now, host, processName, blacklists)
            {
                ExpiresAt = expiresAt, Domain = domain,
            };
        }
        RaiseChanged();
        return alert;
    }

    /// <summary>
    /// Controllo retroattivo: la destinazione, contattata l'ultima volta in <paramref name="lastContact"/>, è entrata in
    /// una lista. Crea un alert in attesa, se la destinazione non è già vagliata e non ha un alert in attesa.
    /// </summary>
    public AlertDto? OnRetroactiveMatch(
        string address, string processName, string? processPath, string? host,
        IReadOnlyList<string> blacklists, string? domain, DateTimeOffset lastContact, DateTimeOffset now)
    {
        address = NormalizeAddress(address);
        AlertDto alert;
        lock (_lock)
        {
            if (_vetted.ContainsKey(address)) return null;
            if (_alerts.Any(a => NormalizeAddress(a.RemoteAddress) == address)) return null;
            alert = new AlertDto(_nextId++, now, processName, processPath, address, 0, host, blacklists, VettedStatus.Pending)
            {
                Kind = AlertKind.Retroactive,
                Domain = domain,
                LastContact = lastContact,
            };
            AddAlert(alert);
        }
        RaiseChanged();
        return alert;
    }

    private void AddAlert(AlertDto alert)
    {
        _alerts.Add(alert);
        if (_alerts.Count > MaxAlerts)
            _alerts.RemoveRange(0, _alerts.Count - MaxAlerts); // in ordine di inserimento: via i più vecchi
    }

    /// <summary>Indirizzi che l'utente ha segnato Consentiti: esclusi da ogni blocco automatico o preventivo.</summary>
    public IReadOnlySet<string> AllowedAddresses
    {
        get { lock (_lock) return _vetted.Values.Where(v => v.Status == VettedStatus.Allowed).Select(v => v.Address).ToHashSet(); }
    }

    /// <summary>
    /// Un altro indirizzo dello stesso dominio bloccato insieme a quello dell'alert (blocco automatico di un dominio):
    /// entra nelle Vagliate come Bloccata, senza un alert in più. False se era già vagliato (Consentita resta tale).
    /// </summary>
    public bool RecordSiblingBlock(string address, string domain, string processName, IReadOnlyList<string> blacklists, DateTimeOffset now,
        DateTimeOffset? expiresAt = null)
    {
        address = NormalizeAddress(address);
        lock (_lock)
        {
            if (_vetted.ContainsKey(address)) return false;
            _vetted[address] = new VettedDto(address, VettedStatus.Blocked, now, domain, processName, blacklists)
            {
                ExpiresAt = expiresAt, Domain = domain,
            };
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Quanti indirizzi tiene bloccati da solo un dominio segnalato (quelli confermati dall'utente non contano).</summary>
    public int AutomaticBlocksOf(string domain)
    {
        lock (_lock)
            return _vetted.Values.Count(v => v.Status == VettedStatus.Blocked && v.ExpiresAt is not null && v.Domain == domain);
    }

    /// <summary>Blocchi automatici arrivati alla scadenza senza una conferma.</summary>
    public IReadOnlyList<VettedDto> ExpiredBlocks(DateTimeOffset now)
    {
        lock (_lock) return _vetted.Values.Where(v => v.Status == VettedStatus.Blocked && v.ExpiresAt <= now).ToList();
    }

    /// <summary>
    /// Toglie dalle Vagliate un blocco automatico scaduto: la destinazione torna da vagliare e, se viene ricontattata, lo
    /// scudo la riblocca. False se nel frattempo l'utente l'ha confermata o consentita.
    /// </summary>
    public bool Expire(string address, DateTimeOffset now)
    {
        address = NormalizeAddress(address);
        lock (_lock)
        {
            if (!_vetted.TryGetValue(address, out var v) || v.Status != VettedStatus.Blocked || !(v.ExpiresAt <= now)) return false;
            _vetted.Remove(address);
            for (var i = 0; i < _alerts.Count; i++)
                if (_alerts[i].Status == VettedStatus.Blocked && NormalizeAddress(_alerts[i].RemoteAddress) == address)
                    _alerts[i] = _alerts[i] with { Expired = true };
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Quando la destinazione è stata segnata Bloccata, o null se non lo è.</summary>
    public DateTimeOffset? BlockedSince(string address)
    {
        lock (_lock)
            return _vetted.TryGetValue(NormalizeAddress(address), out var v) && v.Status == VettedStatus.Blocked ? v.DecidedAt : null;
    }

    /// <summary>
    /// Registra Blocca o Consenti per un IP (da un alert o dalla lista Vagliate). Blocca su un blocco automatico lo conferma:
    /// da lì in poi non scade più.
    /// </summary>
    public VettedDto Decide(string address, VettedStatus status, DateTimeOffset now)
    {
        if (status == VettedStatus.Pending) throw new ArgumentException(L.T("alert-book.decision-must-be-blocked-or-allowed"), nameof(status));
        address = NormalizeAddress(address);
        VettedDto entry;
        lock (_lock)
        {
            var latestAlert = _alerts.LastOrDefault(a => NormalizeAddress(a.RemoteAddress) == address);
            _vetted.TryGetValue(address, out var previous);
            entry = new VettedDto(
                address, status, now,
                latestAlert?.Host ?? previous?.Host,
                latestAlert?.ProcessName ?? previous?.LastProcessName,
                latestAlert?.Blacklists ?? previous?.Blacklists ?? [])
            {
                // Sblocco di una destinazione bloccata: alla prossima connessione l'utente rivede l'alert.
                // Consenti su un alert (prima decisione o dopo un nuovo alert) invece la silenzia.
                AlertAgain = status == VettedStatus.Allowed && previous?.Status == VettedStatus.Blocked,
            };
            _vetted[address] = entry;

            for (var i = 0; i < _alerts.Count; i++)
                if (NormalizeAddress(_alerts[i].RemoteAddress) == address)
                    _alerts[i] = _alerts[i] with { Status = status, BlockedUntil = null, Expired = false };
        }
        RaiseChanged();
        return entry;
    }

    public AlertBookState State
    {
        get { lock (_lock) return new AlertBookState(_alerts.ToList(), _vetted.Values.ToList(), _nextId); }
    }

    private void RaiseChanged() => Changed?.Invoke(State);

    /// <summary>Forma canonica dell'IP, così "::ffff:1.2.3.4" e "1.2.3.4" sono la stessa destinazione.</summary>
    public static string NormalizeAddress(string address)
    {
        if (!IPAddress.TryParse(address, out var ip)) throw new FormatException(L.T("alert-book.address-not-valid", address));
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return ip.ToString();
    }
}
