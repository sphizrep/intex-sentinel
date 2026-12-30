using IntExt.Core.NetControl;

namespace IntExt.Core.Programs;

/// <summary>Esito del controllo della firma digitale di un eseguibile (solo sul PC, con WinVerifyTrust).</summary>
public enum SignatureState
{
    /// <summary>Firma non leggibile (file sparito o non apribile): non fa scattare avvisi.</summary>
    Unknown,

    /// <summary>Firmato, e Windows si fida del certificato.</summary>
    Signed,

    /// <summary>Nessuna firma.</summary>
    Unsigned,

    /// <summary>Firma presente ma il file è stato modificato dopo la firma.</summary>
    Invalid,

    /// <summary>Il certificato di chi ha firmato è stato revocato (secondo la cache di Windows).</summary>
    Revoked,

    /// <summary>Firmato, ma Windows non si fida del certificato (autofirmato, scaduto, catena incompleta).</summary>
    Untrusted,
}

/// <summary>Firma di un eseguibile, con l'impronta del file per accorgersi delle modifiche.</summary>
public sealed record SignatureInfo(SignatureState State, string? Signer, DateTimeOffset CheckedAt)
{
    /// <summary>Impronta del certificato di chi ha firmato (null se non firmato).</summary>
    public string? Thumbprint { get; init; }

    /// <summary>Dimensione e ultima modifica del file al momento del controllo: se cambiano si ricontrolla la firma.</summary>
    public long FileSize { get; init; }
    public DateTimeOffset? FileTime { get; init; }

    /// <summary>SHA-256 del file, solo per i file senza firma valida: è l'unico modo di accorgersi che sono cambiati.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Precisazione, es. «revoca non verificabile: nessun dato nella cache di Windows».</summary>
    public string? Note { get; init; }

    /// <summary>Firma da guardare con attenzione: non valida, revocata o non attendibile.</summary>
    public bool IsSuspicious => State is SignatureState.Invalid or SignatureState.Revoked or SignatureState.Untrusted;

    /// <summary>Testo breve per tabelle e avvisi.</summary>
    public string Text => State switch
    {
        SignatureState.Signed => L.T("program-watch.signed-by", Signer ?? "?"),
        SignatureState.Unsigned => L.T("program-watch.not-signed"),
        SignatureState.Invalid => L.T("program-watch.signature-not-valid-file-modified-after"),
        SignatureState.Revoked => L.T("program-watch.signature-revoked", Signer is null ? "" : $" ({Signer})"),
        SignatureState.Untrusted => L.T("program-watch.signature-not-trusted", Signer is null ? "" : $" ({Signer})"),
        _ => L.T("program-watch.signature-cant-be-read"),
    };
}

/// <summary>Decisione dell'utente su un programma.</summary>
public enum ProgramDecision
{
    /// <summary>Avviso non ancora deciso: il programma funziona normalmente (nessun blocco a priori).</summary>
    Pending,

    /// <summary>«Va bene», oppure già conosciuto dallo storico alla prima attivazione.</summary>
    Known,

    /// <summary>Bloccato in rete (blocco per programma di Protezione › Programmi e quote).</summary>
    Blocked,
}

public enum ProgramAlertKind
{
    /// <summary>Un programma mai visto usa la rete per la prima volta.</summary>
    New,

    /// <summary>Un programma conosciuto è cambiato: firma sparita o di un altro editore, oppure file non firmato modificato.</summary>
    Modified,
}

/// <summary>Un programma dell'elenco interno dei programmi conosciuti.</summary>
public sealed record KnownProgramDto(string Path, string Name, DateTimeOffset FirstSeen, ProgramDecision Decision)
{
    public SignatureInfo? Signature { get; init; }

    /// <summary>Entrato nell'elenco dallo storico del traffico, alla prima attivazione (nessun avviso per lui).</summary>
    public bool FromHistory { get; init; }

    /// <summary>Prima destinazione vista (indirizzo:porta), per i programmi entrati con un avviso.</summary>
    public string? FirstDestination { get; init; }

    public DateTimeOffset? DecidedAt { get; init; }
}

/// <summary>Avviso «Programmi nuovi in rete».</summary>
public sealed record ProgramAlertDto(
    long Id, DateTimeOffset Time, ProgramAlertKind Kind, string Path, string Name, string? Destination,
    SignatureInfo? Signature, ProgramDecision Status)
{
    /// <summary>Nome host della destinazione, se noto.</summary>
    public string? Host { get; init; }

    /// <summary>Per un programma modificato: cosa è cambiato.</summary>
    public string? Change { get; init; }

    public string Title => Kind == ProgramAlertKind.New ? L.T("program-watch.new-program-on-network") : L.T("program-watch.program-changed");
}

