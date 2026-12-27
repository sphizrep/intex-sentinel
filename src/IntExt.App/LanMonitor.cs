using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Threading;
using IntExt.Core.Lan;
using IntExt.Windows.Lan;

namespace IntExt.App;

/// <summary>
/// Rete di casa per tutto il tempo in cui l'app è in esecuzione, da utente normale (niente servizio, niente firewall):
/// ogni minuto legge la tabella ARP di Windows (passivo, nessun pacchetto). Solo sulle reti confermate dall'utente come
/// "di casa" (premendo "Scansiona ora" la prima volta) fa, 20 secondi dopo l'avvio e poi ogni 15 minuti (se la scansione
/// automatica è attiva), una scansione completa con un ping a ogni indirizzo della rete e chiede il nome ai dispositivi
/// che non l'hanno ancora detto; poi chiede a tutti come si presentano (mDNS e SSDP, per tipo e modello). Gli indirizzi IPv6
/// si leggono solo dalla tabella dei vicini di Windows, senza pacchetti. Su reti non confermate (ufficio, hotel, Wi-Fi
/// pubblico) niente scansioni, domande né avvisi.
/// I dispositivi restano in %LOCALAPPDATA%\IntExtMonitor\home-network.json.
/// A ogni controllo (e pochi secondi dopo ogni cambio di rete segnalato da Windows) passa anche la sentinella della rete:
/// tipo di collegamento, router, indirizzi contesi, DNS e DHCP, con lo stesso materiale già letto (nessun pacchetto in più).
/// Il suo registro è in %LOCALAPPDATA%\IntExtMonitor\sentinel.json.
/// </summary>
public sealed class LanMonitor : IDisposable
{
    public static readonly TimeSpan SweepEvery = TimeSpan.FromMinutes(15);

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "home-network.json");

    private static readonly string SentinelPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IntExtMonitor", "sentinel.json");

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };

    // Controllo rapido dopo un cambio di rete (cavo staccato, Wi-Fi, VPN): Windows manda più segnali di fila, se ne fa uno solo.
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationToken _stopped; // resta leggibile anche dopo la chiusura di _stop
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;
    private bool _busy;

    public LanMonitor() => _stopped = _stop.Token;

    public LanDeviceBook Book { get; } = LanDeviceBook.Load(FilePath);

    /// <summary>Sentinella della rete: registro e stato di collegamento, router, DNS e DHCP.</summary>
    public NetworkSentinel Sentinel { get; } = NetworkSentinel.Load(SentinelPath);

    /// <summary>Voce nuova della sentinella da notificare (secondo le opzioni scelte).</summary>
    private readonly ScopedEvent<Action<SentinelEvent>> _sentinelRaisedEvent = new();
    public event Action<SentinelEvent>? SentinelRaised { add => _sentinelRaisedEvent.Add(value); remove => _sentinelRaisedEvent.Remove(value); }

    /// <summary>La rete di casa attuale (null se il PC non è collegato a una rete IPv4 privata).</summary>
    public LanInterface? Current { get; private set; }

    /// <summary>Identificativo della rete attuale nel registro dei dispositivi.</summary>
    public string? CurrentNetwork { get; private set; }

    public bool Scanning { get; private set; }
    public string Status { get; private set; } = "Lettura della rete tra pochi secondi.";

    private readonly ScopedEvent<Action> _updatedEvent = new();

    public event Action? Updated { add => _updatedEvent.Add(value); remove => _updatedEvent.Remove(value); }

    /// <summary>Avanzamento della scansione completa in corso (per la finestra di "Scansiona ora").</summary>
    private readonly ScopedEvent<Action<LanScanProgress>> _progressChangedEvent = new();
    public event Action<LanScanProgress>? ProgressChanged { add => _progressChangedEvent.Add(value); remove => _progressChangedEvent.Remove(value); }

    /// <summary>Riepilogo dell'ultima scansione completa finita (null se non ce n'è ancora una o è fallita).</summary>
    public LanScanSummary? LastSummary { get; private set; }

    private void Report(LanScanStep step, int done = 0, int total = 0, int found = 0) =>
        _progressChangedEvent.Handlers?.Invoke(new LanScanProgress(step, done, total, found));

    /// <summary>Dispositivo nuovo e sconosciuto (dopo la prima scansione della rete, se gli avvisi sono attivi).</summary>
    private readonly ScopedEvent<Action<LanDevice, string?>> _raisedEvent = new();
    public event Action<LanDevice, string?>? Raised { add => _raisedEvent.Add(value); remove => _raisedEvent.Remove(value); }

    public void Start()
    {
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromMinutes(1);
            await CheckAsync(Book.Data.AutoScan && DateTimeOffset.Now >= _nextSweep ? Mode.Auto : Mode.Passive);
        };
        _timer.Start();
        Sentinel.Seed(Book.Data.Networks.Select(n => (n.Id, (string?)n.Description)), DateTimeOffset.Now);
        _soon.Tick += async (_, _) =>
        {
            _soon.Stop();
            await CheckAsync(Mode.Passive);
        };
        _dispatcher = Dispatcher.CurrentDispatcher;
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailability;
    }

    private Dispatcher? _dispatcher;

    private void OnNetworkChanged(object? sender, EventArgs e) => _dispatcher?.BeginInvoke(() =>
    {
        _soon.Stop();
        _soon.Start();
    });

    private void OnNetworkAvailability(object? sender, NetworkAvailabilityEventArgs e) => OnNetworkChanged(sender, e);

    /// <summary>
    /// Scansione completa subito ("Scansiona ora"). Conferma anche la rete attuale come rete di casa:
    /// da lì valgono la scansione ogni 15 minuti e gli avvisi.
    /// </summary>
    public Task ScanNowAsync() => CheckAsync(Mode.Manual);

    /// <summary>Smette di scansionare la rete attuale (resta la sola lettura della tabella ARP, niente avvisi).</summary>
    public void ForgetTrust()
    {
        if (CurrentNetwork is null || Current is null) return;
        Book.SetTrusted(CurrentNetwork, Current.Description, false);
        Changed();
    }

    /// <summary>True se la rete attuale è confermata come rete di casa.</summary>
    public bool CurrentTrusted => CurrentNetwork is { } n && Book.IsTrusted(n);

    /// <summary>Passive: solo tabella ARP. Auto: scansione se la rete è confermata. Manual: conferma la rete e scansiona.</summary>
    private enum Mode { Passive, Auto, Manual }

    public static string? VendorOf(LanDevice device) => OuiDatabase.Shared.Lookup(device.Mac);

    /// <summary>Nome e MAC del dispositivo che in questa rete ha l'indirizzo dato (visto per ultimo); null se non è tra i Dispositivi.</summary>
    public (string? Name, string? Mac) Identify(System.Net.IPAddress ip)
    {
        var text = ip.ToString();
        var device = Book.Devices.Where(d => !d.IsSelf && d.Ip == text && (CurrentNetwork is null || d.Network == CurrentNetwork))
            .OrderByDescending(d => d.LastSeen).FirstOrDefault();
        if (device is null) return (null, null);
        var name = device.Name ?? device.HostName;
        return (string.IsNullOrWhiteSpace(name) ? null : name, string.IsNullOrWhiteSpace(device.Mac) ? null : device.Mac);
    }

    private async Task CheckAsync(Mode mode)
    {
        // "Scansiona ora" durante la lettura passiva di ogni minuto: aspetta che finisca (al massimo 30 secondi).
        for (var i = 0; mode == Mode.Manual && _busy && i < 300; i++) await Task.Delay(100, CancellationToken.None);
        if (_busy)
        {
            if (mode == Mode.Manual) Report(LanScanStep.Failed);
            return;
        }
        _busy = true;
        var sweep = mode == Mode.Manual;
        Scanning = sweep;
        if (sweep)
        {
            LastSummary = null;
            _updatedEvent.Handlers?.Invoke();
            Report(LanScanStep.Router);
        }
        try
        {
            var lan = await Task.Run(() => LanScanner.Interfaces() is [var first, ..] ? first : null, CancellationToken.None);
            Current = lan;
            if (lan is null)
            {
                CurrentNetwork = null;
                Book.SetHere(null);
                await WatchAsync(null, [], null);
                Status = "Il PC non è collegato a una rete di casa (nessun indirizzo IPv4 privato).";
                if (mode == Mode.Manual) Report(LanScanStep.Failed);
                return;
            }

            var start = DateTimeOffset.Now;
            var neighbors = await Task.Run(LanScanner.ReadNeighbors, CancellationToken.None);
            // Il router non è ancora nella tabella ARP: un ping basta a farcelo entrare (per riconoscere la rete).
            // Solo su richiesta dell'utente o se una rete confermata ha questo stesso indirizzo.
            var mayPingRouter = mode == Mode.Manual ||
                                (mode == Mode.Auto && Book.Data.Networks.Any(n => n.Trusted && n.Description == lan.Description));
            if (mayPingRouter && lan.Gateway is { } gw && !neighbors.Any(n => n.Address.Equals(gw) && n.IsDevice))
            {
                await LanScanner.PingSweepAsync([gw], _stopped);
                neighbors = await Task.Run(LanScanner.ReadNeighbors, CancellationToken.None);
            }
            var gatewayMac = lan.Gateway is { } g ? neighbors.FirstOrDefault(n => n.Address.Equals(g) && n.IsDevice)?.Mac : null;
            var network = gatewayMac ?? lan.Description;
            CurrentNetwork = network;
            Book.SetHere(network);
            await WatchAsync(lan, neighbors, gatewayMac);
            if (mode == Mode.Manual) Book.SetTrusted(network, lan.Description, true);
            else if (mode == Mode.Auto && Book.IsTrusted(network))
            {
                sweep = Scanning = true;
                _updatedEvent.Handlers?.Invoke();
            }

            var replied = new HashSet<string>();
            if (sweep)
            {
                Book.BeginSweep(network, lan.Description, start);
                var hosts = LanSubnet.Hosts(lan.Address, lan.PrefixLength);
                Report(LanScanStep.Ping, 0, hosts.Count);
                var best = 0;
                var progress = new Progress<(int Done, int Replied)>(p =>
                {
                    // I resoconti dei ping arrivano in ordine sparso: si tiene il più avanti.
                    if (p.Done < best) return;
                    best = p.Done;
                    Report(LanScanStep.Ping, p.Done, hosts.Count, p.Replied);
                });
                replied = await Task.Run(() => LanScanner.PingSweepAsync(hosts, _stopped, progress), CancellationToken.None);
                Report(LanScanStep.Ping, hosts.Count, hosts.Count, replied.Count);
                await Task.Delay(1000, _stopped); // le ultime risposte ARP
                neighbors = await Task.Run(LanScanner.ReadNeighbors, CancellationToken.None);
                _nextSweep = DateTimeOffset.Now + SweepEvery;
            }

            // IPv4 della rete di casa, più gli IPv6 visti sulla stessa scheda (lettura passiva della tabella di Windows).
            var observations = neighbors
                .Where(n => n.InterfaceIndex == lan.Index && n.IsDevice &&
                            (n.Address.AddressFamily == AddressFamily.InterNetworkV6
                                ? !n.Address.IsIPv6Multicast
                                : LanSubnet.Contains(lan.Address, lan.PrefixLength, n.Address)))
                .Select(n => new LanObservation(n.Mac!, n.Address.ToString(), n.Confirmed || replied.Contains(n.Address.ToString()),
                    IsGateway: lan.Gateway is { } gw2 && n.Address.Equals(gw2)))
                .ToList();
            if (lan.Mac is { } self) observations.Add(new LanObservation(self, lan.Address.ToString(), true, IsSelf: true));

            await Task.Run(() => OuiDatabase.Shared.Count, CancellationToken.None); // carica il registro dei produttori fuori dal thread della finestra
            var fresh = Book.Apply(network, observations, DateTimeOffset.Now, sweepDone: sweep).ToList();
            NoteMerges(Book.LastMerges);
            Book.Save(FilePath);
            // Prima di avvisare di un dispositivo nuovo gli si chiede il nome: se è lo stesso di uno conosciuto con un MAC
            // nuovo (stesso nome dichiarato) viene riconosciuto e l'avviso non parte.
            if (sweep || fresh.Count > 0)
            {
                await AskNamesAsync(lan, network, sweep);
                await IdentifyAsync(lan, network, sweep);
                var merged = Book.Reconcile(network);
                NoteMerges(merged);
                fresh.RemoveAll(d => merged.Any(m => m.Device == d) || !Book.Devices.Contains(d));
                Book.Save(FilePath);
            }

            var online = Book.Devices.Count(d => d.Network == network && Book.IsOnline(d, DateTimeOffset.Now));
            Status = !Book.IsTrusted(network)
                ? $"Rete {lan.Description} ({lan.Name}) non ancora confermata come rete di casa: l'app legge solo la tabella ARP di Windows, " +
                  "senza scansioni né avvisi. Se sei autorizzato a scansionarla premi «Scansiona ora»."
                : $"Rete {lan.Description} ({lan.Name}) · {IntExt.Core.Counted.Of(online, "dispositivo acceso", "dispositivi accesi")} · " +
                  (Book.NetworkState(network)?.LastSweepEnd is { } end ? $"ultima scansione completa alle {end:HH:mm}" : "scansione completa in corso") +
                  (LastMerge is { } note ? "\n" + note : "");
            if (sweep)
            {
                var here = Book.Devices.Where(d => d.Network == network).ToList();
                LastSummary = new LanScanSummary(
                    lan.Description, online,
                    here.Count(d => d.FirstSeen >= start),
                    here.Count(d => !d.Known && !d.IsSelf),
                    LastIdentified,
                    DateTimeOffset.Now - start);
                Report(LanScanStep.Done);
            }
            foreach (var device in fresh) _raisedEvent.Handlers?.Invoke(device, VendorOf(device));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // Un controllo non riuscito non deve fermare l'app: si riprova al giro successivo.
            Status = "Controllo della rete non riuscito: " + ex.Message;
            if (sweep) Report(LanScanStep.Failed);
        }
        finally
        {
            Scanning = false;
            _busy = false;
            _updatedEvent.Handlers?.Invoke();
        }
    }

    /// <summary>
    /// Passaggio della sentinella con quello che il controllo ha già letto (tabella ARP, router) più le impostazioni di rete
    /// di Windows. Un errore qui non ferma il controllo dei dispositivi.
    /// </summary>
    private async Task WatchAsync(LanInterface? lan, IReadOnlyList<NeighborEntry> neighbors, string? gatewayMac)
    {
        try
        {
            var link = await Task.Run(LinkReader.Read, CancellationToken.None);
            var pairs = lan is null ? [] : neighbors
                .Where(n => n.InterfaceIndex == lan.Index && n.IsDevice && n.Address.AddressFamily == AddressFamily.InterNetwork &&
                            LanSubnet.Contains(lan.Address, lan.PrefixLength, n.Address))
                .Select(n => new NeighborPair(n.Address.ToString(), n.Mac!))
                .ToList();
            var input = new SentinelInput(link, lan?.Description, NetworkSentinel.Ipv4(lan?.Gateway), gatewayMac, pairs);
            var network = gatewayMac;
            var raised = Sentinel.Check(input, DateTimeOffset.Now, Book.IsTrusted,
                mac => network is not null && Book.Find(network, mac) is { } d ? LanDeviceBook.DisplayName(d, VendorOf(d)) : null);
            Sentinel.Save(SentinelPath);
            foreach (var e in raised) _sentinelRaisedEvent.Handlers?.Invoke(e);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // La sentinella è un controllo in più: se una lettura non riesce si riprova al giro successivo.
        }
    }

    /// <summary>"È normale, non avvisarmi più" (dalla pagina o dall'avviso).</summary>
    public void AcceptSentinel(SentinelEvent e)
    {
        Sentinel.Accept(e);
        SentinelChanged();
    }

    /// <summary>Salva il registro della sentinella dopo una scelta dell'utente.</summary>
    public void SentinelChanged()
    {
        Sentinel.Save(SentinelPath);
        _updatedEvent.Handlers?.Invoke();
    }

    /// <summary>Ultimo dispositivo riconosciuto da solo dopo un cambio di MAC (per la riga di stato).</summary>
    public string? LastMerge { get; private set; }

    private void NoteMerges(IReadOnlyList<LanMerge> merges)
    {
        if (merges.Count == 0) return;
        var m = merges[^1];
        LastMerge = $"Alle {DateTimeOffset.Now:HH:mm} riconosciuto {LanDeviceBook.DisplayName(m.Device, VendorOf(m.Device))} con un MAC nuovo " +
                    $"({m.OldMac} → {m.Device.Mac}): {m.Reason}.";
    }

    /// <summary>Nome del dispositivo conosciuto a cui somiglia (per l'avviso con "È lui").</summary>
    public string? LikelyName(LanDevice device) =>
        Book.LikelyPrevious(device) is { } p ? LanDeviceBook.DisplayName(p, VendorOf(p)) : null;

    /// <summary>"È lui" dall'avviso o dal menu: unisce il dispositivo con quello a cui somiglia.</summary>
    public void ConfirmLikely(LanDevice device)
    {
        if (Book.LikelyPrevious(device) is not { } previous) return;
        Book.Merge(device, previous);
        Changed();
    }

    /// <summary>Chiede il nome ai dispositivi accesi che non l'hanno ancora detto (16 alla volta).</summary>
    private async Task AskNamesAsync(LanInterface lan, string network, bool report)
    {
        var devices = Book.NeedingName(network, DateTimeOffset.Now);
        if (devices.Count == 0) return;
        using var gate = new SemaphoreSlim(16);
        var asked = 0;
        if (report) Report(LanScanStep.Names, 0, devices.Count);
        var answers = await Task.WhenAll(devices.Select(async d =>
        {
            await gate.WaitAsync(_stopped);
            try
            {
                return IPAddress.TryParse(d.Ip, out var ip) ? await LanScanner.QueryNameAsync(lan.Address, ip, _stopped) : null;
            }
            finally
            {
                gate.Release();
                // Le risposte tornano sul thread della finestra (await senza ConfigureAwait).
                if (report) Report(LanScanStep.Names, ++asked, devices.Count);
            }
        }));
        var now = DateTimeOffset.Now;
        for (var i = 0; i < devices.Count; i++) LanDeviceBook.SetHostName(devices[i], answers[i], now);
        Book.Save(FilePath);
    }

    /// <summary>
    /// Chiede a tutta la rete di casa come si presentano i dispositivi (mDNS e SSDP, circa 5 secondi) e ne ricava tipo e modello.
    /// La descrizione UPnP di ogni dispositivo si rilegge al massimo una volta al giorno.
    /// </summary>
    private async Task IdentifyAsync(LanInterface lan, string network, bool report)
    {
        if (report) Report(LanScanStep.Identify);
        var now = DateTimeOffset.Now;
        var described = Book.Devices.Where(d => d.Network == network && d.Profile?.DescribedAt is { } at && now - at < TimeSpan.FromDays(1))
            .Select(d => d.Ip).ToHashSet();
        try
        {
            var profiles = await Task.Run(() => DeviceProber.DiscoverAsync(lan.Address, ip => !described.Contains(ip), _stopped), CancellationToken.None);
            LastIdentified = Book.ApplyProfiles(network, profiles);
            Book.Save(FilePath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Il riconoscimento è un di più: se non riesce, la scansione vale lo stesso.
            LastIdentified = 0;
        }
    }

    /// <summary>Quanti dispositivi hanno risposto all'ultima domanda "come ti presenti?".</summary>
    public int LastIdentified { get; private set; }

    /// <summary>Tipo del dispositivo (scelto dall'utente o riconosciuto).</summary>
    public static DeviceGuess GuessOf(LanDevice device) => LanDeviceBook.Guess(device, VendorOf(device));

    /// <summary>Salva dopo una modifica dell'utente (nome, conosciuto, dimentica, impostazioni).</summary>
    public void Changed()
    {
        Book.Save(FilePath);
        _updatedEvent.Handlers?.Invoke();
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailability;
        _soon.Stop();
        _timer.Stop();
        if (_stopped.IsCancellationRequested) return;
        _stop.Cancel();
        _stop.Dispose();
    }
}

/// <summary>Fasi della scansione completa, nell'ordine.</summary>
public enum LanScanStep { Router, Ping, Names, Identify, Done, Failed }

/// <summary>A che punto è la scansione: fase, quanti fatti su quanti, quanti dispositivi hanno risposto.</summary>
public sealed record LanScanProgress(LanScanStep Step, int Done, int Total, int Found);

/// <summary>Esito di una scansione completa: dispositivi accesi, nuovi, ancora da riconoscere, durata.</summary>
public sealed record LanScanSummary(string Network, int Online, int New, int Unknown, int Identified, TimeSpan Duration);
