using System.Collections.Concurrent;
using System.Net;
using IntExt.Core.Alerts;
using IntExt.Core.Blacklists;
using IntExt.Core.Ipc;
using IntExt.Core.Traffic;
using IntExt.Service.Alerts;
using IntExt.Service.Monitoring;
using IntExt.Windows.Firewall;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntExt.Service.Blacklists;

/// <summary>
/// Scudo (fase 3): decide che cosa fare per ogni connessione segnalata (avviso, blocco automatico, blocco preventivo),
/// tiene allineate le regole del blocco preventivo delle liste di IP, blocca in anticipo gli IP dei domini in lista
/// appena il DNS li restituisce e, dopo ogni download, controlla lo storico del traffico (controllo retroattivo).
/// Le regole del firewall nascono solo con le opzioni accese dall'utente nella pagina Blacklist.
/// </summary>
public sealed class ShieldService(
    IReadOnlyList<BlacklistSource> sources,
    BlacklistMatcher matcher,
    ShieldStore shield,
    AlertStore alerts,
    FirewallManager firewall,
    ConnectionTracker tracker,
    HostNameCache hosts,
    BlacklistWorker blacklists,
    ManualBlacklistStore manual,
    IntExt.Service.NetControl.NetControlHost netControl,
    IntExt.Service.Ipc.ActionRecorder actions,
    EssentialServices essential,
    ILogger<ShieldService> logger) : IHostedService
{
    /// <summary>Al massimo tanti alert retroattivi per download: oltre, solo una riga nel registro.</summary>
    public const int MaxRetroactiveAlerts = 20;

    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly ConcurrentDictionary<string, string?> _preventiveProblem = new();
    private readonly ConcurrentDictionary<string, int> _preventiveRules = new();
    private readonly ConcurrentDictionary<string, string> _appliedSignature = new();
    private string _allowedSignature = "";

    /// <summary>Domini già bloccati in automatico (dominio della lista → liste): i loro nuovi indirizzi si bloccano appena il DNS li dà.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _autoDomains = new(StringComparer.Ordinal);

    /// <summary>Ultima connessione arrivata a una destinazione già bloccata (la regola non ha avuto effetto).</summary>
    private (DateTimeOffset Time, string Process, string Address)? _leak;

    private string? _firewallProblem;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Per quanto resta l'avviso dopo una connessione passata nonostante il blocco.</summary>
    public static readonly TimeSpan LeakWarningFor = TimeSpan.FromHours(1);

    /// <summary>Dopo quanto dal blocco una nuova connessione vuol dire che la regola non funziona.</summary>
    public static readonly TimeSpan LeakGrace = TimeSpan.FromSeconds(5);

    private ShieldSettings Settings => shield.Settings;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        tracker.BlacklistedConnectionSeen += OnBlacklistedConnection;
        tracker.ConnectionSeen += OnConnectionSeen;
        hosts.Recorded += OnDnsAnswer;
        blacklists.ListLoaded += OnListLoaded;
        manual.Applied += OnManualChanged;
        alerts.Book.Changed += OnBookChanged;
        _allowedSignature = Signature(alerts.Book.AllowedAddresses);
        essential.SetNetwork(NetworkServers.Read());
        // All'avvio: regole preventive allineate alle scelte salvate (anche quelle da togliere).
        _ = Task.Run(async () =>
        {
            // Blocco diretto: i filtri WFP vivono solo finché il servizio è acceso, si ricreano dalle regole dell'app.
            try
            {
                var restored = firewall.RestoreDirectBlocks();
                logger.LogInformation("Blocco diretto (filtri WFP): {Count} regole attive{Problem}{Error}", restored,
                    firewall.DirectBlockProblem is { } p ? $", problema: {p}" : "",
                    firewall.DirectBlockLastError is { } e ? $", ultimo errore: {e}" : "");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Blocco diretto (filtri WFP) non ripristinato");
            }
            await SyncPreventiveAsync(null);
        }, CancellationToken.None);
        // Domini già bloccati in automatico prima di un riavvio: i nuovi indirizzi continuano a essere bloccati.
        foreach (var a in alerts.Book.Alerts.Where(a => a.Kind == AlertKind.AutoBlocked && a.Domain is not null && a.Status == VettedStatus.Blocked && !a.Expired))
            _autoDomains.TryAdd(a.Domain!, a.Blacklists);
        var stopping = _stop.Token;
        _ = Task.Run(() => WatchFirewallAsync(stopping), CancellationToken.None);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        tracker.BlacklistedConnectionSeen -= OnBlacklistedConnection;
        tracker.ConnectionSeen -= OnConnectionSeen;
        hosts.Recorded -= OnDnsAnswer;
        if (!_stop.IsCancellationRequested)
        {
            _stop.Cancel();
            _stop.Dispose();
        }
        blacklists.ListLoaded -= OnListLoaded;
        manual.Applied -= OnManualChanged;
        alerts.Book.Changed -= OnBookChanged;
        return Task.CompletedTask;
    }

    /// <summary>Nome visibile della lista (anche per "Aggiunti a mano").</summary>
    private string NameOf(string listId) =>
        listId == ManualBlacklist.Id ? ManualBlacklist.DisplayName : sources.FirstOrDefault(s => s.Id == listId)?.DisplayName ?? listId;

    private bool IsIpList(string listId) =>
        listId == ManualBlacklist.Id || sources.FirstOrDefault(s => s.Id == listId)?.Kind == BlacklistKind.Ip;

    /// <summary>Comando SetListPolicy della pagina Blacklist. Ritorna un messaggio d'errore o null.</summary>
    public string? SetPolicy(string? listId, ListMode? mode, bool preventive)
    {
        if (string.IsNullOrWhiteSpace(listId) || (listId != ManualBlacklist.Id && sources.All(s => s.Id != listId)))
            return "Lista sconosciuta.";
        if (mode is not { } m || !Enum.IsDefined(m)) return "Comportamento non indicato.";
        var policy = Settings.Set(listId, m, preventive);
        logger.LogInformation("Scudo: {List} → {Mode}, blocco preventivo {Preventive}", NameOf(listId), policy.Mode, policy.Preventive ? "acceso" : "spento");
        _ = Task.Run(() => SyncPreventiveAsync(listId), CancellationToken.None);
        return null;
    }

    /// <summary>Stato del blocco preventivo della lista: regole presenti e motivo se non è applicato.</summary>
    public (int Rules, string? Problem) PreventiveStatus(string listId) =>
        (_preventiveRules.GetValueOrDefault(listId), _preventiveProblem.GetValueOrDefault(listId));

    // ---------- Connessioni ----------

    private void OnBlacklistedConnection(ConnectionDto c)
    {
        if (!IPAddress.TryParse(c.RemoteAddress, out var ip)) return;
        var hits = matcher.Hits(ip, c.Host);
        var address = AlertBook.NormalizeAddress(c.RemoteAddress);
        var action = ShieldDecision.Decide(hits, Settings.For, alerts.Book.StatusOf(address));
        var domain = hits.Select(h => h.Domain).FirstOrDefault(d => d is not null);
        switch (action)
        {
            case ShieldAction.Alert:
            {
                var alert = alerts.Book.OnBlacklistedConnection(c, DateTimeOffset.Now, domain);
                if (alert is not null)
                    // Il registro eventi di Windows lo leggono anche gli altri account del PC: niente programmi né indirizzi (sono negli Avvisi).
                    logger.LogWarning("ALERT: destinazione segnalata da {Lists}. Dettagli negli Avvisi di InteX Sentinel.", string.Join(", ", alert.Blacklists));
                break;
            }
            case ShieldAction.AutoBlock:
            case ShieldAction.PreventiveBlock:
                BlockNow(ip, address, c.RemotePort, c.ProcessName, c.ProcessPath, c.Host, c.Blacklists, domain, hits,
                    action == ShieldAction.AutoBlock ? AlertKind.AutoBlocked : AlertKind.PreventiveBlocked);
                // Un dominio vive spesso su più indirizzi (IPv4 e IPv6): si bloccano tutti quelli che il DNS ha dato,
                // non solo quello usato da questa connessione, e da qui in poi anche quelli nuovi.
                // Solo se è una lista con il blocco acceso a contenere il dominio, non una che si limita ad avvisare.
                if (AutoBlockRules.DomainToBlock(hits, Settings.For) is { } toBlock && alerts.Book.StatusOf(address) == VettedStatus.Blocked)
                {
                    _autoDomains[toBlock] = c.Blacklists;
                    BlockSiblings(toBlock, address, c.ProcessName, c.Blacklists, hosts.AddressesOf(toBlock));
                }
                break;
        }
    }

    /// <summary>I blocchi automatici si fanno uno alla volta: il limite di indirizzi per dominio vale anche con più risposte DNS insieme.</summary>
    private readonly Lock _blocking = new();

    /// <summary>
    /// Blocca subito (regole firewall + chiusura delle connessioni TCP) e registra l'alert già deciso. Un servizio essenziale,
    /// o un dominio che ha già raggiunto il suo limite, diventa un avviso: solo se <paramref name="connected"/> (una risposta
    /// del DNS da sola non è ancora una connessione da segnalare).
    /// </summary>
    private void BlockNow(IPAddress ip, string address, int port, string process, string? path, string? host,
        IReadOnlyList<string> lists, string? domain, IReadOnlyList<ListHit> hits, AlertKind kind, bool connected = true)
    {
        lock (_blocking)
        {
            if (alerts.Book.StatusOf(address) is not null) return; // Consentita: mai; Bloccata: già fatto
            var blockingDomain = AutoBlockRules.BlockingDomain(hits, Settings.For);
            NotBlockedReason? refused =
                !AutoBlockRules.ChosenByUser(hits) && essential.IsEssential(ip, host, DateTimeOffset.Now) ? NotBlockedReason.Essential
                : blockingDomain is not null && alerts.Book.AutomaticBlocksOf(blockingDomain) >= AutoBlockRules.MaxAddressesPerDomain ? NotBlockedReason.DomainLimit
                : null;
            if (refused is { } reason)
            {
                if (connected && alerts.Book.OnBlacklistedConnection(
                        new ConnectionDto("", "", 0, address, port, "", 0, process, path, host, -1, -1, lists), DateTimeOffset.Now, domain, reason) is not null)
                    logger.LogWarning("ALERT senza blocco automatico ({Reason}): dettagli negli Avvisi di InteX Sentinel.", reason);
                return;
            }
            ApplyBlock(address, port, process, path, host, lists, domain, blockingDomain, kind);
        }
    }

    private void ApplyBlock(string address, int port, string process, string? path, string? host,
        IReadOnlyList<string> lists, string? domain, string? blockingDomain, AlertKind kind)
    {
        try
        {
            firewall.Block(address);
            var closed = FirewallManager.ResetTcpConnections(tracker.Current
                .Where(x => x.Protocol == "TCP" && IPAddress.TryParse(x.RemoteAddress, out _) && IPAddress.TryParse(x.LocalAddress, out _)
                            && AlertBook.NormalizeAddress(x.RemoteAddress) == address)
                .Select(x => (new IPEndPoint(IPAddress.Parse(x.LocalAddress), x.LocalPort),
                              new IPEndPoint(IPAddress.Parse(x.RemoteAddress), x.RemotePort))));
            var alert = alerts.Book.RecordAutomaticBlock(address, port, process, path, host, lists, blockingDomain ?? domain, kind, DateTimeOffset.Now,
                blockingDomain is null ? null : DateTimeOffset.Now + AutoBlockRules.DomainBlockFor);
            logger.LogWarning("BLOCCO {Kind}: destinazione segnalata da {Lists}, {Closed} connessioni chiuse. Dettagli negli Avvisi di InteX Sentinel.",
                kind, string.Join(", ", lists), closed);
            if (alert is not null)
                actions.RecordAutomatic(IntExt.Core.Security.ActionOrigin.Shield, "Indirizzo bloccato dallo Scudo", ShieldTarget(address, domain, lists));
            if (alert is null) logger.LogInformation("{Address} era già vagliata: decisione invariata", address);
        }
        catch (Exception ex)
        {
            // Senza firewall (servizio non elevato) si torna all'avviso: l'utente decide come sempre.
            logger.LogError(ex, "Blocco automatico di {Address} non riuscito: diventa un avviso", address);
            alerts.Book.OnBlacklistedConnection(
                new ConnectionDto("", "", 0, address, port, "", 0, process, path, host, -1, -1, lists), DateTimeOffset.Now, domain);
        }
    }

    /// <summary>
    /// Blocca (regole + Vagliate, senza alert in più) gli altri indirizzi pubblici del dominio. Gli indirizzi Consentiti
    /// non vengono toccati; se l'utente ha consentito un indirizzo del dominio, il dominio non si espande più.
    /// </summary>
    private void BlockSiblings(string domain, string except, string process, IReadOnlyList<string> lists, IEnumerable<IPAddress> addresses)
    {
        if (alerts.Book.Vetted.Any(v => v.Status == VettedStatus.Allowed && Covers(domain, v.Host)))
        {
            _autoDomains.TryRemove(domain, out _);
            return;
        }
        var blocked = new List<string>();
        lock (_blocking)
        {
            foreach (var ip in addresses.Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).Where(IpClassifier.IsPublic).Distinct())
            {
                var address = AlertBook.NormalizeAddress(ip.ToString());
                if (address == except || alerts.Book.StatusOf(address) is not null) continue;
                if (essential.IsEssential(ip, null, DateTimeOffset.Now)) continue;
                if (alerts.Book.AutomaticBlocksOf(domain) >= AutoBlockRules.MaxAddressesPerDomain) break;
                try
                {
                    firewall.Block(address);
                    ResetTcp(address);
                    if (alerts.Book.RecordSiblingBlock(address, domain, process, lists, DateTimeOffset.Now,
                            DateTimeOffset.Now + AutoBlockRules.DomainBlockFor)) blocked.Add(address);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Blocco di {Address} (dominio {Domain}) non riuscito", address, domain);
                }
            }
        }
        if (blocked.Count > 0)
        {
            logger.LogWarning("BLOCCO di un dominio segnalato: bloccati anche altri {Count} suoi indirizzi.", blocked.Count);
            actions.RecordAutomatic(IntExt.Core.Security.ActionOrigin.Shield, "Altri indirizzi di un dominio bloccati dallo Scudo", ShieldTarget(string.Join(", ", blocked), domain, lists));
        }
    }

    private static string ShieldTarget(string addresses, string? domain, IReadOnlyList<string> lists) =>
        $"{addresses}{(domain is null ? "" : $" ({domain})")}, lista {string.Join(", ", lists)}";

    private static bool Covers(string domain, string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        return h == domain || h.EndsWith("." + domain, StringComparison.Ordinal);
    }

    private int ResetTcp(string address) =>
        FirewallManager.ResetTcpConnections(tracker.Current
            .Where(x => x.Protocol == "TCP" && IPAddress.TryParse(x.RemoteAddress, out _) && IPAddress.TryParse(x.LocalAddress, out _)
                        && AlertBook.NormalizeAddress(x.RemoteAddress) == address)
            .Select(x => (new IPEndPoint(IPAddress.Parse(x.LocalAddress), x.LocalPort),
                          new IPEndPoint(IPAddress.Parse(x.RemoteAddress), x.RemotePort))));

    // ---------- Controllo: le regole funzionano davvero? ----------

    /// <summary>
    /// Avviso per l'app: null se il blocco funziona; altrimenti perché le destinazioni "Bloccate" possono essere raggiunte
    /// (firewall di un altro prodotto, Firewall di Windows spento, o una connessione passata nonostante la regola).
    /// </summary>
    public string? Warning
    {
        get
        {
            if (BlockingIneffective)
                return $"I blocchi non hanno effetto: {_firewallProblem} e il blocco diretto dell'app non è attivo " +
                       $"({firewall.DirectBlockProblem}). Le destinazioni segnate Bloccata possono ancora essere raggiunte.";
            if (_leak is { } leak && DateTimeOffset.Now - leak.Time < LeakWarningFor)
                return $"{leak.Process} ha raggiunto {leak.Address} alle {leak.Time:HH:mm} anche se è bloccata: il blocco non l'ha fermata.";
            return null;
        }
    }

    /// <summary>
    /// Vero se nessun blocco è in vigore: il Firewall di Windows non applica le regole (sostituito o spento) e anche il
    /// blocco diretto dell'app (filtri WFP) non funziona.
    /// </summary>
    public bool BlockingIneffective => _firewallProblem is not null && firewall.DirectBlockProblem is not null;

    /// <summary>
    /// Informazione (non un problema): il Firewall di Windows non applica le regole, ma i blocchi li applica l'app con i suoi
    /// filtri. Null se il Firewall di Windows è in vigore.
    /// </summary>
    public string? FirewallNote => _firewallProblem is { } problem && firewall.DirectBlockProblem is null
        ? $"{char.ToUpperInvariant(problem[0])}{problem[1..]}: le regole del Firewall di Windows restano nell'elenco ma non sono in vigore. " +
          "I blocchi li applica direttamente l'app con i suoi filtri (Windows Filtering Platform), finché il servizio è acceso."
        : null;

    private async Task WatchFirewallAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            CheckFirewall();
            try
            {
                ExpireBlocks();
                // Cambio di rete o di DNS: i server nuovi vanno tolti dalle regole preventive.
                if (essential.SetNetwork(NetworkServers.Read())) await SyncPreventiveAsync(null);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scudo: controllo periodico non riuscito");
            }
        }
        while (await WaitAsync(timer, ct));
    }

    /// <summary>
    /// Toglie i blocchi nati da un dominio e mai confermati, dopo <see cref="AutoBlockRules.DomainBlockFor"/>: l'indirizzo può
    /// essere passato a un sito buono. Se il dominio viene ricontattato il blocco riparte.
    /// </summary>
    private void ExpireBlocks()
    {
        foreach (var v in alerts.Book.ExpiredBlocks(DateTimeOffset.Now))
            lock (_blocking)
            {
                // Ricontrollato qui: nel frattempo l'utente può averlo confermato.
                if (alerts.Book.BlockedSince(v.Address) != v.DecidedAt) continue;
                try { firewall.Unblock(v.Address); }
                catch (InvalidOperationException ex)
                {
                    // Ancora bloccato: resta fra i bloccati e si riprova al prossimo controllo, senza fermare gli altri.
                    logger.LogWarning("Scudo: {Reason}", ex.Message);
                    continue;
                }
                if (!alerts.Book.Expire(v.Address, DateTimeOffset.Now))
                {
                    if (alerts.Book.StatusOf(v.Address) == VettedStatus.Blocked) firewall.Block(v.Address);
                    continue;
                }
                if (v.Domain is { } domain) _autoDomains.TryRemove(domain, out _);
                actions.RecordAutomatic(IntExt.Core.Security.ActionOrigin.Shield, "Blocco automatico scaduto: indirizzo sbloccato",
                    ShieldTarget(v.Address, v.Domain, v.Blacklists));
            }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    private void CheckFirewall()
    {
        try
        {
            var problem = FirewallManager.EnforcementProblem();
            if (problem != Interlocked.Exchange(ref _firewallProblem, problem) && problem is not null)
                logger.LogWarning("Firewall: le regole dell'app non vengono applicate: {Problem}", problem);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Stato del firewall non leggibile");
        }
    }

    /// <summary>
    /// Una connessione TCP nuova (già stabilita o chiusa) verso una destinazione bloccata da più di qualche secondo vuol dire
    /// che la regola non l'ha fermata: si chiude e lo si segnala nell'app.
    /// </summary>
    private void OnConnectionSeen(ConnectionDto c)
    {
        if (c.Protocol != "TCP" || c.State is not ("ESTABLISHED" or "FIN_WAIT_1" or "FIN_WAIT_2" or "CLOSE_WAIT" or "CLOSING"
                or "LAST_ACK" or "TIME_WAIT")) return;
        if (!IPAddress.TryParse(c.RemoteAddress, out _)) return;
        var address = AlertBook.NormalizeAddress(c.RemoteAddress);
        if (alerts.Book.BlockedSince(address) is not { } since || DateTimeOffset.Now - since < LeakGrace) return;
        var first = _leak is null || _leak.Value.Address != address;
        _leak = (DateTimeOffset.Now, c.ProcessName, address);
        _ = Task.Run(() =>
        {
            try { ResetTcp(address); } catch (Exception) { /* best effort */ }
            CheckFirewall();
        }, CancellationToken.None);
        if (first)
            logger.LogWarning("Un programma ha raggiunto una destinazione bloccata ({State}): la regola del firewall non è in vigore.", c.State);
    }

    // ---------- DNS: blocco preventivo dei domini ----------

    private void OnDnsAnswer(string name, IReadOnlyList<IPAddress> addresses)
    {
        // Un servizio essenziale compreso per errore in una lista di indirizzi: esce subito dalle regole preventive.
        if (essential.RecordAnswer(name, addresses, DateTimeOffset.Now) && addresses.Any(a => matcher.Hits(a).Any(h => h.Domain is null)))
            _ = Task.Run(() => SyncPreventiveAsync(null), CancellationToken.None);
        var hits = matcher.RecordResolution(name, addresses);
        if (hits.Count == 0) return;
        // Dominio già bloccato in automatico: i nuovi indirizzi si bloccano subito (la decisione è già stata presa).
        foreach (var hit in hits)
            if (hit.Domain is { } d && Settings.For(hit.Id).Mode == ListMode.AutoBlock && _autoDomains.TryGetValue(d, out var autoLists))
            {
                var list = addresses.ToList();
                _ = Task.Run(() => BlockSiblings(d, "", "Risoluzione DNS", autoLists, list), CancellationToken.None);
                break;
            }
        var preventive = hits.Where(h => h.Mode != ListMode.Off && Settings.For(h.Id).Preventive).ToList();
        if (preventive.Count == 0) return;
        var lists = hits.Select(h => h.Name).ToList();
        var domain = preventive[0].Domain;
        var host = name.Trim().TrimEnd('.').ToLowerInvariant();
        var targets = addresses.Select(a => a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).Where(IpClassifier.IsPublic).Distinct().ToList();
        // Fuori dal thread degli eventi ETW: il firewall può richiedere decine di millisecondi.
        _ = Task.Run(() =>
        {
            foreach (var ip in targets)
                BlockNow(ip, ip.ToString(), 0, "Risoluzione DNS", null, host, lists, domain, preventive, AlertKind.PreventiveBlocked, connected: false);
        }, CancellationToken.None);
    }

    // ---------- Liste aggiornate: retroattivo e preventivo ----------

    private void OnListLoaded(BlacklistSource source, bool downloaded)
    {
        _ = Task.Run(async () =>
        {
            if (downloaded) RetroactiveCheckFor(source);
            await SyncPreventiveAsync(source.Id);
        }, CancellationToken.None);
    }

    private void OnManualChanged() => _ = Task.Run(() => SyncPreventiveAsync(ManualBlacklist.Id), CancellationToken.None);

    private void OnBookChanged(AlertBookState state)
    {
        // Solo se cambiano le destinazioni Consentite: vanno tolte (o rimesse) nelle regole preventive.
        var signature = Signature(state.Vetted.Where(v => v.Status == VettedStatus.Allowed).Select(v => v.Address));
        if (signature == Interlocked.Exchange(ref _allowedSignature, signature)) return;
        _ = Task.Run(() => SyncPreventiveAsync(null), CancellationToken.None);
    }

    private static string Signature(IEnumerable<string> addresses) => string.Join(",", addresses.Order(StringComparer.Ordinal));

    private void RetroactiveCheckFor(BlacklistSource source)
    {
        if (Settings.For(source.Id).Mode is ListMode.Off or ListMode.Note) return;
        if (netControl.History is not { } history) return;
        try
        {
            var findings = RetroactiveCheck.Find(history.Contacts(), matcher, source.Id);
            var created = 0;
            foreach (var f in findings)
            {
                if (created >= MaxRetroactiveAlerts) break;
                var alert = alerts.Book.OnRetroactiveMatch(f.Address, f.Contact.Program, f.Contact.Path, f.Contact.Host,
                    f.Hits.Select(h => h.Name).ToList(), f.Hits.Select(h => h.Domain).FirstOrDefault(d => d is not null),
                    f.Contact.LastHour, DateTimeOffset.Now);
                if (alert is not null) created++;
            }
            if (findings.Count > 0)
                logger.LogWarning("Controllo retroattivo {List}: {Count} destinazioni dello storico ora segnalate, {Created} nuovi alert",
                    source.DisplayName, findings.Count, created);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Controllo retroattivo di {List} non riuscito", source.DisplayName);
        }
    }

    /// <summary>
    /// Allinea le regole del blocco preventivo della lista (o di tutte le liste di IP con null) alle scelte e ai contenuti:
    /// le crea, le aggiorna o le toglie. Le destinazioni Consentite, i servizi essenziali
    /// e le reti locali non vengono mai inclusi.
    /// </summary>
    private async Task SyncPreventiveAsync(string? onlyList)
    {
        await _sync.WaitAsync(CancellationToken.None);
        try
        {
            var ids = sources.Where(s => s.Kind == BlacklistKind.Ip).Select(s => s.Id).Append(ManualBlacklist.Id)
                .Where(id => onlyList is null || id == onlyList)
                .ToList();
            var allowed = alerts.Book.AllowedAddresses;
            foreach (var id in ids)
            {
                if (!IsIpList(id)) continue;
                var policy = Settings.For(id);
                var name = NameOf(id);
                try
                {
                    if (!policy.Preventive)
                    {
                        if (_appliedSignature.TryRemove(id, out _) || firewall.PreventiveRuleCount(name) > 0)
                        {
                            firewall.SetPreventive(name, []);
                            logger.LogInformation("Blocco preventivo {List}: regole tolte", name);
                        }
                        _preventiveRules[id] = 0;
                        _preventiveProblem.TryRemove(id, out _);
                        continue;
                    }
                    if (matcher.RangesOf(id) is not { Count: > 0 } set)
                    {
                        _preventiveProblem[id] = "lista non ancora scaricata: le regole arrivano con il primo download";
                        continue;
                    }
                    // La lista scritta a mano è una scelta dell'utente: vale anche per i servizi essenziali.
                    var spared = id == ManualBlacklist.Id ? allowed
                        : allowed.Concat(essential.Addresses(DateTimeOffset.Now).Where(set.Contains).Select(a => a.ToString())).ToHashSet();
                    var chunks = PreventiveRanges.Build(set, spared);
                    var signature = $"{set.Count}|{string.Join(";", chunks.Select(c => c.Count + ":" + c[0] + ":" + c[^1]))}|{Signature(spared)}";
                    if (_appliedSignature.TryGetValue(id, out var applied) && applied == signature && firewall.PreventiveRuleCount(name) == chunks.Count * 2)
                        continue;
                    var rules = firewall.SetPreventive(name, chunks);
                    _appliedSignature[id] = signature;
                    _preventiveRules[id] = rules;
                    _preventiveProblem.TryRemove(id, out _);
                    logger.LogInformation("Blocco preventivo {List}: {Rules} regole, {Entries} voci",
                        name, rules, chunks.Sum(c => c.Count));
                }
                catch (Exception ex)
                {
                    _preventiveProblem[id] = $"regole non applicate: {ex.Message}";
                    logger.LogError(ex, "Blocco preventivo {List} non applicato", name);
                }
            }
        }
        finally
        {
            _sync.Release();
        }
    }
}