/// <summary>Un programma visto usare la rete.</summary>
public sealed record ProgramSighting(string Path, string Name, DateTimeOffset Time, string? Destination = null, string? Host = null);

/// <summary>Stato salvato dal servizio in %ProgramData%\IntExtMonitor\programs.json.</summary>
public sealed class ProgramWatchState
{
    public bool Enabled { get; set; } = true;
    public bool Seeded { get; set; }
    public DateTimeOffset? SeededAt { get; set; }
    public List<KnownProgramDto> Programs { get; set; } = new();
    public List<ProgramAlertDto> Alerts { get; set; } = new();
    public long NextId { get; set; } = 1;
}

/// <summary>Risposta a GetProgramWatch: elenco dei programmi conosciuti e avvisi.</summary>
public sealed record ProgramWatchDto(bool Enabled, bool Seeded, DateTimeOffset? SeededAt,
    IReadOnlyList<KnownProgramDto> Programs, IReadOnlyList<ProgramAlertDto> Alerts)
{
    public string? Problem { get; init; }
}

/// <summary>
/// Regole di «Programmi nuovi in rete» (1.1.0):
///  - alla prima attivazione l'elenco si riempie dallo storico del traffico (nessuna raffica di avvisi);
///  - un avviso quando un programma mai visto usa la rete per la prima volta;
///  - un avviso quando un programma conosciuto cambia: firma sparita, non più valida, revocata o di un altro editore,
///    oppure file non firmato con contenuto diverso. Un aggiornamento firmato dallo stesso editore non avvisa;
///  - nessun blocco a priori: finché l'utente non decide il programma funziona;
///  - l'elenco è indipendente dallo storico (che scade o si cancella) e ricorda firma e decisione.
/// Thread-safe. Non legge file né firme: lo fa chi chiama (servizio), qui solo le regole.
/// </summary>
public sealed class ProgramWatchBook
{
    public const int MaxAlerts = 200;
    public const int MaxPrograms = 5000;

    private readonly Lock _lock = new();
    private readonly ProgramWatchState _state;
    private readonly Dictionary<string, KnownProgramDto> _programs;

    public ProgramWatchBook(ProgramWatchState? state = null)
    {
        _state = state ?? new ProgramWatchState();
        _state.Programs ??= new();
        _state.Alerts ??= new();
        _programs = new Dictionary<string, KnownProgramDto>(StringComparer.Ordinal);
        foreach (var p in _state.Programs.Where(p => !string.IsNullOrWhiteSpace(p.Path)))
            _programs[ProgramRules.Key(p.Path)] = p;
        _state.NextId = Math.Max(_state.NextId, _state.Alerts.Select(a => a.Id + 1).DefaultIfEmpty(1).Max());
    }

    /// <summary>Dopo ogni modifica, per salvare.</summary>
    public event Action<ProgramWatchState>? Changed;

    public bool Enabled { get { lock (_lock) return _state.Enabled; } }
    public bool Seeded { get { lock (_lock) return _state.Seeded; } }

    public IReadOnlyList<KnownProgramDto> Programs
    {
        get { lock (_lock) return _programs.Values.OrderByDescending(p => p.FirstSeen).ToList(); }
    }

    /// <summary>Gli avvisi, il più recente per primo.</summary>
    public IReadOnlyList<ProgramAlertDto> Alerts
    {
        get { lock (_lock) return _state.Alerts.OrderByDescending(a => a.Id).ToList(); }
    }

    public KnownProgramDto? Find(string path)
    {
        lock (_lock) return _programs.GetValueOrDefault(ProgramRules.Key(path));
    }

    public ProgramWatchDto Read(string? problem = null)
    {
        lock (_lock)
            return new ProgramWatchDto(_state.Enabled, _state.Seeded, _state.SeededAt,
                _programs.Values.OrderByDescending(p => p.FirstSeen).ToList(), _state.Alerts.OrderByDescending(a => a.Id).ToList())
            {
                Problem = problem,
            };
    }

    public void SetEnabled(bool on)
    {
        lock (_lock)
        {
            if (_state.Enabled == on) return;
            _state.Enabled = on;
        }
        RaiseChanged();
    }

    /// <summary>
    /// Prima attivazione: tutti i programmi già visti in rete (storico del traffico e connessioni di adesso) diventano
    /// conosciuti, senza avvisi. Ritorna quanti ne sono entrati. Da quel momento avvisa solo per i programmi nuovi.
    /// </summary>
    public int Seed(IEnumerable<ProgramSighting> sightings, DateTimeOffset now)
    {
        var added = 0;
        lock (_lock)
        {
            foreach (var s in sightings)
            {
                if (string.IsNullOrWhiteSpace(s.Path)) continue;
                var key = ProgramRules.Key(s.Path);
                if (_programs.TryGetValue(key, out var existing))
                {
                    if (s.Time < existing.FirstSeen) _programs[key] = existing with { FirstSeen = s.Time };
                    continue;
                }
                _programs[key] = new KnownProgramDto(ProgramRules.Normalize(s.Path), s.Name, s.Time, ProgramDecision.Known) { FromHistory = true };
                added++;
            }
            _state.Seeded = true;
            _state.SeededAt = now;
            TrimProgramsLocked();
        }
        RaiseChanged();
        return added;
    }

    /// <summary>
    /// True se serve leggere la firma del file: programma mai visto, firma mai letta, oppure dimensione o data del file
    /// diverse dall'ultimo controllo. Così un programma che apre mille connessioni si controlla una volta sola.
    /// </summary>
    public bool NeedsCheck(string path, long size, DateTimeOffset? fileTime)
    {
        lock (_lock)
        {
            if (!_state.Enabled) return false;
            if (!_programs.TryGetValue(ProgramRules.Key(path), out var p) || p.Signature is not { } s) return true;
            return s.State == SignatureState.Unknown || s.FileSize != size || s.FileTime != fileTime;
        }
    }

    /// <summary>
    /// Un programma usa la rete e la sua firma è stata appena letta. Ritorna il nuovo avviso, o null se non serve.
    /// </summary>
    public ProgramAlertDto? Observe(ProgramSighting sighting, SignatureInfo signature, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(sighting.Path)) return null;
        var key = ProgramRules.Key(sighting.Path);
        ProgramAlertDto? alert = null;
        lock (_lock)
        {
            if (!_state.Enabled) return null;
            if (!_programs.TryGetValue(key, out var known))
            {
                // Programmi che si aggiornano in una cartella nuova a ogni versione (es. ...\app-1.2.3\Discord.exe): stesso nome
                // di file e stessa firma valida di un programma conosciuto = aggiornamento normale, nessun avviso.
                var update = signature.State == SignatureState.Signed && FindUpdateOfLocked(sighting.Path, signature.Signer) is not null;
                _programs[key] = new KnownProgramDto(ProgramRules.Normalize(sighting.Path), sighting.Name, now,
                    update ? ProgramDecision.Known : ProgramDecision.Pending)
                {
                    Signature = signature,
                    FirstDestination = sighting.Destination,
                };
                TrimProgramsLocked();
                if (!update) alert = AddAlertLocked(ProgramAlertKind.New, sighting, signature, null, now);
            }
            else
            {
                var change = known.Signature is { } before ? ChangeOf(before, signature) : null;
                // L'ultima firma letta diventa il riferimento (un aggiornamento firmato dallo stesso editore la rinnova).
                // Una lettura non riuscita invece non cancella quella buona.
                var updated = signature.State == SignatureState.Unknown && known.Signature is not null ? known : known with { Signature = signature };
                if (change is not null && known.Decision != ProgramDecision.Blocked)
                {
                    updated = updated with { Decision = ProgramDecision.Pending };
                    if (!_state.Alerts.Any(a => a.Status == ProgramDecision.Pending && ProgramRules.Key(a.Path) == key))
                        alert = AddAlertLocked(ProgramAlertKind.Modified, sighting, signature, change, now);
                }
                if (updated == known) return null;
                _programs[key] = updated;
                // Riletta e trovata uguale: cambia solo la data del controllo, non serve riscrivere il file su disco.
                if (known.Signature is { } old && updated == known with { Signature = old with { CheckedAt = signature.CheckedAt } }) return null;
            }
        }
        RaiseChanged();
        return alert;
    }

    /// <summary>«Va bene», Blocca, Sblocca: salva la decisione e chiude gli avvisi in attesa di quel programma.</summary>
    public bool Decide(string path, ProgramDecision decision, DateTimeOffset now, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (decision == ProgramDecision.Pending) throw new ArgumentException(L.T("program-watch.decision-must-be-fine-or-blocked"), nameof(decision));
        var key = ProgramRules.Key(path);
        lock (_lock)
        {
            var changed = false;
            if (_programs.TryGetValue(key, out var known))
            {
                if (known.Decision != decision)
                {
                    _programs[key] = known with { Decision = decision, DecidedAt = now };
                    changed = true;
                }
            }
            else
            {
                var p = ProgramRules.Normalize(path);
                _programs[key] = new KnownProgramDto(p, name ?? ProgramRules.FileName(p), now, decision) { DecidedAt = now };
                TrimProgramsLocked();
                changed = true;
            }
            for (var i = 0; i < _state.Alerts.Count; i++)
                if (_state.Alerts[i].Status == ProgramDecision.Pending && ProgramRules.Key(_state.Alerts[i].Path) == key)
                {
                    _state.Alerts[i] = _state.Alerts[i] with { Status = decision };
                    changed = true;
                }
            if (!changed) return false;
        }
        RaiseChanged();
        return true;
    }

    /// <summary>Lo stesso programma è stato sbloccato: se era Bloccato dall'elenco torna «Va bene».</summary>
    public bool OnUnblocked(string path, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        lock (_lock)
        {
            if (!_programs.TryGetValue(ProgramRules.Key(path), out var known) || known.Decision != ProgramDecision.Blocked) return false;
        }
        return Decide(path, ProgramDecision.Known, now);
    }

    /// <summary>
    /// Cosa è cambiato tra due letture della firma, o null se niente di preoccupante (stessa firma, stesso editore,
    /// oppure file che prima non era firmato e ora lo è).
    /// </summary>
    public static string? ChangeOf(SignatureInfo before, SignatureInfo now)
    {
        if (now.State == SignatureState.Unknown || before.State == SignatureState.Unknown) return null;
        var hadSigner = before.State is SignatureState.Signed or SignatureState.Untrusted;
        if (hadSigner)
        {
            return now.State switch
            {
                SignatureState.Signed or SignatureState.Untrusted when SameSigner(before.Signer, now.Signer) =>
                    before.State == SignatureState.Signed && now.State == SignatureState.Untrusted
                        ? L.T("program-watch.windows-no-longer-trusts-signature", now.Signer) : null,
                SignatureState.Signed or SignatureState.Untrusted => L.T("program-watch.its-now-signed-by-instead", now.Signer ?? "?", before.Signer ?? "?"),
                SignatureState.Unsigned => L.T("program-watch.signature-is-gone-file-is-no", before.Signer ?? "?"),
                SignatureState.Invalid => L.T("program-watch.signature-is-no-longer-valid-file"),
                SignatureState.Revoked => L.T("program-watch.certificate-has-been-revoked", now.Signer ?? before.Signer ?? "?"),
                _ => null,
            };
        }
        // Prima senza firma valida.
        return now.State switch
        {
            SignatureState.Signed or SignatureState.Untrusted => null,
            SignatureState.Invalid when before.State != SignatureState.Invalid => L.T("program-watch.signature-isnt-valid-file-was-modified"),
            SignatureState.Revoked when before.State != SignatureState.Revoked => L.T("program-watch.certificate-has-been-revoked", now.Signer ?? "?"),
            _ when before.Sha256 is { } a && now.Sha256 is { } b && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase) =>
                L.T("program-watch.unsigned-file-has-changed-its-contents"),
            _ => null,
        };
    }

    /// <summary>Programma conosciuto («Va bene» o dallo storico) con lo stesso nome di file e la stessa firma valida.</summary>
    private KnownProgramDto? FindUpdateOfLocked(string path, string? signer)
    {
        if (string.IsNullOrWhiteSpace(signer)) return null;
        var name = ProgramRules.FileName(path);
        return _programs.Values.FirstOrDefault(p =>
            p.Decision == ProgramDecision.Known &&
            string.Equals(ProgramRules.FileName(p.Path), name, StringComparison.OrdinalIgnoreCase) &&
            p.Signature is { State: SignatureState.Signed } s && SameSigner(s.Signer, signer));
    }

    private static bool SameSigner(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private ProgramAlertDto AddAlertLocked(ProgramAlertKind kind, ProgramSighting s, SignatureInfo signature, string? change, DateTimeOffset now)
    {
        var alert = new ProgramAlertDto(_state.NextId++, now, kind, ProgramRules.Normalize(s.Path), s.Name, s.Destination, signature, ProgramDecision.Pending)
        {
            Host = s.Host,
            Change = change,
        };
        _state.Alerts.Add(alert);
        if (_state.Alerts.Count > MaxAlerts) _state.Alerts.RemoveRange(0, _state.Alerts.Count - MaxAlerts);
        return alert;
    }

    /// <summary>Oltre il limite di sicurezza escono i conosciuti dallo storico più vecchi (mai quelli decisi dall'utente).</summary>
    private void TrimProgramsLocked()
    {
        if (_programs.Count <= MaxPrograms) return;
        foreach (var key in _programs.Where(p => p.Value.FromHistory && p.Value.DecidedAt is null)
                     .OrderBy(p => p.Value.FirstSeen).Take(_programs.Count - MaxPrograms).Select(p => p.Key).ToList())
            _programs.Remove(key);
    }

    private void RaiseChanged()
    {
        ProgramWatchState copy;
        lock (_lock)
        {
            _state.Programs = _programs.Values.ToList();
            copy = new ProgramWatchState
            {
                Enabled = _state.Enabled, Seeded = _state.Seeded, SeededAt = _state.SeededAt,
                Programs = _state.Programs.ToList(), Alerts = _state.Alerts.ToList(), NextId = _state.NextId,
            };
        }
        Changed?.Invoke(copy);
    }
}
